using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Live;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "esptool" with each ESP board's own ports and buttons, from its file's "esptool" settings
/// (<see cref="EspBoard.For(TargetDescription)"/>; the chip's devkit's where a file says none): which port it takes
/// (fake ports, by their USB ids), what to plug in when none is there, and how to start the download mode by hand when
/// esptool cannot connect (a stand-in esptool that fails, <see cref="FakeTool"/>; never a real one, never a board).
/// </summary>
public sealed class EsptoolBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly SerialPortInfo Bluetooth = new("COM3", "Standard Serial over Bluetooth link");
    private static readonly SerialPortInfo Jtag = new("COM6", "USB Serial Device", 0x303a, 0x1001);
    private static readonly SerialPortInfo Cp2102n = new("COM8", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);
    private static readonly SerialPortInfo Ch340 = new("COM9", "USB-SERIAL CH340", 0x1a86, 0x7523);
    private static readonly SerialPortInfo Ch343 = new("COM10", "USB-Enhanced-SERIAL CH343", 0x1a86, 0x55d3);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [InlineData("esp32-devkitc", "BOOT", "EN", "USB-to-UART bridge")]
    [InlineData("esp32-cam", "IO0", "RST", "USB-to-UART bridge")]
    [InlineData("esp32c3-supermini", "BOOT", "RST", "USB Serial/JTAG")]
    [InlineData("esp32c6-supermini", "BOOT", "RST", "USB Serial/JTAG")]
    [InlineData("esp32c5-mini", "BOOT", "RST", "USB Serial/JTAG")]
    [InlineData("esp32s3-n16r8", "BOOT", "RST", "USB Serial/JTAG, USB-to-UART bridge")]
    [InlineData("d1-mini", null, "RST", "USB-to-UART bridge")]
    [InlineData("esp32c5-devkitc", "BOOT", "RESET", "USB Serial/JTAG, USB-to-UART bridge")]
    [InlineData("esp32s3-devkitc", "BOOT", "RST", "USB Serial/JTAG, USB-to-UART bridge")]
    public void Each_board_file_names_its_buttons_and_ports_and_a_devkit_without_them_is_its_chips(string name, string? boot,
        string reset, string kinds)
    {
        var board = EspBoard.For(Shipped.Load(name));

        Assert.Equal((boot, reset, kinds), (board.BootButton, board.ResetButton, string.Join(", ", board.Kinds.Select(k => k.Name))));
        if (name is "esp32c5-devkitc" or "esp32s3-devkitc")
        {
            Assert.Equal(EspBoard.For(board.Chip), board);   // the files name none: the chip's devkit, its words too
        }
    }

    [Fact]
    public void The_port_is_the_boards_own_and_none_says_what_to_plug_in_naming_its_ports()
    {
        static EspBoard Board(string name) => EspBoard.For(Shipped.Load(name));
        string NotFound(string name, params SerialPortInfo[] ports) =>
            Assert.Throws<ChipSharpException>(() => EspPorts.Choose(ports, Board(name))).Message;

        // the C5 Mini has only the chip's USB: a bridge is another board, not it (the DevKitC-1 has both)
        Assert.Equal("COM6", EspPorts.Choose([Bluetooth, Cp2102n, Jtag], Board("esp32c5-mini")));
        Assert.Equal("None of the serial ports looks like an ESP32-C5 board's: COM3 (Standard Serial over Bluetooth link), " +
            "COM8 (Silicon Labs CP210x USB to UART Bridge). Plug the ESP32-C5 Mini in by its USB-C port (the ESP32-C5's own " +
            "USB Serial/JTAG, which needs no driver); if it does not show up, hold BOOT while you plug it in, which starts " +
            "the ROM's download mode, or give its port with --port, e.g. --port COM8.",
            NotFound("esp32c5-mini", Bluetooth, Cp2102n));
        Assert.Equal("COM8", EspPorts.Choose([Bluetooth, Cp2102n], Board("esp32c5-devkitc")));

        // the ESP32-CAM: the MB's CH340
        Assert.Equal("COM9", EspPorts.Choose([Jtag, Ch340], Board("esp32-cam")));
        Assert.Equal("No serial port was found. Plug the ESP32-CAM-MB, the ESP32-CAM on it, in by its micro-USB port (a " +
            "USB-to-UART bridge: the MB's CH340, whose driver Windows Update installs), or give its port with --port (e.g. " +
            $"--port {SerialPorts.Example}).", NotFound("esp32-cam"));

        // the N16R8: the port marked USB first, then the one marked COM
        Assert.Equal("COM6", EspPorts.Choose([Ch343, Jtag], Board("esp32s3-n16r8")));
        Assert.Equal("COM10", EspPorts.Choose([Bluetooth, Ch343], Board("esp32s3-n16r8")));
        Assert.StartsWith("None of the serial ports looks like an ESP32-S3 board's: COM3 (Standard Serial over Bluetooth link). " +
            "Plug the ESP32-S3 N16R8 board in by USB: either USB-C port works, the one marked \"USB\" (the ESP32-S3's own USB " +
            "Serial/JTAG, which needs no driver) or the one marked \"COM\" (a USB-to-UART bridge: WCH's CH343P, whose driver " +
            "Windows Update installs), or give", NotFound("esp32s3-n16r8", Bluetooth));

        // the SuperMinis, the classic ESP32 boards and the D1 Mini
        Assert.Contains("Plug the ESP32-C3 SuperMini in by its USB-C port (the ESP32-C3's own USB Serial/JTAG, which needs no " +
            "driver); if it does not show up, hold BOOT while you plug it in", NotFound("esp32c3-supermini", Cp2102n));
        Assert.Contains("Plug the ESP32-C6 SuperMini in by its USB-C port", NotFound("esp32c6-supermini", Cp2102n));
        Assert.Contains("Plug the ESP32-DevKitC (or DevKit V1-type board) in by its USB port (a USB-to-UART bridge: Silicon " +
            "Labs' CP2102N, or WCH's CH340 or CH9102 on other boards, each with its driver)", NotFound("esp32-devkitc", Jtag));
        Assert.Contains("Plug the D1 Mini in by its USB-C port (a USB-to-UART bridge: WCH's CH340, which needs WCH's driver on " +
            "older Windows), or give", NotFound("d1-mini"));

        // chipsharp run's port for the console: the board's, as flash takes it
        Assert.Equal("COM6", LivePorts.Choose(Shipped.Load("esp32c5-mini"), [Cp2102n, Jtag]));
        Assert.Contains("Plug the ESP32-C5 Mini in", Assert.Throws<ChipSharpException>(() =>
            LivePorts.Choose(Shipped.Load("esp32c5-mini"), [Cp2102n])).Message);
    }

    [Theory]
    [InlineData("esp32-devkitc", "hold the BOOT button, press and release EN, then release BOOT")]
    [InlineData("esp32-cam", "hold the IO0 button, press and release RST, then release IO0")]
    [InlineData("esp32c3-supermini", "hold the BOOT button, press and release RST, then release BOOT")]
    [InlineData("esp32c6-supermini", "hold the BOOT button, press and release RST, then release BOOT")]
    [InlineData("esp32c5-mini", "hold the BOOT button, press and release RST, then release BOOT")]
    [InlineData("esp32s3-n16r8", "hold the BOOT button, press and release RST, then release BOOT")]
    [InlineData("esp32c5-devkitc", "hold the BOOT button, press and release RESET, then release BOOT")]
    [InlineData("d1-mini", "wire GPIO 0 (D3) to GND, press and release RST, then take the wire off")]
    public void A_failed_connection_says_how_to_start_the_download_mode_with_the_boards_own_buttons(string name, string how)
    {
        var target = Shipped.Load(name);

        var failure = EsptoolFlasher.Failure(EsptoolSettings.Read(target), EspBoard.For(target), "COM8", @"C:\Blink\Blink.rom.bin",
            2, "A fatal error occurred: Failed to connect to ESP32: No serial data received.");

        Assert.StartsWith("esptool could not flash 'Blink.rom.bin' to the board on COM8 (exit code 2). The chip on COM8 is not in " +
            $"download mode: {how}, and flash again (esptool normally does this by itself through the USB port's reset " +
            "lines); check that it is the board's port and the cable carries data.", failure);
    }

    [Fact]
    public async Task A_flash_of_the_ESP32_CAM_takes_the_MBs_port_and_a_failed_connection_names_IO0_and_RST()
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 2,
            "A fatal error occurred: Failed to connect to ESP32: No serial data received.");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [Bluetooth, Jtag, Ch340],
            _ => false);
        var rom = Path.Combine(_scratch, "program", "Blink.rom.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllBytes(rom, new EspImage
        {
            ChipId = 0, Entry = 0x40080000, Segments = [new(0x3FFB0000, new byte[256]), new(0x40080000, new byte[16])],
        }.Write());

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(rom, Shipped.Load("esp32-cam"), new FlashOptions(), null, CancellationToken.None));

        Assert.Equal($"--chip esp32 -p COM9 -b 460800 write-flash 0x1000 {rom}", esptool.CommandLine);
        Assert.Contains("The chip on COM9 is not in download mode: hold the IO0 button, press and release RST, then release IO0",
            error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "kind": "usb" }""", "\"esptool.ports\" must list the board's USB ports")]
    [InlineData("""[ { "kind": "serial" } ]""", "\"esptool.ports\" must list the board's USB ports")]
    [InlineData("""[ { "kind": "usb" }, { "kind": "bridge", "label": "COM" } ]""", "(each needs one when there are several)")]
    [InlineData("""[ { "kind": "usb", "label": 5 } ]""", "\"esptool.ports.label\" must be text.")]
    public void Ports_that_are_not_shaped_so_are_an_error_in_the_board_file(string ports, string says)
    {
        var target = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("my-c5", $$"""{ "inherits": "esp32c5-mini", "esptool": { "ports": {{ports}} } }"""))).Load("my-c5");

        var error = Assert.Throws<ChipSharpException>(() => EspBoard.For(target));

        Assert.StartsWith("Target 'my-c5': ", error.Message);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_board_file_that_names_only_its_buttons_keeps_its_chips_ports_and_a_board_without_BOOT_names_the_chips_pin()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("my-s3", """{ "inherits": "esp32s3-devkitc", "esptool": { "buttons": { "boot": "IO0", "reset": "RESET" } } }"""),
            ("bare-c3", """{ "inherits": "esp32c3-supermini", "esptool": { "buttons": { "boot": null } } }"""),
            ("bare-c5", """{ "inherits": "esp32c5-devkitc", "esptool": { "buttons": { "boot": null } } }""")));

        var board = EspBoard.For(targets.Load("my-s3"));

        Assert.Equal(EspBoard.Esp32s3 with { BootButton = "IO0", ResetButton = "RESET" }, board);
        Assert.Equal("hold the IO0 button, press and release RESET, then release IO0", board.DownloadMode);

        // the download mode's pin is the chip's: GPIO 9 on the C3, 28 on the C5 (0 on the ESP32, the S3 and the ESP8266)
        Assert.Equal("wire GPIO 9 to GND, press and release RST, then take the wire off", EspBoard.For(targets.Load("bare-c3")).DownloadMode);
        Assert.Equal("wire GPIO 28 to GND, press and release RESET, then take the wire off",
            EspBoard.For(targets.Load("bare-c5")).DownloadMode);
        Assert.DoesNotContain("hold", EspBoard.For(targets.Load("bare-c3")).PlugIn, StringComparison.Ordinal);
    }
}
