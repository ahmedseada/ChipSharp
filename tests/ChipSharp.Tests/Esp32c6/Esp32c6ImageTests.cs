using System.Buffers.Binary;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The image format "esp" for the ESP32-C6: the header of a known .elf (chip id 13, the SuperMini's 4 MB at 40 MHz), the
/// SRAM the ROM loads into (below 0x4087c610), the app for ESP-IDF's bootloader (its rules on the C6's own values), and a
/// program built for the board, whose ROM-direct image is byte for byte what the real esptool's elf2image makes of the
/// same .elf, and which esptool's image-info takes as a valid ESP32-C6 image.
/// </summary>
public sealed class Esp32c6ImageTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private const string Program = """
        static class Program
        {
            static int total = 7;
            static int[] table = { 3, 1, 4, 1, 5, 9, 2, 6 };
            static int Main()
            {
                for (int i = 0; i < table.Length; i++)
                {
                    total += table[i] * i;
                }

                return total;
            }
        }
        """;

    [Fact]
    public void The_chip_is_esptools_esp32c6_booted_at_0x0_with_chip_id_13()
    {
        var board = Shipped.Load("esp32c6-supermini");
        var chip = EspChip.For(board);

        Assert.Same(EspChip.Esp32c6, chip);
        Assert.Same(EspChip.Esp32c6, EspChip.ById(13));
        Assert.Equal(("ESP32-C6", "esp32c6", (ushort)13, 0u), (chip.Name, chip.Esptool, chip.ChipId, chip.RomBootOffset));
        Assert.True(chip.SharedFlashMapping); // SOC_MMU_DI_VADDR_SHARED: one flash range for data and instructions
        Assert.True(chip.IsMapped(0x42000000) && chip.IsMapped(0x42ffffff) && !chip.IsMapped(0x43000000));
        Assert.Equal(["DRAM", "BYTE_ACCESSIBLE", "IRAM"], chip.MemoryTypes(0x40800000));
        Assert.Equal("0x0", EspChip.Offset(chip.RomBootOffset));
    }

    [Fact]
    public void The_image_of_a_known_elf_has_the_C6s_header()
    {
        byte[] first = [1, 2, 3, 4, 5, 6];
        byte[] second = [0xAA, 0xBB, 0xCC, 0xDD];
        var elf = Esp32c5.EspImageTests.Elf(0x40800000, (0x40800000, first), (0x40800100, second));

        var bytes = EspImageFormat.Make(elf, Shipped.Load("esp32c6-supermini"), "known.elf").Write();

        // magic, 2 segments, SPI mode dio (2), 4 MB at 40 MHz (0x20 | 0x0), the entry point
        Assert.Equal([0xE9, 2, 0x02, 0x20], bytes[..4]);
        Assert.Equal(0x40800000u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
        // the extended header: WP pin 0xEE, drive strengths 0, chip id 13, min revision 0, max 65535, hash appended
        Assert.Equal([0xEE, 0, 0, 0, 13, 0, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 1], bytes[8..24]);
        Assert.Equal(64 + 32, bytes.Length);
        Assert.Equal(SHA256.HashData(bytes[..64]), bytes[64..]);

        // esptool's "80m" is 0x0 on the C6 too ("workaround for wrong mspi HS div value in ROM")
        var targets = new TargetLoader(ChipSharp.Tests.Build.TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("fast", """{ "inherits": "esp32c6-supermini", "esp": { "flashFreq": "80m" } }""")));
        Assert.Equal((byte)0x20, EspImageFormat.Make(elf, targets.Load("fast"), "x.elf").FlashSizeAndFrequency);
    }

    [Fact]
    public void A_segment_over_the_ROMs_buffers_is_a_build_error()
    {
        var board = Shipped.Load("esp32c6-supermini");

        // the last byte the program may load is 0x4087c60f: the ROM's buffers, stack and data start at 0x4087c610
        _ = EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x40800000, (0x4087c60c, [1, 2, 3, 4])), board, "ok.elf", app: false);
        var over = Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x40800000, (0x4087c60d, [1, 2, 3, 4])), board, "big.elf"));
        Assert.Contains("0x4087c60d-0x4087c610", over.Message);
        Assert.Contains("0x40800000-0x4087c60f", over.Message);
    }

    [Esp32c5Theory]
    [InlineData("Count")]
    public void The_app_image_keeps_the_bootloaders_rules_and_the_rom_image_has_only_the_programs_segments(string name)
    {
        var board = Esp32c6Build.Board;
        var program = Esp32c6Build.Build(Program, name, _scratch);
        var path = Path.Combine(_scratch, name + ".bin");
        using (var output = File.Create(path))
        {
            new EspImageFormat().Package(new LinkedBinary(program.Elf), board, output);
        }

        var romPath = Path.Combine(_scratch, name + ".rom.bin");
        using (var output = File.Create(romPath))
        {
            new EspImageFormat().PackageVariant("rom", new LinkedBinary(program.Elf), board, output);
        }

        var app = File.ReadAllBytes(path);
        Assert.Equal([], EspIdfBootloaderRules.Check(app, EspChip.Esp32c6));
        var image = EspImage.Read(app);
        Assert.Equal(13, image.ChipId);
        Assert.Equal(program.File.Symbols["chipsharp_reset"], image.Entry);
        // two zero-length segments mapped from flash (the C6's bootloader, as the C5's, asserts exactly two), the rest copied
        // below the bootloader's own SRAM (from 0x4086b910)
        Assert.Equal(2, image.Segments.Count(s => EspChip.Esp32c6.IsMapped(s.Address)));
        Assert.All(image.Segments.Where(s => EspChip.Esp32c6.IsMapped(s.Address)), s => Assert.Empty(s.Data));
        Assert.All(image.Segments.Where(s => !EspChip.Esp32c6.IsMapped(s.Address)),
            s => Assert.InRange(s.Address + (ulong)s.Data.Length, 0x40800001UL, 0x4086b910UL));
        var rom = EspImage.Read(File.ReadAllBytes(romPath));
        Assert.DoesNotContain(rom.Segments, s => EspChip.Esp32c6.IsMapped(s.Address));
        Assert.Contains("mismatch chip ID, expected 23, found 13", EspIdfBootloaderRules.Check(app, EspChip.Esp32c5));
    }

    /// <summary>Runs the real esptool (never a write to a board) and returns what it printed.</summary>
    private static string Esptool(params string[] arguments)
    {
        var tool = EsptoolTheoryAttribute.Tool!;
        var start = new System.Diagnostics.ProcessStartInfo(tool.Path)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in tool.Prefix.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"esptool {string.Join(' ', arguments)}: {output}{error.Result}");
        return output + error.Result;
    }

    [EsptoolTheory]
    [InlineData("EspCheck")]
    public void The_real_esptool_accepts_the_images_and_makes_the_same_bytes_from_the_same_elf(string name)
    {
        var program = Esp32c6Build.Build(Program, name, _scratch);
        var path = Path.Combine(_scratch, name + ".bin");
        using (var output = File.Create(path))
        {
            new EspImageFormat().Package(new LinkedBinary(program.Elf), Esp32c6Build.Board, output);
        }

        var info = Esptool("--chip", "esp32c6", "image-info", path);
        Assert.Contains("ESP32-C6", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(valid)", info);
        Assert.DoesNotContain("invalid", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"Entry point: 0x{program.File.Entry:x8}", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Flash size: 4MB", info);
        Assert.Contains("Flash mode: DIO", info);
        Assert.Contains("DROM, IROM", info);

        // esptool's own elf2image of the same ELF, the elf's hash put into the description as ours does: the ROM-direct
        // image, but for the project name (esptool does not know it), byte for byte
        var reference = Path.Combine(_scratch, "reference.bin");
        Esptool("--chip", "esp32c6", "elf2image", "--use-segments", "--flash-mode", "dio", "--flash-freq", "40m",
            "--flash-size", "4MB", "--elf-sha256-offset", "0xb0", "-o", reference, program.Elf);
        var elfHash = SHA256.HashData(File.ReadAllBytes(program.Elf));
        var mine = EspImageFormat.Make(program.File, Esp32c6Build.Board, program.Elf, null, elfHash, app: false).Write();
        var theirs = File.ReadAllBytes(reference);
        string Segments(byte[] bytes) => string.Join(" ", EspImage.Read(bytes).Segments.Select(s => $"{s.Address:x8}+{s.Data.Length}"));
        Assert.Equal(Segments(theirs), Segments(mine));
        Assert.Equal(Convert.ToHexString(theirs), Convert.ToHexString(mine));

        // Name.rom.bin, what chipsharp flash writes at 0x0, is valid for esptool too
        var romPath = Path.Combine(_scratch, name + ".rom.bin");
        using (var romOutput = File.Create(romPath))
        {
            new EspImageFormat().PackageVariant("rom", new LinkedBinary(program.Elf), Esp32c6Build.Board, romOutput);
        }

        Assert.Contains("(valid)", Esptool("--chip", "esp32c6", "image-info", romPath));
    }
}
