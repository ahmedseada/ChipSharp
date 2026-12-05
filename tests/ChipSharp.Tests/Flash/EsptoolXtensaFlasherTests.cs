using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "esptool" for the ESP32-DevKitC (the ESP32) and the ESP32-S3-DevKitC-1: the command line with each chip
/// and its ROM's boot offset, the port by each board's USB ids (the ESP32's only port is its UART bridge, the S3's own
/// USB Serial/JTAG comes before its bridge), the messages that name each board's buttons, and the images refused before
/// esptool runs (the ESP-IDF app with the chip's DROM and IROM segments, an image for another chip). The boards are the
/// test boards of <see cref="XtensaTestChip"/>; esptool is a stand-in (<see cref="FakeTool"/>).
/// </summary>
public sealed class EsptoolXtensaFlasherTests : IDisposable
{
    private static readonly EsptoolSettings Esp32 = new("esp32", "0x1000", 460800);

    private static readonly EsptoolSettings Esp32s3 = new("esp32s3", "0x0", 460800);

    private static readonly SerialPortInfo Bluetooth = new("COM3", "Standard Serial over Bluetooth link");
    private static readonly SerialPortInfo Jtag = new("COM6", "USB Serial Device", 0x303a, 0x1001);
    private static readonly SerialPortInfo Cp2102n = new("COM8", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);
    private static readonly SerialPortInfo Ch340 = new("COM9", "USB-SERIAL CH340", 0x1a86, 0x7523);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription Board(string chip) =>
        XtensaTestChip.Boards(Path.Combine(_scratch, "targets")).Load(XtensaTestChip.Named(chip).Target);

    [Fact]
    public void Each_board_is_flashed_with_its_chip_at_its_ROMs_boot_offset()
    {
        Assert.Equal(Esp32, EsptoolSettings.Read(Board("esp32")));
        Assert.Equal(Esp32s3, EsptoolSettings.Read(Board("esp32s3")));
        Assert.Equal(["--chip", "esp32", "-p", "COM8", "-b", "460800", "write-flash", "0x1000", @"C:\Blink\Blink.rom.bin"],
            EsptoolFlasher.Arguments(Esp32, 5, "COM8", @"C:\Blink\Blink.rom.bin"));
        Assert.Equal(["--chip", "esp32s3", "-p", "COM6", "-b", "460800", "write_flash", "0x0", @"C:\Blink\Blink.rom.bin"],
            EsptoolFlasher.Arguments(Esp32s3, 4, "COM6", @"C:\Blink\Blink.rom.bin"));
    }

    [Fact]
    public void The_port_is_the_ESP32s_UART_bridge_and_the_S3s_USB_Serial_JTAG_then_its_bridge()
    {
        // the ESP32 has no USB of its own: a USB Serial/JTAG port is another chip's board, not the DevKitC
        Assert.Equal("COM8", EspPorts.Choose([Bluetooth, Jtag, Cp2102n], EspBoard.Esp32));
        Assert.Equal("COM9", EspPorts.Choose([Ch340], EspBoard.Esp32));
        Assert.StartsWith("None of the serial ports looks like an ESP32 board's: COM3 (Standard Serial over Bluetooth link), COM6 " +
            "(USB Serial Device). Plug the board in by its USB port (the ESP32-DevKitC's USB-to-UART bridge: Silicon Labs' CP2102N",
            Assert.Throws<ChipSharpException>(() => EspPorts.Choose([Bluetooth, Jtag], EspBoard.Esp32)).Message);
        Assert.Contains("2 serial ports look like an ESP32 board's: COM8", Assert.Throws<ChipSharpException>(() =>
            EspPorts.Choose([Cp2102n, Ch340], EspBoard.Esp32)).Message);

        // the S3-DevKitC-1: the port marked "USB" first, then the one marked "UART"
        Assert.Equal("COM6", EspPorts.Choose([Bluetooth, Cp2102n, Jtag], EspBoard.Esp32s3));
        Assert.Equal("COM8", EspPorts.Choose([Bluetooth, Cp2102n], EspBoard.Esp32s3));
        Assert.StartsWith("None of the serial ports looks like an ESP32-S3 board's: COM3 (Standard Serial over Bluetooth link). Plug the " +
            "board in by USB: either Micro-USB port of the ESP32-S3-DevKitC-1 works", Assert.Throws<ChipSharpException>(() =>
                EspPorts.Choose([Bluetooth], EspBoard.Esp32s3)).Message);
        Assert.Same(EspBoard.Esp32s3, EspBoard.For("ESP32S3"));
        // the C5's, the ESP32's, the S3's DevKitC's, the ESP8266's D1 Mini's, the C6 SuperMini's and the C3 SuperMini's
        Assert.Equal(["RESET", "EN", "RST", "RST", "RST", "RST"], EspBoard.All.Select(b => b.ResetButton));
    }

