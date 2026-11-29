using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspImages;

/// <summary>
/// The ESP-IDF app (Name.bin) of the ESP32 and the ESP32-S3 booted as Wokwi and a devkit boot it: behind ESP-IDF's own
/// second-stage bootloader. A whole flash image (esptool merge-bin) has a prebuilt bootloader at the ROM's boot offset
/// (0x1000, 0x0), ESP-IDF's single-app partition table at 0x8000 and the app at 0x10000; Espressif's QEMU boots it with
/// its default eFuses (chip revision v0.0, eFuse block revision v0.0). The bootloaders are espflash's (ESP-IDF v6.1, which
/// logs what it loads) and the arduino-esp32 core's (v5.5, errors only): <see cref="IdfBootloader"/>. Never a write to a
/// board.
/// </summary>
public sealed class XtensaBootloaderTests : IDisposable
{
    /// <summary>What QEMU's default eFuses make of both chips: revision v0.0, eFuse block revision v0.0.</summary>
    private const uint QemuRevision = 0, QemuBlockRevision = 0;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The app (Name.bin) of a program that prints <paramref name="message"/>, built for the test board with
    /// <paramref name="minRevFull"/> as its "esp.minRevFull", and the whole flash with <paramref name="bootloader"/> and
    /// the partition table before it (esptool merge-bin, never a write to a board).
    /// </summary>
    private (EspImage App, string Flash) Flash(XtensaTestChip test, IdfBootloader bootloader, string message, int minRevFull = 0,
        ushort minEfuseBlockRevision = 0)
    {
        var elf = test.BuildElf(_scratch, "XtApp", message, minEfuseBlockRevision);
        var board = XtensaTestChip.Boards(Path.Combine(_scratch, "targets"),
            ("xt-app", $$"""{ "inherits": "{{test.Target}}", "esp": { "minRevFull": {{minRevFull}} } }""")).Load("xt-app");
        var app = Path.Combine(_scratch, "XtApp.bin");
        using (var output = File.Create(app))
        {
            new EspImageFormat().Package(new LinkedBinary(elf), board, output);
        }

        var flash = Path.Combine(_scratch, "flash.bin");
        var tool = EsptoolTheoryAttribute.Tool!;
        var (exitCode, said) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", test.Cpu, "merge-bin", "-o", flash,
            "--pad-to-size", test.FlashSize, "--flash-mode", "dio", "--flash-freq", test.FlashFreq, "--flash-size", test.FlashSize,
            EspChip.Offset(test.Chip.RomBootOffset), bootloader.File(test.Cpu), "0x8000", XtensaImageTools.PartitionTable,
            "0x10000", app]);
        Assert.True(exitCode == 0, $"esptool merge-bin: {said}");
        return (EspImage.Read(File.ReadAllBytes(app)), flash);
    }

    [XtensaBootloaderTheory]
    [InlineData("esp32", "espflash-4.7.0")]
    [InlineData("esp32", "arduino-esp32-3.3.13")]
    [InlineData("esp32s3", "espflash-4.7.0")]
    [InlineData("esp32s3", "arduino-esp32-3.3.13")]
    public void ESP_IDFs_bootloader_in_QEMU_checks_and_loads_the_app_at_0x10000_and_starts_the_program(string chip, string source)
    {
        var test = XtensaTestChip.Named(chip);
        var bootloader = IdfBootloader.Named(source);
        var message = $"ChipSharp's app started by ESP-IDF's bootloader on the {test.Chip.Name}";
        var (app, flash) = Flash(test, bootloader, message);
        var loader = EspImage.Read(File.ReadAllBytes(bootloader.File(chip)));
        Assert.Contains(bootloader.IdfVersion, Encoding.ASCII.GetString(File.ReadAllBytes(bootloader.File(chip))), StringComparison.Ordinal);

        var printed = XtensaImageTools.Boot(chip, flash, message, "E (");

        // the ROM loaded the bootloader from its boot offset and jumped to it; nothing was refused, and the program's
        // message came last
        Assert.True(printed.Contains($"entry 0x{loader.Entry:x8}", StringComparison.Ordinal), printed);
        Assert.DoesNotContain("E (", printed, StringComparison.Ordinal);
        Assert.True(printed.Contains(message, StringComparison.Ordinal), printed);
        if (!bootloader.LogsInfo)
        {
            return;
        }

        // what it logs at INFO: its banner and the chip's revision, the partition table's factory app, then each of the
        // app's segments as it checks it (process_segment: the copied ones loaded, the DROM and IROM ones mapped) at the
        // offset in the flash where its data is, and the app it verified (its checksum and SHA-256) and loaded
        Assert.Contains($"boot: ESP-IDF {bootloader.IdfVersion} 2nd stage bootloader", printed, StringComparison.Ordinal);
        Assert.Contains($"boot: chip revision: v{QemuRevision / 100}.{QemuRevision % 100}", printed, StringComparison.Ordinal);
        Assert.Matches(@"boot:  \d factory +factory app +00 00 00010000 00100000", printed);
        var data = 0x10000u + EspImage.HeaderSize + EspImage.ExtendedHeaderSize;
        for (var i = 0; i < app.Segments.Count; i++)
        {
            var segment = app.Segments[i];
            data += EspImage.SegmentHeaderSize;
            var how = test.Chip.IsMapped(segment.Address) ? "map" : "load";
            Assert.Contains($"esp_image: segment {i}: paddr={data:x8} vaddr={segment.Address:x8} size={segment.Data.Length:x5}h " +
                $"({segment.Data.Length,6}) {how}", printed, StringComparison.Ordinal);
            data += (uint)segment.Data.Length;
        }

        Assert.Equal(2, app.Segments.Count(s => test.Chip.IsMapped(s.Address)));
        var loaded = printed.IndexOf("boot: Loaded app from partition at offset 0x10000", StringComparison.Ordinal);
        Assert.True(loaded >= 0 && printed.IndexOf(message, StringComparison.Ordinal) > loaded, printed);
    }

    /// <summary>
    /// A C# program as a board's build makes it: 16 KB blocks filling most of the heap (the S3's heap and stack are where
    /// ESP-IDF's bootloader ran from: 0x3fcd8700-0x3fce9700), every byte checked, a deep recursion with a local array on
    /// each level, a DateTime and its format string, a delay.
    /// </summary>
    private static string HeapProgram(int blocks) => $$"""
        using System;
        using ChipSharp.Hardware;

        const int count = {{blocks}};
        var blocks = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            var block = new byte[16 * 1024];
            for (var j = 0; j < block.Length; j++)
            {
                block[j] = (byte)(i * 31 + j * 7);
            }

            blocks[i] = block;
        }

        var bad = 0;
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < blocks[i].Length; j++)
            {
                bad += blocks[i][j] == (byte)(i * 31 + j * 7) ? 0 : 1;
            }
        }

        Timing.DelayMilliseconds(10);
        Console.WriteLine($"heap: {count} blocks of 16 KB, {bad} bad bytes");
        Console.WriteLine($"stack: {Deep(60)}");
        Console.WriteLine(new DateTime(2026, 11, 29, 18, 5, 9).ToString("ddd dd MMM yyyy HH:mm:ss"));
        Console.WriteLine("done");

        static int Deep(int n)
        {
            Span<int> local = stackalloc int[32];
            for (var i = 0; i < local.Length; i++)
            {
                local[i] = n + i;
            }

            return n == 0 ? local[5] : Deep(n - 1) + local[n % 32] - n;
        }
        """;

    [XtensaBootloaderTheory]
    [InlineData("esp32", "esp32-devkitc", 6)]
    [InlineData("esp32s3", "esp32s3-devkitc", 14)]
    public void A_board_builds_app_that_fills_its_heap_runs_behind_both_ESP_IDF_bootloaders_in_QEMU(string chip, string board, int blocks)
    {
        var test = XtensaTestChip.Named(chip);
        var dll = Path.Combine(_scratch, "dll", "XtHeap.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([HeapProgram(blocks)], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "XtHeap"));
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, board),
        });
        Assert.Equal([], EspIdfBootloaderRules.Check(File.ReadAllBytes(build.OutputPath), test.Chip));
        var expected = string.Join("\r\n", $"heap: {blocks} blocks of 16 KB, 0 bad bytes", "stack: 907", "Sun 29 Nov 2026 18:05:09",
            "done");

        foreach (var bootloader in IdfBootloader.All)
        {
            var flash = Path.Combine(_scratch, $"{chip}-{bootloader.Name}.bin");
            var tool = EsptoolTheoryAttribute.Tool!;
            var (exitCode, said) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", chip, "merge-bin", "-o", flash,
                "--pad-to-size", test.FlashSize, "--flash-mode", "dio", "--flash-freq", test.FlashFreq, "--flash-size", test.FlashSize,
                EspChip.Offset(test.Chip.RomBootOffset), bootloader.File(chip), "0x8000", XtensaImageTools.PartitionTable,
                "0x10000", build.OutputPath]);
            Assert.True(exitCode == 0, $"esptool merge-bin: {said}");

            var printed = XtensaImageTools.Boot(chip, flash, "done", "E (", "Unhandled");

            // the bootloader refused nothing and started the program, which used all of that memory as it should
            Assert.DoesNotContain("E (", printed, StringComparison.Ordinal);
            Assert.True(printed.Contains(expected, StringComparison.Ordinal), $"{bootloader.Name}:\n{printed}");
        }
    }

    [XtensaBootloaderTheory]
    [InlineData("esp32", "espflash-4.7.0", 300, 0, "chip revision check failed. Required >= v3.0, found v0.0.")]
    [InlineData("esp32", "arduino-esp32-3.3.13", 300, 0, "chip revision check failed. Required >= v3.0, found v0.0.")]
    [InlineData("esp32s3", "espflash-4.7.0", 2, 0, "chip revision check failed. Required >= v0.2, found v0.0.")]
    [InlineData("esp32s3", "arduino-esp32-3.3.13", 2, 0, "chip revision check failed. Required >= v0.2, found v0.0.")]
    [InlineData("esp32s3", "espflash-4.7.0", 0, 100, "Image requires efuse blk rev >= v1.0, but chip is v0.0")]
    [InlineData("esp32s3", "arduino-esp32-3.3.13", 0, 100, "Image requires efuse blk rev >= v1.0, but chip is v0.0")]
    public void ESP_IDFs_bootloader_in_QEMU_refuses_an_app_for_a_later_chip_or_eFuse_block_revision_as_the_rules_say(string chip,
        string source, int minRevFull, int minEfuseBlockRevision, string refusal)
    {
        var test = XtensaTestChip.Named(chip);
        var message = $"ChipSharp's app for a later {test.Chip.Name}";
        var (app, flash) = Flash(test, IdfBootloader.Named(source), message, minRevFull, (ushort)minEfuseBlockRevision);

        // the rules know it: the one refusal for QEMU's chip, among those for every revision below the image's
        Assert.Equal([refusal], EspIdfBootloaderRules.CheckRevisions(app, EspAppDescription.Read(app.Segments[0].Data), QemuRevision,
            QemuBlockRevision, test.Chip));
        Assert.Contains(refusal, EspIdfBootloaderRules.Check(app.Write(), test.Chip));

        var printed = XtensaImageTools.Boot(chip, flash, "No bootable app partitions", message);

        // the bootloader read the header (or segment 0's description) and refused the app in those words, so it found
        // nothing to boot (and resets); the program never ran
        Assert.Matches($@"E \(\d+\) [\w.]+: {Regex.Escape(refusal)}", printed);
        Assert.Contains("boot: No bootable app partitions in the partition table", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Loaded app from partition", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(message, printed, StringComparison.Ordinal);
    }
}
