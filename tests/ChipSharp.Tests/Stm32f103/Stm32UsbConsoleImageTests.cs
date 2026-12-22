using System.Globalization;
using System.Security.Cryptography;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The STM32 boards' USB console images are the ones F1 left (the USB console's 100 ms wait made to poll changed only the
/// RP2040's, RP2350's and nRF52840's USB consoles, not the STM32s' drivers: stm32f103_usb.c and the DWC2 core's), the
/// same built by the CLI of F1's first parent (7d3ba00^1), of F1's merge (7d3ba00) and of main 2068d69, where they were
/// recorded: a program that uses the console both ways and an empty one, each built for bluepill-usb,
/// blackpill-f411-usb and weact-h743-usb as chipsharp build does, the flash image's start, length and SHA-256 (the bytes
/// the .elf's segments put in flash, as probe-rs writes them, gaps zero: the .elf itself also holds symbols) and the
/// memory report the same. The programs are compiled by the tests' own Roslyn, so the IL is the same on every machine;
/// the images by setup's LLVM.
/// A change that moves one of these images on purpose updates the table, saying why.
/// </summary>
public sealed class Stm32UsbConsoleImageTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private const string Echo = """
        using System;
        using ChipSharp.Hardware;

        Console.WriteLine("hello over USB");
        var count = 0;
        while (true)
        {
            while (Console.KeyAvailable)
            {
                Console.Write((char)Console.Read());
            }

            Console.WriteLine($"tick {count++}");
            Timing.DelayMilliseconds(1000);
        }
        """;

    private const string Empty = "class Program { static void Main() { } }";

    [PicoTheory]
    [MemberData(nameof(References))]
    public async Task The_STM32_USB_console_images_are_byte_for_byte_those_recorded(string board, string program, string expected)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, program + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([program == "Echo" ? Echo : Empty], [PicoBuild.HardwareAssembly], program));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(_scratch, board),
            "--no-cache");

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("note:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(program + ".elf", Path.GetFileName(lines[0]));
        var (start, image) = FlashImage(ElfFile.Read(lines[0]));
        var hash = Convert.ToHexStringLower(SHA256.HashData(image));
        Assert.Equal(expected, string.Create(CultureInfo.InvariantCulture, $"{start:x8}+{image.Length} {hash} {lines[1]}"));
    }

    /// <summary>The bytes the .elf's loaded segments put in flash, from the lowest address, gaps zero; and that address.</summary>
    private static (uint Start, byte[] Image) FlashImage(ElfFile elf)
    {
        var loaded = elf.Segments.Where(segment => segment.Data.Length > 0).ToList();
        var start = loaded.Min(segment => segment.PhysicalAddress);
        var image = new byte[loaded.Max(segment => segment.PhysicalAddress + (uint)segment.Data.Length) - start];
        foreach (var segment in loaded)
        {
            segment.Data.CopyTo(image, (int)(segment.PhysicalAddress - start));
        }

        return (start, image);
    }

    /// <summary>The table: board, program, and "flash start+length SHA-256 report", as main 2068d69 builds them.</summary>
    public static TheoryData<string, string, string> References => new()
    {
        { "bluepill-usb", "Echo",
            "08000000+8656 f86d73da24f7efe09cbda6a452500a8755c2777e59a37581cc5262752dc1872f flash 8.5 KB of 64 KB (13.2%), SRAM 712 bytes of 20 KB (stack 4 KB reserved)" },
        { "bluepill-usb", "Empty",
            "08000000+6504 af032bf9896f436f2d74d923b7b444a0bfe9a03994d3fe1dfd28418076a72e41 flash 6.4 KB of 64 KB (9.9%), SRAM 700 bytes of 20 KB (stack 4 KB reserved)" },
        { "blackpill-f411-usb", "Echo",
            "08000000+9128 0560999deccab40165b8a1503303fc6c3b35795a925c43460381669a08539ad8 flash 8.9 KB of 512 KB (1.7%), SRAM 804 bytes of 128 KB (stack 8 KB reserved)" },
        { "blackpill-f411-usb", "Empty",
            "08000000+6816 9a877257f5bcb239850564d26b78b69a5d3282d6378ae1abbf189886745e2106 flash 6.7 KB of 512 KB (1.3%), SRAM 792 bytes of 128 KB (stack 8 KB reserved)" },
        { "weact-h743-usb", "Echo",
            "08000000+10016 e1b66006e1460d9a96c9b504b668106ddfc3d85447775700b3ccb5642bf40e5b flash 9.8 KB of 2048 KB (0.5%), dtcm 804 bytes of 128 KB (stack 16 KB reserved)" },
        { "weact-h743-usb", "Empty",
            "08000000+7672 c9208dab28032d8c17f94e7562ea5708fed8e68853a8894b070df24b33bad357 flash 7.5 KB of 2048 KB (0.4%), dtcm 792 bytes of 128 KB (stack 16 KB reserved)" },
    };
}