    [Theory]
    [InlineData("esp32", "COM8", "0x1000")]
    [InlineData("esp32s3", "COM6", "0x0")]
    public async Task A_flash_runs_esptool_with_the_chip_on_the_boards_port_and_writes_the_ROM_direct_image_at_the_ROMs_offset(
        string chip, string port, string offset)
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null,
            () => [Bluetooth, Cp2102n, Jtag], _ => false);
        var rom = Write("Blink.rom.bin", RomImage(XtensaTestChip.Named(chip)));
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(rom, Board(chip), new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.Equal($"--chip {chip} -p {port} -b 460800 write-flash {offset} {rom}", esptool.CommandLine);
        Assert.Equal($"{port}: written and verified; the xt-{chip}-test runs it", stages[^1].Stage);
    }

    [Theory]
    [InlineData("esp32", "EN")]
    [InlineData("esp32s3", "RST")]
    public async Task A_failed_connection_says_how_to_start_the_download_mode_with_the_boards_buttons(string chip, string reset)
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 2, "A fatal error occurred: Failed to connect to ESP32: No serial data received.");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [], _ => false);
        var rom = Write("Blink.rom.bin", RomImage(XtensaTestChip.Named(chip)));

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(rom, Board(chip), new FlashOptions("COM8"), null, CancellationToken.None));

        Assert.Contains($"The chip on COM8 is not in download mode: hold the BOOT button, press and release {reset}, then release BOOT", error.Message);
    }

    [Fact]
    public async Task The_ESP_IDF_app_and_another_chips_image_are_refused_before_esptool_runs()
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [], _ => false);
        async Task<string> Refused(string path, string chip) => (await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(path, Board(chip), new FlashOptions("COM8"), null, CancellationToken.None))).Message;

        // the ESP32's app: its DROM and IROM segments (0x3f40..., 0x400d...) say it is for 0x10000 behind ESP-IDF's bootloader
        var esp32 = XtensaTestChip.Esp32;
        var app = Write("Blink.bin", new EspImage
        {
            ChipId = 0, Entry = 0x40080000,
            Segments = [new(0x3FFB0000, new byte[256]), new(0x40080000, new byte[8]), new(0x3F400000 + 0x150, []), new(0x400D0000 + 0x158, [])],
        }.Write());
        Assert.Equal("'Blink.bin' is the ESP-IDF app image (for flash offset 0x10000, behind ESP-IDF's bootloader: Wokwi, or a board that " +
            "keeps its factory bootloader), not the image the esp32's ROM boots at 0x1000: flash 'Blink.rom.bin', the ROM-direct image " +
            "chipsharp build wrote beside it, or the program's .dll (chipsharp flash builds it and writes the ROM-direct image).",
            await Refused(app, "esp32"));

        // an S3's image on the ESP32's board, and the other way round
        var s3 = Write("S3.rom.bin", RomImage(XtensaTestChip.Esp32s3));
        Assert.Equal("'S3.rom.bin' is an image for the ESP32-S3 (chip id 9 in its header), not for the ESP32 (chip id 0) this board has: " +
            "build the program for this board's target (-t), or flash the image with its own board's.", await Refused(s3, "esp32"));
        Assert.Contains("is an image for the ESP32 (chip id 0 in its header), not for the ESP32-S3 (chip id 9)",
            await Refused(Write("Esp32.rom.bin", RomImage(esp32)), "esp32s3"));
        Assert.Contains("is an image for another chip (chip id 16 in its header)", await Refused(Write("Odd.rom.bin", new EspImage
        {
            ChipId = 16, Entry = 0x40080000, Segments = [new(0x40080000, new byte[8])],
        }.Write()), "esp32"));
        Assert.Null(esptool.CommandLine);
    }

    /// <summary>A ROM-direct image for the chip: a DRAM and an IRAM segment, the entry at the code.</summary>
    private static byte[] RomImage(XtensaTestChip test) => new EspImage
    {
        ChipId = test.Chip.ChipId, Entry = test.Iram.Origin,
        Segments = [new(test.Dram.Origin, new byte[256]), new(test.Iram.Origin, new byte[16])],
    }.Write();

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_scratch, "program", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
