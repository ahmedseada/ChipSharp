using System.Buffers.Binary;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The ESP8266's flash image (src/ChipSharp.Image.Esp, Esp8266Image) as esptool's ESP8266ROMFirmwareImage writes the
/// version 1 image (esptool/bin_image.py: the header, each segment's address and length, the zeros up to a 16-byte line
/// less one, the checksum 0xef XOR every segment byte), the code for the flash at its own offset with 0xff between; and
/// the esptool flasher's settings and checks for the D1 Mini. That the image of a real program is byte for byte esptool's
/// own elf2image's is <see cref="Esp8266ExampleTests"/>'s, with esp-clang and esptool.
/// </summary>
public sealed class Esp8266ImageTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static Esp8266Image Sample() => new()
    {
        FlashMode = 2,
        FlashSizeAndFrequency = 0x40,
        Entry = 0x40100080,
        Segments = [new EspSegment(0x40100000, [1, 2, 3, 4, 5, 6, 7, 8]), new EspSegment(0x3FFE8000, [0x10, 0x20, 0x30, 0x40])],
        IromSegment = new EspSegment(0x40210000, [0xAA, 0xBB, 0xCC, 0xDD]),
    };

    [Fact]
    public void The_version_1_image_is_the_header_the_segments_and_the_checksum_at_the_end_of_a_16_byte_line()
    {
        var rom = Sample().Rom();

        Assert.Equal([0xE9, 2, 2, 0x40, 0x80, 0x00, 0x10, 0x40], rom[..8]);
        Assert.Equal(0x40100000u, BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(8)));
        Assert.Equal(8u, BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(12)));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], rom[16..24]);
        Assert.Equal(0x3FFE8000u, BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(24)));
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(28)));
        // 36 bytes, then zeros up to 47 and the checksum: 0xef ^ 1 ^ ... ^ 8 ^ 0x10 ^ 0x20 ^ 0x30 ^ 0x40
        Assert.Equal(48, rom.Length);
        Assert.All(rom[36..47], b => Assert.Equal(0, b));
        Assert.Equal((byte)(0xEF ^ 1 ^ 2 ^ 3 ^ 4 ^ 5 ^ 6 ^ 7 ^ 8 ^ 0x10 ^ 0x20 ^ 0x30 ^ 0x40), rom[47]);
    }

    [Fact]
    public void The_flash_image_has_the_code_for_the_flash_at_its_offset_with_0xff_between()
    {
        var image = Sample();
        var flash = image.Write();

        Assert.Equal(0x10000u, image.IromOffset);
        Assert.Equal(0x10004, flash.Length);
        Assert.Equal(image.Rom(), flash[..48]);
        Assert.All(flash[48..0x10000], b => Assert.Equal(0xFF, b));
        Assert.Equal([0xAA, 0xBB, 0xCC, 0xDD], flash[0x10000..]);
        Assert.Equal(image.Rom(), (new Esp8266Image { Segments = image.Segments, FlashMode = 2, FlashSizeAndFrequency = 0x40, Entry = 0x40100080 }).Write());
    }

    [Fact]
    public void An_image_read_back_has_its_header_and_segments_and_a_wrong_checksum_is_refused()
    {
        var flash = Sample().Write();
        var read = Esp8266Image.Read(flash);

        Assert.Equal((2, 0x40, 0x40100080u), (read.FlashMode, read.FlashSizeAndFrequency, read.Entry));
        Assert.Equal([0x40100000u, 0x3FFE8000u], read.Segments.Select(s => s.Address));
        flash[47] ^= 1;
        Assert.Contains("checksum", Assert.Throws<ChipSharpException>(() => Esp8266Image.Read(flash)).Message);
        Assert.Contains("0xE9", Assert.Throws<ChipSharpException>(() => Esp8266Image.Read(new byte[16])).Message);
    }

    [Fact]
    public void The_D1_Mini_is_flashed_with_esptool_at_offset_0_and_its_CH340_port_is_found()
    {
        var settings = EsptoolSettings.Read(Targets.Load("d1-mini"));

        Assert.Equal(new EsptoolSettings("esp8266", "0x0", 460800), settings);
        Assert.Equal(["--chip", "esp8266", "-p", "COM7", "-b", "460800", "write-flash", "0x0", "D1MiniBlink.bin"],
            EsptoolFlasher.Arguments(settings, 5, "COM7", "D1MiniBlink.bin"));
        SerialPortInfo bluetooth = new("COM3", "Standard Serial over Bluetooth link");
        SerialPortInfo ch340 = new("COM7", "USB-SERIAL CH340", 0x1a86, 0x7523);
        Assert.Equal("COM7", EspPorts.Choose([bluetooth, ch340], EspBoard.For("esp8266")));
        Assert.Equal(("D1 Mini", "RST"), (EspBoard.For("esp8266").Board, EspBoard.For("esp8266").ResetButton));
        Assert.Equal(@"D:\Tools\esptool\esptool-windows-amd64", EsptoolFlasher.StandaloneFolder);
    }

    [Fact]
    public void The_flasher_takes_an_ESP8266_image_and_refuses_another_chips()
    {
        Directory.CreateDirectory(_scratch);
        var good = Path.Combine(_scratch, "Good.bin");
        File.WriteAllBytes(good, Sample().Write());
        var settings = new EsptoolSettings("esp8266", "0x0", 460800);

        EsptoolFlasher.CheckImage(good, settings);

        // an image whose segment is in no RAM the ESP8266's ROM loads (an ESP32's DRAM)
        var other = Path.Combine(_scratch, "Esp32.bin");
        File.WriteAllBytes(other, new Esp8266Image { Entry = 0x40080000, Segments = [new EspSegment(0x3FFB0000, [1, 2, 3, 4])] }.Write());
        Assert.Contains("0x3ffb0000, outside its IRAM and DRAM",
            Assert.Throws<ChipSharpException>(() => EsptoolFlasher.CheckImage(other, settings)).Message);

        var text = Path.Combine(_scratch, "Program.txt");
        File.WriteAllText(text, "not an image");
        Assert.Contains("an image starts with the byte 0xE9",
            Assert.Throws<ChipSharpException>(() => EsptoolFlasher.CheckImage(text, settings)).Message);
    }
}
