using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspImages;

/// <summary>
/// The ESP32's and the ESP32-S3's images checked by Espressif's own tools, for a tiny program each built with esp-clang
/// (<see cref="XtensaTestChip.Assembly"/>: the application description and a message in DRAM, code in IRAM that writes
/// the message to UART0): the ROM-direct image byte for byte what esptool's elf2image makes of the same .elf, both images
/// valid for esptool's image-info, the ESP-IDF app's segments as its bootloader wants them; and the ROM-direct image, at
/// the ROM's boot offset of a whole flash image (esptool merge-bin), booted by the chip's own ROM in Espressif's QEMU up to
/// the program's first instructions (the message on UART0). QEMU ships the chips' ROMs and no ESP-IDF bootloader, so the
/// app image (Name.bin, at 0x10000 behind that bootloader) is checked by its rules (<see cref="EspIdfBootloaderRules"/>)
/// and image-info only. Never a write to a board.
/// </summary>
public sealed class XtensaEsptoolTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Runs the real esptool (never a write to a board) and returns what it printed.</summary>
    private static string Esptool(params string[] arguments)
    {
        var tool = EsptoolTheoryAttribute.Tool!;
        var (exitCode, output) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, .. arguments]);
        Assert.True(exitCode == 0, $"esptool {string.Join(' ', arguments)}: {output}");
        return output;
    }

    /// <summary>Both images of <paramref name="elf"/> for the test board, as chipsharp build writes them: Name.bin and Name.rom.bin.</summary>
    private (string App, string Rom) Images(XtensaTestChip test, string elf, string name)
    {
        var board = XtensaTestChip.Boards(Path.Combine(_scratch, "targets")).Load(test.Target);
        var format = new EspImageFormat();
        var app = Path.Combine(_scratch, name + ".bin");
        var rom = Path.Combine(_scratch, name + ".rom.bin");
        using (var output = File.Create(app))
        {
            format.Package(new LinkedBinary(elf), board, output);
        }

        using (var output = File.Create(rom))
        {
            format.PackageVariant(EspImageFormat.RomSuffix, new LinkedBinary(elf), board, output);
        }

        return (app, rom);
    }

    [XtensaEsptoolTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public void The_real_esptool_makes_the_same_ROM_direct_image_of_the_same_elf_and_accepts_both_images(string chip)
    {
        var test = XtensaTestChip.Named(chip);
        var elf = test.BuildElf(_scratch, "XtCheck", "ChipSharp on the " + test.Chip.Name);
        var file = ElfFile.Read(elf);
        var (app, rom) = Images(test, elf, "XtCheck");

        // the app: ESP-IDF's bootloader's rules, at the default partition table's 0x10000
        var appImage = EspImage.Read(File.ReadAllBytes(app));
        Assert.Equal([], EspIdfBootloaderRules.Check(File.ReadAllBytes(app), test.Chip));
        Assert.Equal("XtCheck", EspAppDescription.Read(appImage.Segments[0].Data).ProjectName);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(elf)), EspAppDescription.Read(appImage.Segments[0].Data).ElfSha256);

        // image-info: the header, the chip id, the checksum and the SHA-256 valid; the segments' memory types as esptool's
        // memory map has them, the two mapped ones DROM and IROM
        var info = Esptool("--chip", chip, "image-info", app);
        Assert.Contains($"Chip ID: {test.Chip.ChipId} ({test.Chip.Name})", info);
        Assert.Contains("(valid)", info);
        Assert.DoesNotContain("invalid", info, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Validation hash", info);
        Assert.Contains($"Entry point: 0x{file.Entry:x8}", info);
        Assert.Contains($"Flash size: {test.FlashSize}", info);
        Assert.Contains($"Flash freq: {test.FlashFreq}", info);
        Assert.Contains("Flash mode: DIO", info);
        Assert.Contains("WP pin: 0xee (disabled)", info);
        Assert.Contains($"0x{appImage.Segments[2].Address:x8}", info);
        Assert.Matches(@"(?m)^\s+2\s+0x00000\s+0x[0-9a-f]{8}\s+0x[0-9a-f]{8}\s+DROM\s*$", info);
        Assert.Matches(@"(?m)^\s+3\s+0x00000\s+0x[0-9a-f]{8}\s+0x[0-9a-f]{8}\s+IROM\s*$", info);
        Assert.Contains("DRAM", info);
        Assert.Contains("IRAM", info);

        // esptool's own elf2image of the same .elf (from its segments, which is what the ROM loads), the .elf's hash put
        // into the description as ours does: the same bytes as the ROM-direct image, but for the project name, which
        // esptool does not know
        var reference = Path.Combine(_scratch, "reference.bin");
        Esptool("--chip", chip, "elf2image", "--use-segments", "--flash-mode", "dio", "--flash-freq", test.FlashFreq,
            "--flash-size", test.FlashSize, "--elf-sha256-offset", "0xb0", "-o", reference, elf);
        var board = XtensaTestChip.Boards(Path.Combine(_scratch, "targets")).Load(test.Target);
        var mine = EspImageFormat.Make(file, board, elf, null, SHA256.HashData(File.ReadAllBytes(elf)), app: false).Write();
        var theirs = File.ReadAllBytes(reference);
        string Segments(byte[] b) => string.Join(" ", EspImage.Read(b).Segments.Select(x => $"{x.Address:x8}+{x.Data.Length}"));
        Assert.Equal(Segments(theirs), Segments(mine));
        Assert.Equal(Convert.ToHexString(theirs), Convert.ToHexString(mine));
        Assert.Equal(2, EspImage.Read(mine).Segments.Count); // DRAM, then IRAM

        // Name.rom.bin is that image with the project name in it, valid for esptool too
        var romInfo = Esptool("--chip", chip, "image-info", rom);
        Assert.Contains("(valid)", romInfo);
        Assert.DoesNotContain("invalid", romInfo, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Segments(mine), Segments(File.ReadAllBytes(rom)));
        Assert.DoesNotContain(EspImage.Read(File.ReadAllBytes(rom)).Segments, s => test.Chip.IsMapped(s.Address));
    }

    [XtensaQemuTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public void The_chips_ROM_in_QEMU_boots_the_ROM_direct_image_from_its_boot_offset_and_runs_the_program(string chip)
    {
        var test = XtensaTestChip.Named(chip);
        var message = $"ChipSharp reached its entry on the {test.Chip.Name}";
        var elf = test.BuildElf(_scratch, "XtBoot", message);
        var (_, rom) = Images(test, elf, "XtBoot");

        // the whole flash: 0xFF but for the ROM-direct image at the ROM's boot offset (0x1000, 0x0)
        var flash = Path.Combine(_scratch, "flash.bin");
        Esptool("--chip", chip, "merge-bin", "-o", flash, "--pad-to-size", test.FlashSize, EspChip.Offset(test.Chip.RomBootOffset), rom);
        Assert.Equal(test.FlashSize == "4MB" ? 0x400000 : 0x800000, new FileInfo(flash).Length);

        var printed = Qemu(chip, flash, message);

        // the ROM read the image's header and loaded each segment where it goes, jumped to the entry, and the program
        // wrote its message to UART0
        var image = EspImage.Read(File.ReadAllBytes(rom));
        Assert.Contains("mode:DIO", printed);
        foreach (var segment in image.Segments)
        {
            Assert.Contains($"load:0x{segment.Address:x8},len:", printed);
        }

        Assert.Contains($"entry 0x{image.Entry:x8}", printed);
        Assert.Contains(message, printed);
    }

    /// <summary>Boots <paramref name="flash"/> in QEMU's machine for the chip until UART0 says <paramref name="expected"/> (30 s at most).</summary>
    private static string Qemu(string chip, string flash, string expected)
    {
        var start = new ProcessStartInfo(XtensaImageTools.Qemu!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-nographic", "-machine", chip, "-drive", $"file={flash},if=mtd,format=raw", "-serial", "mon:stdio" })
        {
            start.ArgumentList.Add(argument);
        }

        var printed = new StringBuilder();
        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) => { lock (printed) { printed.AppendLine(e.Data); } };
        process.ErrorDataReceived += (_, e) => { lock (printed) { printed.AppendLine(e.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var until = Stopwatch.StartNew();
        try
        {
            while (until.Elapsed < TimeSpan.FromSeconds(30) && !process.HasExited)
            {
                lock (printed)
                {
                    if (printed.ToString().Contains(expected, StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                Thread.Sleep(50);
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            process.WaitForExit();
        }

        lock (printed)
        {
            return printed.ToString();
        }
    }
}
