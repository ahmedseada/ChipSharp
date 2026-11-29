using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Sdk;

namespace ChipSharp.Tests.Xtensa;

/// <summary>A program built for an ESP32 or ESP32-S3 board: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record XtensaProgram(string Elf, ElfFile File);

/// <summary>
/// A run of an <see cref="XtensaProgram"/> in chipsim (<see cref="XtensaBuild.Run"/>): what it printed on the tests'
/// console, the simulator's result, and the failures' functions it called, in order (<see cref="XtensaBuild.Failures"/>).
/// </summary>
internal sealed record XtensaRun(byte[] Output, SimulationResult Simulation, IReadOnlyList<string> Called)
{
    /// <summary>The program has finished: chipsharp_halt's WAITI with nothing to wake it, no failure stop.</summary>
    public bool Ended => Simulation.ExitCode == 0 &&
        Simulation.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal);

    /// <summary>What it printed, as text.</summary>
    public string Text => Encoding.UTF8.GetString(Output);

    public override string ToString() => $"{Simulation}\ncalled: {string.Join(", ", Called)}\nconsole: {Text}";
}

/// <summary>
/// Builds C# for the Xtensa boards (esp32-devkitc, esp32s3-devkitc) the whole way to the .elf, as <c>chipsharp build</c>
/// does: Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for
/// xtensa, the chip's runtime on the runtime "xtensa", Espressif's clang and ld.lld. The chips' runtimes have no console
/// yet (the milestone's wave 1 brings them): a program that prints is built with the shared Console.Write and
/// Console.WriteLine (chipsharp_console.c, chipsharp_float_text.c) and <see cref="ConsoleSink"/>, which keeps the text in
/// RAM, for a target with "console" (<see cref="WithConsole"/>).
/// </summary>
internal static class XtensaBuild
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The two boards.</summary>
    public static IReadOnlyList<string> Boards { get; } = ["esp32-devkitc", "esp32s3-devkitc"];

    /// <summary>A board, as its target files say.</summary>
    public static TargetDescription Board(string name) => Targets.Load(name);

    /// <summary>
    /// Why the Xtensa tests cannot run here: Espressif's LLVM (esp-clang, the target's "clang.llvm") is not where the
    /// targets look for it, or its ld.lld is not next to its clang; null when they can.
    /// </summary>
    public static readonly Lazy<string?> MissingEspClang = new(() =>
    {
        try
        {
            var clang = Clang;
            var lld = Path.Combine(Path.GetDirectoryName(clang)!, OperatingSystem.IsWindows() ? "ld.lld.exe" : "ld.lld");
            return File.Exists(lld) ? null : $"ld.lld is not next to Espressif's clang ('{clang}').";
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    });

    /// <summary>Espressif's clang, as the toolchain finds it for an Xtensa board.</summary>
    public static string Clang => new ClangToolchain().FindClang(Board(Boards[0]));

    /// <summary>The size of <see cref="ConsoleSink"/>'s buffer.</summary>
    public const int ConsoleSize = 4096;

    /// <summary>
    /// The tests' console: what the program writes goes into a buffer in RAM (<c>chipsharp_test_console</c>, its bytes
    /// counted in <c>chipsharp_test_console_count</c>), which a debugger, or the simulator, reads; once it is full,
    /// <c>chipsharp_test_console_flush</c> is called, where the simulator's hook (<see cref="Run"/>) takes the text out,
    /// and the buffer starts again. <paramref name="size"/> bytes (a run without the hook, as on QEMU, keeps the last of
    /// them).
    /// </summary>
    public static GeneratedFile Sink(int size = ConsoleSize) => new("xtensa_test_console.c", $$"""
        // The tests' console, until the chips' runtimes have their own (UART0): the program's text, kept in RAM.
        char chipsharp_test_console[{{size}}];
        volatile unsigned int chipsharp_test_console_count;

        // the buffer is full: a simulator's hook (or a debugger's breakpoint) takes its text out here
        __attribute__((noinline)) void chipsharp_test_console_flush(void)
        {
            __asm__ volatile("" ::: "memory");
        }

        void chipsharp_console_write(const char *bytes, unsigned int count)
        {
            for (unsigned int i = 0; i < count; i++)
            {
                if (chipsharp_test_console_count == sizeof chipsharp_test_console)
                {
                    chipsharp_test_console_flush();
                    chipsharp_test_console_count = 0;
                }

                chipsharp_test_console[chipsharp_test_console_count++] = bytes[i];
            }
        }
        """);

    /// <summary>The tests' console of <see cref="ConsoleSize"/> bytes (<see cref="Sink"/>).</summary>
    public static GeneratedFile ConsoleSink { get; } = Sink();

    /// <summary>
    /// The tests' console for a run in Espressif's QEMU as well as in chipsim, the same .elf in both: each byte goes to
    /// UART0's FIFO once it has room (UART0 as the ROM leaves it, 115200 baud), and the program's end is semihosting's
    /// exit (SIMCALL, which the chips and chipsim take for a NOP) with what chipsharp_entry returned, or 3 for the failure
    /// stop, once UART0 has sent what it holds; the board's target with <see cref="QemuLinkFlags"/>, which put these ends
    /// in the runtime's way.
    /// </summary>
    public static GeneratedFile QemuSink(string board) => new("xtensa_test_console.c", $$"""
        // The tests' console for QEMU and chipsim: UART0, and semihosting's exit at the end.
        #define UART0 {{(board == "esp32s3-devkitc" ? "0x60000000u" : "0x3FF40000u")}}
        #define REG(address) (*(volatile unsigned int *)(address))

        void chipsharp_console_write(const char *bytes, unsigned int count)
        {
            for (unsigned int i = 0; i < count; i++)
            {
                while (((REG(UART0 + 0x1C) >> 16) & 0xFF) >= 120)
                {
                    // UART_STATUS_REG's TXFIFO_CNT: the 128-byte FIFO is nearly full
                }

                REG(UART0) = (unsigned char)bytes[i];
            }
        }

        // SYS_exit (1) with the code: QEMU stops with it; a NOP on the chips. First the bytes UART0 still holds go out
        // (ESP-IDF's uart_ll_is_tx_idle: TXFIFO_CNT 0, and the transmitter's ST_UTX_OUT idle), as a failure stop's
        // BREAK ends a simulator's run
        static void chipsharp_test_exit(int code)
        {
            while (((REG(UART0 + 0x1C) >> 16) & 0xFF) != 0 || {{(board == "esp32s3-devkitc" ? "((REG(UART0 + 0x6C) >> 4) & 0xF) != 0" : "((REG(UART0 + 0x1C) >> 24) & 0xF) != 0")}})
            {
            }

            register int call __asm__("a2") = 1;
            register int value __asm__("a3") = code;
            __asm__ volatile("simcall" : : "r"(call), "r"(value) : "memory");
        }

        int __real_chipsharp_entry(void);
        void __real_chipsharp_before_halt(void);

        // the program has returned (--wrap=chipsharp_entry)
        int __wrap_chipsharp_entry(void)
        {
            int code = __real_chipsharp_entry();
            chipsharp_test_exit(code);
            return code;
        }

        // the failure stop calls it before its BREAK (--wrap=chipsharp_before_halt)
        void __wrap_chipsharp_before_halt(void)
        {
            __real_chipsharp_before_halt();
            chipsharp_test_exit(3);
        }
        """);

    /// <summary>The link flags of <see cref="QemuSink"/>'s program: its wrappers of the program's end and of the failure stop.</summary>
    public static IReadOnlyList<string> QemuLinkFlags { get; } = ["--wrap=chipsharp_entry", "--wrap=chipsharp_before_halt"];

    /// <summary>The board with "console": true (and the "heap" given), for <see cref="ConsoleSink"/>.</summary>
    public static TargetDescription WithConsole(string board, string? heap = null, IEnumerable<string>? linkFlags = null)
    {
        var target = Board(board);
        var settings = target.Settings.DeepClone().AsObject();
        settings["capabilities"]!["console"] = true;
        if (heap is not null)
        {
            settings["capabilities"]!["heap"] = heap;
        }

        foreach (var flag in linkFlags ?? [])
        {
            settings["link"]!["flags"]!.AsArray().Add(flag);
        }

        return new TargetDescription
        {
            Name = target.Name,
            InheritanceChain = target.InheritanceChain,
            Backend = target.Backend,
            Toolchain = target.Toolchain,
            Runtime = target.Runtime,
            Triple = target.Triple,
            Cpu = target.Cpu,
            PointerSize = target.PointerSize,
            Endian = target.Endian,
            Image = target.Image,
            Flasher = target.Flasher,
            Memory = target.Memory,
            Pins = target.Pins,
            Capabilities = new Dictionary<string, string>(target.Capabilities, StringComparer.OrdinalIgnoreCase)
            {
                ["console"] = "true",
                ["heap"] = heap ?? "false",
            },
            HeapSize = heap is null ? null : SizeParser.Parse(heap),
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }

    /// <summary>What the whole-program pass says of the compiled C# <paramref name="assembly"/> for <paramref name="target"/>.</summary>
    public static AnalysisResult Check(byte[] assembly, string name, TargetDescription target) =>
        WholeProgramPass.Check(IlAssembly.Load(assembly, name + ".dll"), target);

    /// <summary>Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>.</summary>
    public static XtensaProgram Build(string source, string name, string folder, TargetDescription target) =>
        Build(CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name), name, folder, target);

    /// <summary>Builds the compiled C# <paramref name="assembly"/> into <paramref name="folder"/> for <paramref name="target"/>.</summary>
    public static XtensaProgram Build(byte[] assembly, string name, string folder, TargetDescription target,
        GeneratedFile? sink = null)
    {
        var program = WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = target.Runtime == "esp32s3" ? new Esp32s3Runtime() : new Esp32Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            .. target.HasConsole ? Console(target, sink ?? ConsoleSink) : [],
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new XtensaProgram(binary.Path, ElfFile.Read(binary.Path));
    }

    /// <summary>
    /// The heap a program that makes objects is built with for <paramref name="board"/> (the targets have none yet: the
    /// chips' runtimes of wave 1 give it).
    /// </summary>
    public static string Heap(string board) => board == "esp32s3-devkitc" ? "256K" : "128K";

    /// <summary>chipsim's name for the chip of <paramref name="board"/>: "esp32" or "esp32s3".</summary>
    public static string Chip(string board) => board == "esp32s3-devkitc" ? "esp32s3" : "esp32";

    /// <summary>
    /// The functions whose calls a run notes: the failures' of the xtensa runtime (xtensa_failures.c, which stop at the
    /// failure stop), and the stack check's (chipsharp_stack_overflow).
    /// </summary>
    public static IReadOnlyList<string> Failures { get; } =
    [
        .. Regex.Matches(XtensaRuntime.Source(XtensaRuntime.FailuresFileName).Content, @"\bvoid ((?:ChipSharp_Runtime|chipsharp)_\w+)\(")
            .Select(match => match.Groups[1].Value).Where(name => name != "chipsharp_halt_failure").Distinct(),
        "chipsharp_stack_overflow",
    ];

    /// <summary>
    /// Runs <paramref name="program"/>, built for <paramref name="board"/> with the tests' console, in chipsim for at most
    /// <paramref name="milliseconds"/> of simulated time: the text it printed (taken out of the console's buffer by a
    /// hook at chipsharp_test_console_flush each time it fills, and at the end; or, with <see cref="QemuSink"/>, what
    /// UART0 sent), and the failures it called.
    /// </summary>
    public static XtensaRun Run(XtensaProgram program, string board, double milliseconds)
    {
        var symbols = program.File.Symbols;
        var inRam = symbols.TryGetValue("chipsharp_test_console", out var buffer);
        var count = symbols.GetValueOrDefault("chipsharp_test_console_count");
        var text = new List<byte>();
        var called = new List<string>();
        void TakeText(SimulatedChip chip)
        {
            if (!inRam)
            {
                return;
            }

            var esp = (EspXtensaChip)chip;
            var length = Math.Min(esp.Read(count, 4), 1u << 20);
            for (var i = 0u; i < length; i++)
            {
                text.Add((byte)esp.Read(buffer + i, 1));
            }
        }

        var hooks = new Dictionary<int, Action<SimulatedChip>>();
        if (inRam)
        {
            hooks[(int)symbols["chipsharp_test_console_flush"]] = TakeText;
        }

        foreach (var name in Failures)
        {
            if (symbols.TryGetValue(name, out var address))
            {
                hooks[(int)address] = _ => called.Add(name);
            }
        }

        var run = Simulation.Run(new SimulationOptions { Chip = Chip(board), Image = program.Elf, Milliseconds = milliseconds },
            setUp: chip => chip.Hooks = hooks);
        TakeText(run.Chip);
        return new XtensaRun(inRam ? [.. text] : run.SerialOf("UART0"), run, called);
    }

    /// <summary>The shared console's C (and, without a heap, the text of floats it prints with), and the sink.</summary>
    private static IEnumerable<GeneratedFile> Console(TargetDescription target, GeneratedFile sink)
    {
        var shared = Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared");
        yield return new GeneratedFile("chipsharp_console.c", File.ReadAllText(Path.Combine(shared, "chipsharp_console.c")));
        if (!target.HasHeap)
        {
            // with a heap, the xtensa runtime has it already
            yield return new GeneratedFile("chipsharp_float_text.c",
                File.ReadAllText(Path.Combine(shared, "chipsharp_float_text.c")));
        }

        yield return sink;
    }

    /// <summary>Runs an LLVM tool of Espressif's LLVM (llvm-objdump, llvm-readelf) on <paramref name="arguments"/>: its output.</summary>
    public static string Tool(string name, params string[] arguments)
    {
        var path = Path.Combine(Path.GetDirectoryName(Clang)!, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var start = new ProcessStartInfo(path)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{name}: {errors.Result}");
        return output;
    }

    /// <summary>The disassembly of one function of <paramref name="code"/> (llvm-objdump -d's), up to the next blank line.</summary>
    public static string Function(string code, string name)
    {
        var start = code.IndexOf($"<{name}>:", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not in the disassembly.");
        var text = code[start..];
        var end = text.IndexOf("\n\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }
}

/// <summary>A test that builds programs for the Xtensa boards; skipped, with the reason, without Espressif's LLVM.</summary>
public sealed class XtensaFactAttribute : FactAttribute
{
    public XtensaFactAttribute()
    {
        if (XtensaBuild.MissingEspClang.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>
/// A theory that builds programs for the Xtensa boards, once per case, each case in a collection of its own (they run
/// side by side); skipped, with the reason, without Espressif's LLVM.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaTheoryAttribute : TheoryAttribute
{
    public XtensaTheoryAttribute()
    {
        if (XtensaBuild.MissingEspClang.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
