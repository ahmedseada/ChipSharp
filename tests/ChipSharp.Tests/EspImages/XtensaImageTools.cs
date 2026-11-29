using System.Diagnostics;
using System.Text;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Esp32c5;
using Xunit.Sdk;

namespace ChipSharp.Tests.EspImages;

/// <summary>
/// The tools the tests of the ESP32's and the ESP32-S3's images use, as this machine has them: Espressif's clang with the
/// Xtensa target and its ld.lld (D:\Tools\esp-clang), which build tiny test programs from assembly, and Espressif's QEMU
/// (D:\Tools\esp-qemu), whose ESP32 and ESP32-S3 machines boot a whole flash image with the chips' own ROMs. Each is null
/// when missing, and the attributes below skip their tests then, with the reason.
/// </summary>
internal static class XtensaImageTools
{
    private const string EspClang = @"D:\Tools\esp-clang";

    /// <summary>esp-clang's clang (--target=xtensa-esp-elf -mcpu=esp32 or esp32s3).</summary>
    public static string? Clang { get; } = Existing(Path.Combine(EspClang, "esp-clang", "bin", "clang.exe"));

    /// <summary>esp-clang's ld.lld, which links Xtensa.</summary>
    public static string? Lld { get; } = Existing(Path.Combine(EspClang, "esp-lld", "bin", "ld.lld.exe"))
        ?? Existing(Path.Combine(EspClang, "esp-clang", "bin", "ld.lld.exe"));

