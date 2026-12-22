using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// SdBus and ChipSharp.Components' SdCardSdio on the ESP32-S3 in Espressif's QEMU: the esp32s3 machine's SD/MMC host (the
/// DesignWare core, hw/sd/dwc_sdmmc.c, with its internal DMA) and QEMU's SD card model (hw/sd/sd.c) behind it, a disk image
/// of the test's (<see cref="QemuOptions.SdCard"/>), written back as the card is. The program built for esp32s3-devkitc as
/// chipsharp build builds it, on sd-card-fat.md's pins: the card started and found, a block the image holds read, a block
/// written and read back (and in the image after the run), a block past the end refused; then FAT formatted on the card, a
/// file written, and read back after mounting the volume again. Not what QEMU shows: the CRCs, the time limits, the clock
/// and the pins (the GPIO matrix is not modelled), as docs/hardware/sd-bus.md says.
/// </summary>
public sealed class Esp32s3SdCardSdioQemuTests(ITestOutputHelper output) : IDisposable
{
    private const int CardBytes = 16 * 1024 * 1024;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private const string Program = """
        using System;
        using ChipSharp.Components;

        var card = new SdCardSdio(clock: 12, command: 11, data0: 13, data1: 14, data2: 9, data3: 10);
        Span<byte> block = stackalloc byte[512];
        Console.WriteLine($"open {card.Open()} {card.Error} {card.Type} {card.BlockCount}");
        Console.WriteLine($"read {card.ReadBlock(3, block)} {block[0]} {block[1]} {block[511]}");
        for (var i = 0; i < 512; i++)
        {
            block[i] = (byte)(i * 7);
        }

        Console.WriteLine($"write {card.WriteBlock(30000, block)}");
        block.Clear();
        Console.WriteLine($"read back {card.ReadBlock(30000, block)} {block[1]} {block[511]}");
        Console.WriteLine($"past the end {card.ReadBlock(card.BlockCount, block)} {card.Error}");

        var disk = new Fat<SdCardSdio>(card, block);
        Console.WriteLine($"format {disk.Format()} {disk.Type}");
        if (disk.Create("LOG.TXT", out var log))
        {
            disk.Write(ref log, "hello from the SD bus\n"u8);
            disk.Close(ref log);
        }

        var again = new Fat<SdCardSdio>(card, block);
        Span<byte> text = stackalloc byte[32];
        var count = again.Mount() && again.Open("LOG.TXT", out var file) ? again.Read(ref file, text) : -1;
        Console.WriteLine($"read file {count} {(char)text[0]} {(char)text[count - 2]}");
        """;

    /// <summary>
    /// The card found (QEMU's card of 16 MB is of standard capacity), block 3 read as the image has it, block 30000 written
    /// and read back, the block past the end refused; FAT16 formatted, LOG.TXT written, its 22 bytes read back after
    /// mounting again; the image file has block 30000's bytes, the volume's boot sector and the file's text.
    /// </summary>
    [QemuFact]
    [RunsLong]
    public async Task The_S3s_SD_bus_runs_a_card_its_blocks_and_FAT_in_QEMU()
    {
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, "card.img");
        var bytes = new byte[CardBytes];
        bytes[3 * 512] = 11;
        bytes[3 * 512 + 1] = 22;
        bytes[3 * 512 + 511] = 33;
        await File.WriteAllBytesAsync(image, bytes);
        var elf = Build("SdCard", Program);

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(QemuMachine.Esp32s3, elf) with
        {
            SdCard = image,
            Milliseconds = 5000,
            Folder = Path.Combine(_scratch, "qemu"),
        });
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(
            "open True None Sdsc 32768\r\nread True 11 22 33\r\nwrite True\r\nread back True 7 249\r\n" +
            "past the end False OutOfRange\r\nformat True Fat16\r\nread file 22 h s\r\n",
            run.Text);
        var after = await File.ReadAllBytesAsync(image);
        Assert.Equal(Enumerable.Range(0, 512).Select(i => (byte)(i * 7)), after.Skip(30000 * 512).Take(512));
        Assert.Equal((byte)0x55, after[510]);                 // the volume's boot sector, at block 0
        Assert.Equal((byte)0xAA, after[511]);
        Assert.True(after.AsSpan().IndexOf("hello from the SD bus\n"u8) > 0);
    }

    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        var components = typeof(ChipSharp.Components.SdCardSdio).Assembly.Location;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location, components], name));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32s3-devkitc"),
            KeepIntermediates = true,
            UseCache = false,
        });
        return Path.ChangeExtension(result.OutputPath, ".elf");
    }
}
