using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "esptool" and an ESP-IDF app (a program that uses Wifi, built with ESP-IDF: src/ChipSharp.Abstractions/
/// EspIdfBuild.cs) on the ESP32-S3-DevKitC-1: the app (Name.bin, its segments in the flash's windows) with the bootloader and
/// the partition table chipsharp build wrote beside it is one write of three files at the chip file's "espIdf" offsets
/// (0x0, 0x8000, 0x10000: the Wi-Fi study, section 2.1 step 4); without them it is refused before esptool runs, saying
/// so; the ROM-direct image is written as before. The ESP32-C3's, C6's and C5's apps (Wi-Fi wave 2's D2) are written the
/// same way, the C5's bootloader at 0x2000. esptool is a stand-in (<see cref="FakeTool"/>): no board, no port.
/// </summary>
public sealed class EsptoolEspIdfFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private static readonly SerialPortInfo Jtag = new("COM6", "USB Serial Device", 0x303a, 0x1001);
    private static readonly SerialPortInfo Cp2102n = new("COM8", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_three_files_are_one_write_at_the_chip_files_offsets()
    {
        var settings = new EsptoolSettings("esp32s3", "0x0", 460800);
        (string, string)[] files = [("0x0", @"C:\W\W.bootloader.bin"), ("0x8000", @"C:\W\W.partitions.bin"), ("0x10000", @"C:\W\W.bin")];

        Assert.Equal(["--chip", "esp32s3", "-p", "COM6", "-b", "460800", "write-flash", "0x0", @"C:\W\W.bootloader.bin", "0x8000",
            @"C:\W\W.partitions.bin", "0x10000", @"C:\W\W.bin"], EsptoolFlasher.Arguments(settings, 5, "COM6", files));
        Assert.Equal("write_flash", EsptoolFlasher.Arguments(settings, 4, "COM6", files)[6]);
    }

    [Fact]
    public async Task An_ESP_IDF_app_is_written_with_its_bootloader_and_partition_table()
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [Cp2102n, Jtag], _ => false);
        var app = Write("WifiProto.bin", App());
        var bootloader = Write("WifiProto.bootloader.bin", Bootloader());
        var partitions = Write("WifiProto.partitions.bin", new byte[3072]);
        var board = Shipped.Load("esp32s3-devkitc");

        Assert.Equal([("0x0", bootloader), ("0x8000", partitions), ("0x10000", app)], EsptoolFlasher.EspIdfFiles(app, board));
        await flasher.FlashAsync(app, board, new FlashOptions(), null, CancellationToken.None);

        Assert.Equal($"--chip esp32s3 -p COM6 -b 460800 write-flash 0x0 {bootloader} 0x8000 {partitions} 0x10000 {app}", esptool.CommandLine);
    }

    [Fact]
    public async Task An_ESP_IDF_app_without_its_bootloader_is_refused_and_the_ROM_direct_image_is_written_as_before()
    {
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [Jtag], _ => false);
        var board = Shipped.Load("esp32s3-devkitc");
        var app = Write("WifiProto.bin", App());
        Write("WifiProto.partitions.bin", new byte[3072]);

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(app, board, new FlashOptions("COM6"), null, CancellationToken.None));

        Assert.Equal("'WifiProto.bin' is an ESP-IDF app (a program that uses Wifi), which chipsharp flash writes with ESP-IDF's " +
            "bootloader and the partition table chipsharp build wrote beside it: 'WifiProto.bootloader.bin' is not there. Flash the " +
            "program's .dll (chipsharp flash builds it and writes the three).", error.Message);
        Assert.Null(esptool.CommandLine);

        var rom = Write("Blink.rom.bin", new EspImage
        {
            ChipId = 9, Entry = 0x40378000, Segments = [new(0x3FC88000, new byte[256]), new(0x40378000, new byte[16])],
        }.Write());
        Assert.Null(EsptoolFlasher.EspIdfFiles(rom, board));
        await flasher.FlashAsync(rom, board, new FlashOptions("COM6"), null, CancellationToken.None);
        Assert.Equal($"--chip esp32s3 -p COM6 -b 460800 write-flash 0x0 {rom}", esptool.CommandLine);

        // a board of another chip (the ESP32-C3's, whose chip file has its own block since Wi-Fi wave 2's D2): the S3's app
        // is not taken for one (its header's chip id), so CheckImage refuses it as another chip's
        Assert.Null(EsptoolFlasher.EspIdfFiles(app, Shipped.Load("esp32c3-supermini")));
    }

    [Theory]
    [InlineData("esp32c3-supermini", "esp32c3", 5, "0x0")]
    [InlineData("esp32c6-supermini", "esp32c6", 13, "0x0")]
    [InlineData("esp32c5-devkitc", "esp32c5", 23, "0x2000")]
    public void A_RISC_V_chips_ESP_IDF_app_is_three_files_with_its_bootloader_at_the_chip_files_offset(string name, string chip,
        int chipId, string bootloaderOffset)
    {
        // Wi-Fi wave 2's D2: the ESP32-C3's, C6's and C5's blocks; the C5's ROM looks for the bootloader at 0x2000
        // (esp32c5.json's "espIdf"), the others' at 0x0. The files and esptool's arguments, which the flasher "esp-rom"
        // writes the same (EspRomFlasher takes EspIdfFiles' list); no tool runs
        var board = Shipped.Load(name);
        var app = Write("WifiRiscv.bin", new EspImage
        {
            ChipId = (ushort)chipId, Entry = 0x40800100,
            Segments = [new(0x42000020, new byte[64]), new(0x40800000, new byte[256])],
        }.Write());
        var bootloader = Write("WifiRiscv.bootloader.bin", new EspImage
        {
            ChipId = (ushort)chipId, Entry = 0x4086C000, Segments = [new(0x4086C000, new byte[64])],
        }.Write());
        var partitions = Write("WifiRiscv.partitions.bin", new byte[3072]);
        var settings = EsptoolSettings.Read(board);

        var files = EsptoolFlasher.EspIdfFiles(app, board);

        Assert.Equal([(bootloaderOffset, bootloader), ("0x8000", partitions), ("0x10000", app)], files);
        var arguments = EsptoolFlasher.Arguments(settings, 5, "COM6", files!);
        Assert.Equal(["--chip", chip, "-p", "COM6"], arguments.Take(4));
        Assert.Equal(["write-flash", bootloaderOffset, bootloader, "0x8000", partitions, "0x10000", app], arguments.Skip(6));
        // the ROM-direct image beside it (all in RAM) is no ESP-IDF app
        var rom = Write("WifiRiscv.rom.bin", new EspImage
        {
            ChipId = (ushort)chipId, Entry = 0x40800100, Segments = [new(0x40800000, new byte[256])],
        }.Write());
        Assert.Null(EsptoolFlasher.EspIdfFiles(rom, board));
    }

    /// <summary>An S3's ESP-IDF app: a segment in the data bus's window of the flash and one in the instruction bus's.</summary>
    private static byte[] App() => new EspImage
    {
        ChipId = 9, Entry = 0x40375000,
        Segments = [new(0x3C000020, new byte[256]), new(0x3FC90000, new byte[16]), new(0x42000020, new byte[64])],
    }.Write();

    /// <summary>An S3's second-stage bootloader: all in RAM.</summary>
    private static byte[] Bootloader() => new EspImage
    {
        ChipId = 9, Entry = 0x403C8884, Segments = [new(0x3FCE2820, new byte[64]), new(0x403C8700, new byte[64])],
    }.Write();

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_scratch, "program", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
