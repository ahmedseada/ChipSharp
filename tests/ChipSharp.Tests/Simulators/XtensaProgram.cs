using System.Diagnostics;
using ChipSharp.Simulators;
using ChipSharp.Tests.Llvm;
using Xunit.Sdk;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The tools the Xtensa simulator's tests build and check with: Espressif's clang (esp-clang: CHIPSHARP_ESP_CLANG, else
/// D:\Tools\esp-clang\esp-clang\bin\clang.exe), its ld.lld and llvm-objdump next to it, and Espressif's QEMU, the
/// independent reference (CHIPSHARP_ESP_QEMU, else D:\Tools\esp-qemu\qemu\bin\qemu-system-xtensa.exe, else
/// qemu-system-xtensa on the PATH). Each says why it is missing, for the tests to skip with.
/// </summary>
internal static class XtensaTools
{
    private const string DefaultClang = @"D:\Tools\esp-clang\esp-clang\bin\clang.exe";
    private const string DefaultQemu = @"D:\Tools\esp-qemu\qemu\bin\qemu-system-xtensa.exe";

    public static string Clang { get; } = Environment.GetEnvironmentVariable("CHIPSHARP_ESP_CLANG") is { Length: > 0 } clang
        ? clang
        : DefaultClang;

    public static string Qemu { get; } = Environment.GetEnvironmentVariable("CHIPSHARP_ESP_QEMU") is { Length: > 0 } qemu
        ? qemu
        : File.Exists(DefaultQemu) ? DefaultQemu : OnPath("qemu-system-xtensa") ?? DefaultQemu;

    /// <summary>An LLVM tool next to esp-clang: ld.lld, llvm-objdump.</summary>
    public static string Tool(string name) =>
        Path.Combine(Path.GetDirectoryName(Clang) ?? "", OperatingSystem.IsWindows() ? name + ".exe" : name);

    /// <summary>Why the tests cannot build Xtensa programs here, or null.</summary>
    public static Lazy<string?> MissingClang { get; } = new(() => File.Exists(Clang) && File.Exists(Tool("ld.lld"))
        ? null
        : $"Espressif's clang (esp-clang, with ld.lld) is not at '{Clang}': install it there, or set CHIPSHARP_ESP_CLANG to its clang.exe.");

    /// <summary>Why the tests cannot run Xtensa programs on Espressif's QEMU here, or null.</summary>
    public static Lazy<string?> MissingQemu { get; } = new(() => MissingClang.Value ?? (File.Exists(Qemu)
        ? null
        : $"Espressif's QEMU is not at '{Qemu}': install it there, or set CHIPSHARP_ESP_QEMU to its qemu-system-xtensa.exe."));

    private static string? OnPath(string name)
    {
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(folder => Path.Combine(folder.Trim('"'), file)).FirstOrDefault(File.Exists);
    }
}

/// <summary>A theory that builds Xtensa programs with esp-clang, each case in a collection of its own: skipped without esp-clang.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaTheoryAttribute : TheoryAttribute
{
    public XtensaTheoryAttribute()
    {
        if (XtensaTools.MissingClang.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A theory that runs Xtensa programs on Espressif's QEMU as well as on chipsim: skipped without esp-clang or QEMU.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class QemuReferenceTheoryAttribute : TheoryAttribute
{
    public QemuReferenceTheoryAttribute()
    {
        if (XtensaTools.MissingQemu.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>
/// A program for the Xtensa simulator's tests (the ESP32's or the ESP32-S3's core), in C and assembly, built with
/// esp-clang (-mcpu esp32 or esp32s3, the integrated assembler: what llvm-mc assembles) and linked by ld.lld into an ELF
/// file in IRAM (code) and DRAM (data, the stack at its top), and run on chipsim (as the ROM's loader leaves the chip)
/// and on Espressif's QEMU (-kernel, from reset): <see cref="StartUp"/> works from both. It sets the windows to one frame,
/// VECBASE to its own vectors (the window overflow and underflow handlers; every other vector reports "!E cause epc
/// excvaddr" and stops, unless the program has its own level1_vector or level3_vector), ATOMCTL (QEMU's S32C1I needs
/// it), PS (WOE, level 0, kernel mode), UART0 fast (QEMU has no baud rate; chipsim's gets the text out quickly), clears
/// .bss, turns the watchdogs off, calls main (CALL8), then stops: SIMCALL's semihosting exit on QEMU (a NOP on the chips),
/// then ChipSharp's halt (WAITI with interrupts off).
/// </summary>
internal sealed class XtensaProgram
{
    public const string StartUp = """
        #include "chip.h"
            .section .vectors, "ax"
            .align 1024
            .global vectors
        vectors:
            .org 0x000
            s32e a0, a5, -16
            s32e a1, a5, -12
            s32e a2, a5, -8
            s32e a3, a5, -4
            rfwo
            .org 0x040
            l32e a0, a5, -16
            l32e a1, a5, -12
            l32e a2, a5, -8
            l32e a3, a5, -4
            rfwu
            .org 0x080
            s32e a0, a9, -16
            l32e a0, a1, -12
            s32e a1, a9, -12
            s32e a2, a9, -8
            s32e a3, a9, -4
            s32e a4, a0, -32
            s32e a5, a0, -28
            s32e a6, a0, -24
            s32e a7, a0, -20
            rfwo
            .org 0x0C0
            l32e a1, a9, -12
            l32e a0, a9, -16
            l32e a7, a1, -12
            l32e a2, a9, -8
            l32e a4, a7, -32
            l32e a3, a9, -4
            l32e a5, a7, -28
            l32e a6, a7, -24
            l32e a7, a7, -20
            rfwu
            .org 0x100
            s32e a0, a13, -16
            l32e a0, a1, -12
            s32e a1, a13, -12
            s32e a2, a13, -8
            s32e a3, a13, -4
            s32e a4, a0, -48
            s32e a5, a0, -44
            s32e a6, a0, -40
            s32e a7, a0, -36
            s32e a8, a0, -32
            s32e a9, a0, -28
            s32e a10, a0, -24
            s32e a11, a0, -20
            rfwo
            .org 0x140
            l32e a1, a13, -12
            l32e a0, a13, -16
            l32e a11, a1, -12
            l32e a2, a13, -8
            l32e a4, a11, -48
            l32e a8, a11, -32
            l32e a3, a13, -4
            l32e a5, a11, -44
            l32e a6, a11, -40
            l32e a7, a11, -36
            l32e a9, a11, -28
            l32e a10, a11, -24
            l32e a11, a11, -20
            rfwu
            .org 0x180
            j unexpected
            .org 0x1C0
            j level3_vector
            .org 0x200
            j unexpected
            .org 0x240
            j unexpected
            .org 0x280
            j unexpected
            .org 0x2C0
            j unexpected
            .org 0x300
            j level1_vector
            .org 0x340
            j level1_vector
            .org 0x3C0
            j unexpected

            .section .text, "ax"
            .literal_position
            .align 4
            .weak level1_vector
            .weak level3_vector
            .global unexpected
        level1_vector:
        level3_vector:
        unexpected:
            movi a2, '!'
            call0 putc0
            rsr.exccause a2
            call0 hex0
            rsr.epc1 a2
            call0 hex0
            rsr.excvaddr a2
            call0 hex0
            movi a2, 10
            call0 putc0
            movi a2, 1
            movi a3, 2
            simcall
            break 1, 15

            .align 4
        putc0:
            movi a3, UART0_BASE
        1:  l32i a4, a3, 0x1C
            extui a4, a4, 16, 8
            bgeui a4, 128, 1b
            s32i a2, a3, 0
            ret
            .align 4
        hex0:
            mov a6, a0
            mov a5, a2
            movi a7, 28
        2:  ssr a7
            srl a2, a5
            extui a2, a2, 0, 4
            movi a3, 10
            blt a2, a3, 3f
            addi a2, a2, 39
        3:  addi a2, a2, 48
            call0 putc0
            addi a7, a7, -4
            bgez a7, 2b
            movi a2, 32
            call0 putc0
            mov a0, a6
            ret

            .global _start
            .align 4
        _start:
            movi a2, 0x1F
            wsr.ps a2
            rsync
            movi a2, 0
            wsr.intenable a2
            movi a2, 1
            wsr.windowstart a2
            movi a2, 0
            wsr.windowbase a2
            rsync
            movi a1, stack_top - 64
            movi a2, stack_top - 16
            addi a3, a1, -16
            s32i a2, a3, 4
            movi a2, vectors
            wsr.vecbase a2
            movi a2, 0x29
            wsr.atomctl a2
            movi a2, 0xFF
            wsr.cpenable a2
            movi a2, UART0_BASE
            movi a3, 2
            s32i a3, a2, 0x14
            movi a2, (1 << 18)
            wsr.ps a2
            rsync
            movi a2, _bss_start
            movi a3, _bss_end
        4:  bgeu a2, a3, 5f
            movi a4, 0
            s32i a4, a2, 0
            addi a2, a2, 4
            j 4b
        5:  call8 watchdogs_off
            call8 main
            .global finish
        finish:
            movi a2, 1
            movi a3, 0
            simcall
            rsil a2, 15
            movi a2, 0
            wsr.intenable a2
        6:  waiti 15
            j 6b
        """;

    /// <summary>chip.h: the addresses the start-up and the programs use, by chip (CHIP_ESP32S3 or not).</summary>
    public const string ChipHeader = """
        #if defined(CHIP_ESP32S3)
        #define UART0_BASE 0x60000000
        #define TIMG0_BASE 0x6001F000
        #define RTC_WDT_CONFIG0 0x60008098
        #define RTC_WDT_PROTECT 0x600080B0
        #define RTC_SWD_CONF 0x600080B4
        #define RTC_SWD_PROTECT 0x600080B8
        #define INTR_MAP_BASE 0x600C2000
        #else
        #define UART0_BASE 0x3FF40000
        #define TIMG0_BASE 0x3FF5F000
        #define RTC_WDT_CONFIG0 0x3FF4808C
        #define RTC_WDT_PROTECT 0x3FF480A4
        #define INTR_MAP_BASE 0x3FF00104
        #endif
        """;

    /// <summary>xt.h: UART0's output, in hex too.</summary>
    public const string Header = """
        #include <stdint.h>
        #include "chip.h"
        #define REG(a) (*(volatile uint32_t *)(a))
        static inline void putc0(char c) { while (((REG(UART0_BASE + 0x1C) >> 16) & 0xFF) >= 120) {} REG(UART0_BASE) = (uint8_t)c; }
        static inline void puts0(const char *s) { while (*s) putc0(*s++); }
        static inline void hex32(uint32_t v) { for (int i = 28; i >= 0; i -= 4) putc0("0123456789abcdef"[(v >> i) & 15]); putc0(' '); }
        """;

    /// <summary>support.c: the watchdogs off (MWDT0, RWDT, the S3's super watchdog), unless the program has its own watchdogs_off.</summary>
    public const string Support = """
        #include "xt.h"
        __attribute__((weak)) void watchdogs_off(void)
        {
            REG(TIMG0_BASE + 0x64) = 0x50D83AA1; REG(TIMG0_BASE + 0x48) = 0; REG(TIMG0_BASE + 0x64) = 0;
            REG(RTC_WDT_PROTECT) = 0x50D83AA1; REG(RTC_WDT_CONFIG0) = 0; REG(RTC_WDT_PROTECT) = 0;
        #if defined(CHIP_ESP32S3)
            REG(RTC_SWD_PROTECT) = 0x8F1D312A; REG(RTC_SWD_CONF) |= 1u << 30; REG(RTC_SWD_PROTECT) = 0;
        #endif
        }
        """;

    private XtensaProgram(string chip, string elf, IReadOnlyDictionary<string, uint> symbols)
    {
        Chip = chip;
        Elf = elf;
        Symbols = symbols;
    }

    /// <summary>"esp32" or "esp32s3".</summary>
    public string Chip { get; }

    public string Elf { get; }

    public IReadOnlyDictionary<string, uint> Symbols { get; }

    /// <summary>The linker script: code in IRAM, data in DRAM (the ESP32's SRAM2, the S3's SRAM1), the stack at its top.</summary>
    public static string LinkerScript(string chip) => chip == "esp32"
        ? Script(0x4008_0000, 0x3FFB_0000)
        : Script(0x4037_8000, 0x3FCB_0000);

    private static string Script(uint iram, uint dram) => $$"""
        MEMORY { iram (rwx) : ORIGIN = 0x{{iram:X8}}, LENGTH = 0x20000
                 dram (rw) : ORIGIN = 0x{{dram:X8}}, LENGTH = 0x30000 }
        ENTRY(_start)
        SECTIONS
        {
          .vectors : { *(.vectors) } > iram
          .text : { *(.literal*) *(.text*) } > iram
          .rodata : { *(.rodata*) } > dram
          .data : { *(.data*) } > dram
          .bss (NOLOAD) : { . = ALIGN(4); _bss_start = .; *(.bss*) *(COMMON) . = ALIGN(4); _bss_end = .; } > dram
          stack_top = ORIGIN(dram) + LENGTH(dram);
        }
        """;

    /// <summary>
    /// Builds <paramref name="files"/> (by name: .c and .S files, and headers) with the start-up, chip.h, xt.h and
    /// support.c for <paramref name="chip"/>, in <paramref name="folder"/>.
    /// </summary>
    public static async Task<XtensaProgram> BuildAsync(string chip, IReadOnlyDictionary<string, string> files, string folder,
        string optimization = "-O2")
    {
        Directory.CreateDirectory(folder);
        var all = new Dictionary<string, string>(files)
        {
            ["start.S"] = StartUp,
            ["chip.h"] = ChipHeader,
            ["xt.h"] = Header,
            ["support.c"] = Support,
            ["link.ld"] = LinkerScript(chip),
        };
        foreach (var (name, text) in all)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), text);
        }

        string[] sources = [.. all.Keys.Where(name => name.EndsWith(".c", StringComparison.Ordinal) || name.EndsWith(".S", StringComparison.Ordinal))];
        var compiled = await Task.WhenAll(sources.Select(file => LlvmTools.RunAsync(XtensaTools.Clang,
            ["--target=xtensa-esp-elf", $"-mcpu={chip}", "-fintegrated-as", optimization, "-ffreestanding", "-nostdlib", "-fwrapv",
                chip == "esp32s3" ? "-DCHIP_ESP32S3" : "-DCHIP_ESP32", "-c", file, "-o", file + ".o"], folder)));
        foreach (var (file, result) in sources.Zip(compiled))
        {
            Assert.True(result.ExitCode == 0, $"clang {file} failed:\n{result}");
        }

        var link = await LlvmTools.RunAsync(XtensaTools.Tool("ld.lld"),
            ["-T", "link.ld", .. sources.Select(file => file + ".o"), "-o", "program.elf"], folder);
        Assert.True(link.ExitCode == 0, $"ld.lld failed:\n{link}");
        var elf = Path.Combine(folder, "program.elf");
        return new XtensaProgram(chip, elf, ChipSharp.Simulators.Esp32.EspXtensaImage.Load(elf, chip == "esp32" ? 0 : 9, chip).Symbols);
    }

    /// <summary>The address of <paramref name="symbol"/>; the test fails when the program has none.</summary>
    public uint Address(string symbol) => Symbols.TryGetValue(symbol, out var address)
        ? address
        : throw new XunitException($"The program has no '{symbol}'.");

    /// <summary>Runs the program on chipsim for at most <paramref name="milliseconds"/>.</summary>
    public SimulationResult RunChipsim(double milliseconds = 1000, Action<SimulatedChip>? setUp = null) =>
        Simulation.Run(new SimulationOptions { Chip = Chip, Image = Elf, Milliseconds = milliseconds }, setUp: setUp);

    /// <summary>
    /// Runs the program on Espressif's QEMU (-machine esp32 or esp32s3, -kernel, semihosting for its exit): UART0's text
    /// and the exit code (0 when main returned; QEMU is stopped after <paramref name="seconds"/>).
    /// </summary>
    public Task<(int ExitCode, string Uart)> RunQemuAsync(int seconds = 60) => RunQemuAsync(Chip, Elf, seconds);

    /// <summary>
    /// Runs <paramref name="elf"/> on Espressif's QEMU's <paramref name="chip"/> (esp32, esp32s3) as
    /// <see cref="RunQemuAsync(int)"/> does: UART0's text (in a file next to the .elf) and QEMU's exit code, what the
    /// program gave semihosting's exit (-1 when it was stopped after <paramref name="seconds"/>).
    /// </summary>
    public static async Task<(int ExitCode, string Uart)> RunQemuAsync(string chip, string elf, int seconds = 60)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(elf))!;
        var output = Path.Combine(folder, "qemu-uart.txt");
        File.Delete(output);
        var start = new ProcessStartInfo(XtensaTools.Qemu)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in (string[])["-machine", chip, "-nographic", "-kernel", Path.GetFileName(elf), "-serial",
            "file:qemu-uart.txt", "-monitor", "none", "-semihosting"])
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("QEMU did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }

        await Task.WhenAll(stdout, stderr);
        return (process.HasExited ? process.ExitCode : -1, File.Exists(output) ? await File.ReadAllTextAsync(output) : "");
    }
}
