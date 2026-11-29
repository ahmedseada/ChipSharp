using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Sdk;

namespace ChipSharp.Tests.Xtensa;

/// <summary>A program built for an ESP32 or ESP32-S3 board: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record XtensaProgram(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the Xtensa boards (esp32-devkitc, esp32s3-devkitc) the whole way to the .elf, as <c>chipsharp build</c>
/// does: Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for
/// xtensa, the chip's runtime on the runtime "xtensa", Espressif's clang and ld.lld. Both chips' runtimes have their
/// console (the ESP32's on UART0, the ESP32-S3's on UART0 and its USB Serial/JTAG port, wave 1); for a runtime without one,
/// a program that prints is built with the shared Console.Write and Console.WriteLine (chipsharp_console.c,
/// chipsharp_float_text.c) and <see cref="ConsoleSink"/>, which keeps the text in RAM, for a target with "console"
/// (<see cref="WithConsole"/>).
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

    /// <summary>The tests' console: what the program writes goes into a buffer in RAM, which a debugger could read.</summary>
    public static GeneratedFile ConsoleSink { get; } = new("xtensa_test_console.c", """
        // The tests' console, until the chips' runtimes have their own (UART0): the program's text, kept in RAM.
        char chipsharp_test_console[4096];
        volatile unsigned int chipsharp_test_console_count;

        void chipsharp_console_write(const char *bytes, unsigned int count)
        {
            for (unsigned int i = 0; i < count; i++)
            {
                chipsharp_test_console[chipsharp_test_console_count++ % sizeof chipsharp_test_console] = bytes[i];
            }
        }
        """);

    /// <summary>
    /// The board with "console": true (and the "heap" given, else its own): its runtime's console, or
    /// <see cref="ConsoleSink"/> for a runtime without one.
    /// </summary>
    public static TargetDescription WithConsole(string board, string? heap = null)
    {
        var target = Board(board);
        var settings = target.Settings.DeepClone().AsObject();
        settings["capabilities"]!["console"] = true;
        if (heap is not null)
        {
            settings["capabilities"]!["heap"] = heap;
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
                ["heap"] = heap ?? target.Capabilities.GetValueOrDefault("heap", "false"),
            },
            HeapSize = heap is null ? target.HeapSize : SizeParser.Parse(heap),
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
    public static XtensaProgram Build(byte[] assembly, string name, string folder, TargetDescription target)
    {
        var program = WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = target.Runtime == "esp32s3" ? new Esp32s3Runtime() : new Esp32Runtime();
        var startup = runtime.Startup(target).Files;
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. startup,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            .. target.HasConsole && !HasOwnConsole(startup) ? Console(target) : [],
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new XtensaProgram(binary.Path, ElfFile.Read(binary.Path));
    }

    /// <summary>Whether the chip's runtime has its console: it ships the shared Console.Write (the ESP32's and the S3's).</summary>
    public static bool HasOwnConsole(IEnumerable<GeneratedFile> runtime) =>
        runtime.Any(file => file.FileName == "chipsharp_console.c");

    /// <summary>The shared console's C (and, without a heap, the text of floats it prints with), and the sink.</summary>
    private static IEnumerable<GeneratedFile> Console(TargetDescription target)
    {
        var shared = Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared");
        yield return new GeneratedFile("chipsharp_console.c", File.ReadAllText(Path.Combine(shared, "chipsharp_console.c")));
        if (!target.HasHeap)
        {
            // with a heap, the xtensa runtime has it already
            yield return new GeneratedFile("chipsharp_float_text.c",
                File.ReadAllText(Path.Combine(shared, "chipsharp_float_text.c")));
        }

        yield return ConsoleSink;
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