    /// <summary>Espressif's QEMU for Xtensa (machines esp32 and esp32s3), from its folder or the PATH.</summary>
    public static string? Qemu { get; } = Existing(@"D:\Tools\esp-qemu\qemu\bin\qemu-system-xtensa.exe")
        ?? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), OperatingSystem.IsWindows() ? "qemu-system-xtensa.exe" : "qemu-system-xtensa"))
            .FirstOrDefault(File.Exists);

    public static string? MissingToolchain => Clang is null || Lld is null
        ? $"Espressif's clang and ld.lld for Xtensa were not found (in {EspClang})."
        : null;

    /// <summary>
    /// Prebuilt ESP-IDF second-stage bootloaders, one folder per source and chip (<see cref="IdfBootloader.File"/>), and
    /// ESP-IDF's single-app partition table made by its gen_esp32part.py (<see cref="PartitionTable"/>). Vendor binaries,
    /// not in the repository: README.txt there says where each came from.
    /// </summary>
    public const string IdfBootloaders = @"D:\Tools\esp-idf-bootloaders";

    /// <summary>ESP-IDF's partitions_singleapp.csv as a table: nvs, phy_init, and a factory app at 0x10000 (1 MB).</summary>
    public static string PartitionTable => Path.Combine(IdfBootloaders, "partitions-singleapp.bin");

    public static string? MissingBootloaders =>
        IdfBootloader.All.SelectMany(bootloader => new[] { bootloader.File("esp32"), bootloader.File("esp32s3") })
            .Append(PartitionTable).FirstOrDefault(path => !File.Exists(path)) is { } missing
            ? $"ESP-IDF's prebuilt bootloaders and partition table were not found ({missing}; see {IdfBootloaders}\\README.txt)."
            : null;

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    /// <summary>
    /// Boots <paramref name="flash"/> in QEMU's machine for the chip (esp32, esp32s3) until UART0 has said one of
    /// <paramref name="until"/> (30 s at most), and returns what it said.
    /// </summary>
    public static string Boot(string chip, string flash, params string[] until) =>
        Boot(chip, flash, text => until.Any(expected => text.Contains(expected, StringComparison.Ordinal)));

    /// <summary>
    /// Boots <paramref name="flash"/> in QEMU's machine for the chip until what UART0 has said (QEMU's own lines too, each
    /// ending with a newline) makes <paramref name="done"/> true, or for <paramref name="seconds"/> at most, and returns it.
    /// <paramref name="send"/> goes to UART0's input once <paramref name="sendAfter"/> has been said (a newline ends a line,
    /// as a terminal sends it: QEMU's console takes no lone carriage return); <paramref name="arguments"/> are QEMU's more
    /// (e.g. -d trace:memory_region_ops_write -D a log file, which writes every write of a peripheral's register).
    /// </summary>
    public static string Boot(string chip, string flash, Func<string, bool> done, string? send = null, string? sendAfter = null,
        IEnumerable<string>? arguments = null, int seconds = 30)
    {
        // UART0's bytes are UTF-8 both ways (a program's text), without a byte order mark
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(Qemu!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false,
            CreateNoWindow = true, StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        foreach (var argument in new[] { "-nographic", "-machine", chip, "-drive", $"file={flash},if=mtd,format=raw", "-serial", "mon:stdio" }
            .Concat(arguments ?? []))
        {
            start.ArgumentList.Add(argument);
        }

        var printed = new StringBuilder();
        using var process = Process.Start(start)!;
        void Said(DataReceivedEventArgs e)
        {
            if (e.Data is not null) // null: the stream's end
            {
                lock (printed)
                {
                    printed.Append(e.Data).Append('\n');
                }
            }
        }

        process.OutputDataReceived += (_, e) => Said(e);
        process.ErrorDataReceived += (_, e) => Said(e);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var clock = Stopwatch.StartNew();
        var sent = send is null;
        try
        {
            while (clock.Elapsed < TimeSpan.FromSeconds(seconds) && !process.HasExited)
            {
                string text;
                lock (printed)
                {
                    text = printed.ToString();
                }

                if (done(text))
                {
                    break;
                }

                if (!sent && text.Contains(sendAfter ?? "", StringComparison.Ordinal))
                {
                    process.StandardInput.Write(send);
                    process.StandardInput.Flush();
                    sent = true;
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

    /// <summary>Runs a program and returns its exit code and what it printed (both streams).</summary>
    public static (int ExitCode, string Output) Run(string program, IEnumerable<string> arguments, string? folder = null)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = folder ?? Environment.CurrentDirectory,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }
}

/// <summary>
/// A prebuilt ESP-IDF second-stage bootloader in <see cref="XtensaImageTools.IdfBootloaders"/>: <paramref name="Name"/> is
/// its folder, <paramref name="IdfVersion"/> the ESP-IDF version its banner names (and its bytes hold), and
/// <paramref name="LogsInfo"/> whether it logs at INFO (what it loads) or errors only.
/// </summary>
internal sealed record IdfBootloader(string Name, string IdfVersion, bool LogsInfo)
{
    /// <summary>espflash 4.7.0's (espflash/resources/bootloaders: ESP-IDF release/v6.1, its default sdkconfig).</summary>
    public static IdfBootloader Espflash { get; } = new("espflash-4.7.0", "v6.1-829-g9a97f6c54ec", LogsInfo: true);

    /// <summary>
    /// The arduino-esp32 core 3.3.13's (esp32-libs' bootloader_dio_40m.elf, esp32s3-libs' bootloader_dio_80m.elf, made
    /// into images by esptool elf2image as the core's platform.txt does: ESP-IDF v5.5, CONFIG_BOOTLOADER_LOG_LEVEL_ERROR).
    /// </summary>
    public static IdfBootloader Arduino { get; } = new("arduino-esp32-3.3.13", "v5.5.6-436-ga45de8ccca1", LogsInfo: false);

    public static IReadOnlyList<IdfBootloader> All { get; } = [Espflash, Arduino];

    public static IdfBootloader Named(string name) => All.Single(bootloader => bootloader.Name == name);

    /// <summary>The bootloader's image for <paramref name="chip"/> (esp32, esp32s3).</summary>
    public string File(string chip) => Path.Combine(XtensaImageTools.IdfBootloaders, Name, chip, "bootloader.bin");
}

/// <summary>A chip the tests build tiny programs for: esp-clang's -mcpu, UART0's FIFO, the RAM the program loads into.</summary>
/// <param name="Chip">The chip's data.</param>
/// <param name="Cpu">clang's -mcpu.</param>
/// <param name="Uart0">UART0's base: its TX FIFO is the word at it.</param>
/// <param name="Iram">The code's region (origin, size).</param>
/// <param name="Dram">The data's region: the application description first, then the constants and .data.</param>
/// <param name="FlashFreq">The header's frequency.</param>
/// <param name="FlashSize">The board's flash.</param>
internal sealed record XtensaTestChip(EspChip Chip, string Cpu, uint Uart0, (uint Origin, uint Size) Iram, (uint Origin, uint Size) Dram,
    string FlashFreq, string FlashSize)
{
    /// <summary>
    /// The ESP32: code in IRAM from 0x40080000 (128 KB, as ESP-IDF's iram0_0_seg), data in DRAM from 0x3ffb0000 up to the
    /// ROM's data at 0x3ffe0000; UART0 at 0x3ff40000; the DevKitC's 4 MB flash at 40 MHz, as ESP-IDF's default.
    /// </summary>
    public static XtensaTestChip Esp32 { get; } = new(EspChip.Esp32, "esp32", 0x3FF40000, (0x40080000, 0x20000), (0x3FFB0000, 0x30000), "40m", "4MB");

    /// <summary>
    /// The ESP32-S3: code in the first 32 KB of the SRAM both buses see (IRAM 0x40378000, which is DRAM 0x3fc88000), data
    /// in DRAM after it (0x3fc90000) up to where ESP-IDF's bootloader's loader starts (0x3fcdb700); UART0 at 0x60000000;
    /// the DevKitC-1's 8 MB flash at 80 MHz, as ESP-IDF's default.
    /// </summary>
    public static XtensaTestChip Esp32s3 { get; } = new(EspChip.Esp32s3, "esp32s3", 0x60000000, (0x40378000, 0x8000), (0x3FC90000, 0x4B700), "80m", "8MB");

    public static XtensaTestChip Named(string name) => name switch
    {
        "esp32" => Esp32,
        "esp32s3" => Esp32s3,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "esp32 or esp32s3"),
    };

    /// <summary>The test board's target name.</summary>
    public string Target => $"xt-{Cpu}-test";

    /// <summary>
    /// A board file for the chip as the image format and the flasher read it: the two regions (link.code and link.data),
    /// the "esp" settings (chip id, SPI flash dio, the frequency and size) and the "esptool" ones (the chip, the ROM's
    /// boot offset).
    /// </summary>
    public string BoardJson => $$"""
        {
          "name": "{{Target}}",
          "backend": "llvm",
          "pointerSize": 4,
          "endian": "little",
          "image": "esp",
          "flasher": "esptool",
          "memory": {
            "iram": { "origin": "0x{{Iram.Origin:x8}}", "size": "0x{{Iram.Size:x}}" },
            "dram": { "origin": "0x{{Dram.Origin:x8}}", "size": "0x{{Dram.Size:x}}" }
          },
          "link": { "code": "iram", "data": "dram" },
          "esp": { "chipId": {{Chip.ChipId}}, "minRevFull": 0, "maxRevFull": 65535, "flashMode": "dio", "flashFreq": "{{FlashFreq}}", "flashSize": "{{FlashSize}}" },
          "esptool": { "chip": "{{Chip.Esptool}}", "offset": "{{EspChip.Offset(Chip.RomBootOffset)}}", "baud": 460800 }
        }
        """;

    /// <summary>The test boards of both chips, and <paramref name="more"/> targets (which may inherit them), in <paramref name="folder"/>.</summary>
    public static TargetLoader Boards(string folder, params (string Name, string Json)[] more) =>
        new(TargetFiles.Write(folder, [(Esp32.Target, Esp32.BoardJson), (Esp32s3.Target, Esp32s3.BoardJson), .. more]));

    /// <summary>
    /// A program for the chip, in assembly: ESP-IDF's application description (as the C5's esp32c5_app_desc.c has it) at
    /// the start of DRAM, a message after it, and code in IRAM that writes the message to UART0's FIFO, waiting for the
    /// FIFO to empty before each byte, then loops for ever. Its labels are global: the integrated assembler writes the
    /// addend of a local label's address into the word, which ld.lld for Xtensa does not add (it takes the relocation's).
    /// The description's eFuse block revisions are 0 up to 65535 (none), or from <paramref name="minEfuseBlockRevision"/>.
    /// </summary>
    public string Assembly(string message, ushort minEfuseBlockRevision = 0) => $$"""
            .section .esp_app_desc, "aw"
            .global esp_app_desc
        esp_app_desc:
            .word 0xABCD5432
            .word 0
            .space 8
            .ascii "1.0"
            .space 29
            .space 32
            .ascii "00:00:00"
            .space 8
            .ascii "Jan  1 1970"
            .space 5
            .ascii "ChipSharp"
            .space 23
            .space 32
            .short {{minEfuseBlockRevision}}
            .short 65535
            .byte 16
            .space 3
            .space 72

            .section .rodata.message, "a"
            .global message, message_end
        message:
            .ascii "{{message}}\n"
        message_end:

            .section .data.counter, "aw"
            .global counter
            .align 4
        counter:
            .word 0x12345678

            .section .text.start, "ax"
            .align 4
            .global uart_fifo, message_start, message_stop
        uart_fifo:     .word 0x{{Uart0:x8}}
        message_start: .word message
        message_stop:  .word message_end
            .global _start
            .align 4
        _start:
            l32r a2, uart_fifo
            l32r a3, message_start
            l32r a4, message_stop
        1:  l32i a6, a2, 0x1c        /* UART_STATUS: the TX FIFO's count from bit 16 */
            extui a6, a6, 16, 8
            bnez a6, 1b
            l8ui a5, a3, 0
            s32i a5, a2, 0
            addi a3, a3, 1
            blt a3, a4, 1b
        2:  j 2b
        """;

    /// <summary>The linker script: the description first in DRAM, then the constants and .data; the code in IRAM.</summary>
    public string LinkerScript => $$"""
        MEMORY
        {
          iram (rwx) : ORIGIN = 0x{{Iram.Origin:x8}}, LENGTH = 0x{{Iram.Size:x}}
          dram (rw)  : ORIGIN = 0x{{Dram.Origin:x8}}, LENGTH = 0x{{Dram.Size:x}}
        }
        ENTRY(_start)
        SECTIONS
        {
          .dram : { KEEP(*(.esp_app_desc)) *(.rodata*) *(.data*) } > dram
          .iram : { *(.text.start) *(.text*) } > iram
        }
        """;

    /// <summary>Builds <see cref="Assembly"/> with esp-clang and ld.lld into <paramref name="folder"/>; the .elf's path.</summary>
    public string BuildElf(string folder, string name, string message, ushort minEfuseBlockRevision = 0)
    {
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name + ".S");
        var script = Path.Combine(folder, name + ".ld");
        var obj = Path.Combine(folder, name + ".o");
        var elf = Path.Combine(folder, name + ".elf");
        File.WriteAllText(source, Assembly(message, minEfuseBlockRevision), Encoding.ASCII);
        File.WriteAllText(script, LinkerScript, Encoding.ASCII);

        var (compiled, said) = XtensaImageTools.Run(XtensaImageTools.Clang!, ["--target=xtensa-esp-elf", $"-mcpu={Cpu}", "-c", source, "-o", obj]);
        Assert.True(compiled == 0, $"clang: {said}");
        var (linked, linkerSaid) = XtensaImageTools.Run(XtensaImageTools.Lld!, ["-T", script, obj, "-o", elf]);
        Assert.True(linked == 0, $"ld.lld: {linkerSaid}");
        return elf;
    }
}

/// <summary>A test that builds Xtensa programs with esp-clang and checks them with the real esptool; skipped without either.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaEsptoolTheoryAttribute : TheoryAttribute
{
    public XtensaEsptoolTheoryAttribute()
    {
        if (XtensaImageTools.MissingToolchain is { } reason)
        {
            Skip = reason;
        }
        else if (EsptoolTheoryAttribute.Tool is null)
        {
            Skip = "esptool was not found (CHIPSHARP_ESPTOOL, the PATH, D:\\Tools\\esptool\\Scripts, py -m esptool).";
        }
    }
}

/// <summary>A test that also boots an image in Espressif's QEMU; skipped without it, esp-clang or esptool.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaQemuTheoryAttribute : TheoryAttribute
{
    public XtensaQemuTheoryAttribute()
    {
        if (XtensaImageTools.MissingToolchain is { } reason)
        {
            Skip = reason;
        }
        else if (EsptoolTheoryAttribute.Tool is null)
        {
            Skip = "esptool was not found (CHIPSHARP_ESPTOOL, the PATH, D:\\Tools\\esptool\\Scripts, py -m esptool).";
        }
        else if (XtensaImageTools.Qemu is null)
        {
            Skip = "Espressif's QEMU (qemu-system-xtensa) was not found (D:\\Tools\\esp-qemu, the PATH).";
        }
    }
}

/// <summary>
/// A test that boots an ESP-IDF app in Espressif's QEMU behind ESP-IDF's own bootloader; skipped without QEMU, esp-clang,
/// esptool or the prebuilt bootloaders (<see cref="XtensaImageTools.IdfBootloaders"/>).
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaBootloaderTheoryAttribute : TheoryAttribute
{
    public XtensaBootloaderTheoryAttribute()
    {
        if (new XtensaQemuTheoryAttribute().Skip is { } reason)
        {
            Skip = reason;
        }
        else if (XtensaImageTools.MissingBootloaders is { } missing)
        {
            Skip = missing;
        }
    }
}
