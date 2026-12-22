using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Flash;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The flasher "esptool" for the ESP32-C6 SuperMini (never a real esptool, never a board: a stand-in, <see cref="FakeTool"/>):
/// <c>--chip esp32c6</c>, the image at 0x0, the board's one port (the chip's USB Serial/JTAG; it has no bridge), and the
/// images it refuses: the ESP-IDF app and an image for another chip.
/// </summary>
public sealed class Esp32c6FlashTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly EsptoolSettings C6 = new("esp32c6", "0x0", 460800);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_C6_is_flashed_by_esptool_at_0x0()
    {
        var board = Shipped.Load("esp32c6-supermini");

        // ChipSharp's own ROM loader client (esp-rom) flashes it; esptool, its fallback, with these arguments
        Assert.Equal("esp-rom", board.Flasher);
        Assert.Equal("[\"esptool\"]", board.Settings["tools"]!["fallback"]!.ToJsonString());
        Assert.Equal(C6, EsptoolSettings.Read(board));
        Assert.Equal(["--chip", "esp32c6", "-p", "COM5", "-b", "460800", "write-flash", "0x0", @"C:\Blink\Blink.rom.bin"],
            EsptoolFlasher.Arguments(C6, 5, "COM5", @"C:\Blink\Blink.rom.bin"));
        Assert.Equal(["--chip", "esp32c6", "-p", "COM5", "-b", "460800", "write_flash", "0x0", @"C:\Blink\Blink.rom.bin"],
            EsptoolFlasher.Arguments(C6, 4, "COM5", @"C:\Blink\Blink.rom.bin"));
    }

    [Fact]
    public void The_port_is_the_chips_USB_Serial_JTAG_and_a_bridge_alone_is_not_the_board()
    {
        SerialPortInfo bluetooth = new("COM3", "Standard Serial over Bluetooth link");
        SerialPortInfo jtag = new("COM6", "USB Serial Device", 0x303a, 0x1001);
        SerialPortInfo cp2102 = new("COM8", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);

        Assert.Same(EspBoard.Esp32c6, EspBoard.For("esp32c6"));
        Assert.Equal("RST", EspBoard.Esp32c6.ResetButton);
        Assert.Equal("COM6", EspPorts.Choose([bluetooth, cp2102, jtag], EspBoard.Esp32c6));
        var none = Assert.Throws<ChipSharpException>(() => EspPorts.Choose([bluetooth, cp2102], EspBoard.Esp32c6));
        Assert.StartsWith("None of the serial ports looks like an ESP32-C6 board's", none.Message);
        Assert.Contains("hold BOOT while you plug it in", none.Message);
    }

    [Fact]
    public async Task A_flash_writes_the_rom_image_at_0x0_and_refuses_the_app_and_another_chips_image()
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null,
            () => [new SerialPortInfo("COM6", "USB Serial Device", 0x303a, 0x1001)], _ => false);
        var board = Shipped.Load("esp32c6-supermini");
        var folder = Path.Combine(_scratch, "program");
        Directory.CreateDirectory(folder);

        async Task<string> Refused(string path) => (await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(path, board, new FlashOptions(), null, CancellationToken.None))).Message;

        var app = Path.Combine(folder, "Blink.bin");
        File.WriteAllBytes(app, new EspImage
        {
            Entry = 0x4080_0100, ChipId = 13,
            Segments = [new EspSegment(0x4080_0000, new byte[512]), new EspSegment(0x4200_0230, []), new EspSegment(0x4201_0238, [])],
        }.Write());
        Assert.StartsWith("'Blink.bin' is the ESP-IDF app image", await Refused(app));
        Assert.Contains("the esp32c6's ROM boots at 0x0: flash 'Blink.rom.bin'", await Refused(app));

        var c5 = Path.Combine(folder, "Other.rom.bin");
        File.WriteAllBytes(c5, new EspImage { Entry = 0x4080_0100, ChipId = 23, Segments = [new EspSegment(0x4080_0000, new byte[512])] }.Write());
        Assert.Contains("is an image for the ESP32-C5 (chip id 23 in its header), not for the ESP32-C6 (chip id 13)", await Refused(c5));
        Assert.Null(esptool.CommandLine);

        var rom = Path.Combine(folder, "Blink.rom.bin");
        File.WriteAllBytes(rom, new EspImage { Entry = 0x4080_0100, ChipId = 13, Segments = [new EspSegment(0x4080_0000, new byte[512])] }.Write());
        await flasher.FlashAsync(rom, board, new FlashOptions(), null, CancellationToken.None);
        Assert.Equal(EsptoolFlasher.CommandLine(EsptoolFlasher.Arguments(C6, 5, "COM6", rom)), esptool.CommandLine);
        Assert.EndsWith("write-flash 0x0 " + rom, esptool.CommandLine);
    }
}
