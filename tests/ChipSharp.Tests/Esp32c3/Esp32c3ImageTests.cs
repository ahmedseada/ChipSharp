using System.Buffers.Binary;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// The image format "esp" for the ESP32-C3: the header of a known .elf (chip id 5, the SuperMini's 4 MB at 80 MHz), the
/// SRAM1 the ROM loads into (below 0x3fcdc710 on the data bus, 0x403dc710 on the instruction bus, never the same bytes
/// twice), the app for ESP-IDF's bootloader (its rules on the C3's own values), and a program built for the board, whose
/// ROM-direct image is byte for byte what the real esptool's elf2image makes of the same .elf, and which esptool's
/// image-info takes as a valid ESP32-C3 image.
/// </summary>
public sealed class Esp32c3ImageTests : IDisposable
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
    public void The_chip_is_esptools_esp32c3_booted_at_0x0_with_chip_id_5()
    {
        var board = Shipped.Load("esp32c3-supermini");
        var chip = EspChip.For(board);

        Assert.Same(EspChip.Esp32c3, chip);
        Assert.Same(EspChip.Esp32c3, EspChip.ById(5));
        Assert.Equal(("ESP32-C3", "esp32c3", (ushort)5, 0u), (chip.Name, chip.Esptool, chip.ChipId, chip.RomBootOffset));
        // the flash's data and instructions are two ranges (no SOC_MMU_DI_VADDR_SHARED), as on the S3
        Assert.False(chip.SharedFlashMapping);
        Assert.True(chip.IsMapped(0x3c000000) && chip.IsMapped(0x42000000) && chip.IsMapped(0x427fffff));
        Assert.False(chip.IsMapped(0x42800000) || chip.IsMapped(0x3fc80000) || chip.IsMapped(0x40380000));
        // esptool's memory types, by which elf2image merges segments: BYTE_ACCESSIBLE starts 32 KB into DRAM
        Assert.Equal(["DRAM"], chip.MemoryTypes(0x3fc80000));
        Assert.Equal(["DRAM", "BYTE_ACCESSIBLE"], chip.MemoryTypes(0x3fc88000));
        Assert.Equal(["IRAM"], chip.MemoryTypes(0x40380000));
        Assert.Equal("0x0", EspChip.Offset(chip.RomBootOffset));
        Assert.Equal(0x0Fu, chip.FlashFrequencies["80m"]); // the ESP32's frequencies
    }

    [Fact]
    public void The_image_of_a_known_elf_has_the_C3s_header()
    {
        byte[] code = [1, 2, 3, 4, 5, 6];
        byte[] data = [0xAA, 0xBB, 0xCC, 0xDD];
        var elf = Esp32c5.EspImageTests.Elf(0x40380000, (0x40380000, code), (0x3fc80100, data));

        var bytes = EspImageFormat.Make(elf, Shipped.Load("esp32c3-supermini"), "known.elf").Write();

        // magic, 2 segments, SPI mode dio (2), 4 MB at 80 MHz (0x20 | 0xF), the entry point
        Assert.Equal([0xE9, 2, 0x02, 0x2F], bytes[..4]);
        Assert.Equal(0x40380000u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
        // the extended header: WP pin 0xEE, drive strengths 0, chip id 5, min revision 0, max 65535, hash appended
        Assert.Equal([0xEE, 0, 0, 0, 5, 0, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 1], bytes[8..24]);
        // the code at its instruction-bus address, the data at its data-bus one
        var image = EspImage.Read(bytes);
        Assert.Equal([0x3fc80100u, 0x40380000u], image.Segments.Select(s => s.Address).Order());
        Assert.Equal(SHA256.HashData(bytes[..^32]), bytes[^32..]);
    }

    [Fact]
    public void A_segment_over_the_ROMs_stack_or_over_the_same_bytes_on_the_other_bus_is_a_build_error()
    {
        var board = Shipped.Load("esp32c3-supermini");

        // the last byte the program may load is 0x3fcdc70f on the data bus, 0x403dc70f on the instruction bus: the ROM's
        // stack, .bss and .data start at 0x3fcdc710
        _ = EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x40380000, (0x3fcdc70c, [1, 2, 3, 4])), board, "ok.elf", app: false);
        _ = EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x40380000, (0x403dc70c, [1, 2, 3, 4])), board, "ok.elf", app: false);
        var over = Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x40380000, (0x3fcdc70d, [1, 2, 3, 4])), board, "big.elf"));
        Assert.Contains("0x3fcdc70d-0x3fcdc710", over.Message);
        // the ROM's own limit: the target's "dram" goes on past it, for what nothing loads (the heap and the stack)
        Assert.Contains("DRAM 0x3fc80000-0x3fcdc70f", over.Message);
        // the instruction cache's 16 KB below SRAM1 is not RAM the ROM loads
        Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(Esp32c5.EspImageTests.Elf(0x4037c000, (0x4037c000, [1, 2, 3, 4])), board, "cache.elf"));

        // code at 0x40380000 and data at 0x3fc80000 are the same SRAM1 bytes: the one loaded second would overwrite the other
        var twice = Assert.Throws<ChipSharpException>(() => EspImageFormat.Make(
            Esp32c5.EspImageTests.Elf(0x40380000, (0x40380000, new byte[64]), (0x3fc80020, new byte[16])), board, "twice.elf"));
        Assert.Contains("which are the same memory of the ESP32-C3", twice.Message);
    }

    [Esp32c5Theory]
    [InlineData("Count")]
    public void The_app_image_keeps_the_bootloaders_rules_and_the_rom_image_has_only_the_programs_segments(string name)
    {
        var board = Esp32c3Build.Board;
        var program = Esp32c3Build.Build(Program, name, _scratch);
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
        Assert.Equal([], EspIdfBootloaderRules.Check(app, EspChip.Esp32c3));
        var image = EspImage.Read(app);
        Assert.Equal(5, image.ChipId);
        Assert.Equal(program.File.Symbols["chipsharp_reset"], image.Entry);
        // the first segment opens with the application description (DRAM, the lowest address), then the code; one
        // zero-length segment mapped from each of the flash's two ranges (DROM, IROM), the rest copied below the
        // bootloader's own SRAM (its loader from 0x3fcce710 on the data bus, 0x403ce710 on the instruction bus)
        Assert.True(EspAppDescription.IsPresent(image.Segments[0].Data));
        Assert.InRange(image.Segments[0].Address, 0x3fc80000u, 0x3fcce710u);
        var mapped = image.Segments.Where(s => EspChip.Esp32c3.IsMapped(s.Address)).ToList();
        Assert.Equal(2, mapped.Count);
        Assert.All(mapped, s => Assert.Empty(s.Data));
        Assert.Single(mapped, s => EspChip.Esp32c3.Drom.Contains(s.Address));
        Assert.Single(mapped, s => EspChip.Esp32c3.Irom.Contains(s.Address));
        Assert.All(image.Segments.Where(s => !EspChip.Esp32c3.IsMapped(s.Address)), s => Assert.True(
            s.Address + (ulong)s.Data.Length <= (s.Address >= 0x40000000 ? 0x403ce710UL : 0x3fcce710UL), $"0x{s.Address:x8}"));
        var rom = EspImage.Read(File.ReadAllBytes(romPath));
        Assert.DoesNotContain(rom.Segments, s => EspChip.Esp32c3.IsMapped(s.Address));
        Assert.Contains("mismatch chip ID, expected 9, found 5", EspIdfBootloaderRules.Check(app, EspChip.Esp32s3));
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
        var program = Esp32c3Build.Build(Program, name, _scratch);
        var path = Path.Combine(_scratch, name + ".bin");
        using (var output = File.Create(path))
        {
            new EspImageFormat().Package(new LinkedBinary(program.Elf), Esp32c3Build.Board, output);
        }

        var info = Esptool("--chip", "esp32c3", "image-info", path);
        Assert.Contains("ESP32-C3", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(valid)", info);
        Assert.DoesNotContain("invalid", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"Entry point: 0x{program.File.Entry:x8}", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Flash size: 4MB", info);
        Assert.Contains("Flash mode: DIO", info);
        Assert.Contains("DROM", info);
        Assert.Contains("IROM", info);

        // esptool's own elf2image of the same ELF, the elf's hash put into the description as ours does: the ROM-direct
        // image, but for the project name (esptool does not know it), byte for byte
        var reference = Path.Combine(_scratch, "reference.bin");
        Esptool("--chip", "esp32c3", "elf2image", "--use-segments", "--flash-mode", "dio", "--flash-freq", "80m",
            "--flash-size", "4MB", "--elf-sha256-offset", "0xb0", "-o", reference, program.Elf);
        var elfHash = SHA256.HashData(File.ReadAllBytes(program.Elf));
        var mine = EspImageFormat.Make(program.File, Esp32c3Build.Board, program.Elf, null, elfHash, app: false).Write();
        var theirs = File.ReadAllBytes(reference);
        string Segments(byte[] bytes) => string.Join(" ", EspImage.Read(bytes).Segments.Select(s => $"{s.Address:x8}+{s.Data.Length}"));
        Assert.Equal(Segments(theirs), Segments(mine));
        Assert.Equal(Convert.ToHexString(theirs), Convert.ToHexString(mine));

        // Name.rom.bin, what chipsharp flash writes at 0x0, is valid for esptool too
        var romPath = Path.Combine(_scratch, name + ".rom.bin");
        using (var romOutput = File.Create(romPath))
        {
            new EspImageFormat().PackageVariant("rom", new LinkedBinary(program.Elf), Esp32c3Build.Board, romOutput);
        }

        Assert.Contains("(valid)", Esptool("--chip", "esp32c3", "image-info", romPath));
    }
}
