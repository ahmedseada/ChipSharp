using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>A program built for the ESP32-C3: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record Esp32c3Program(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the ESP32-C3 SuperMini the whole way to its .elf, as <c>chipsharp build -t esp32c3-supermini</c> does:
/// Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for riscv32,
/// the runtime "esp32c3" on the runtime "riscv32", clang and ld.lld.
/// </summary>
internal static class Esp32c3Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("esp32c3-supermini");

    /// <summary>
    /// SRAM1 on the instruction bus (the code) and on the data bus (the rest), 0x700000 apart, and where the ROM's stack and
    /// data start on each: the end of what the program may load.
    /// </summary>
    public const uint IramStart = 0x40380000, IramEnd = 0x403dc710, DramStart = 0x3fc80000, DramEnd = 0x3fcdc710;

    /// <summary>
    /// The top of the stack: the end of the ROM's stack and start-up memory, free once the ROM has jumped to the program
    /// (the ROM's data its functions use is above).
    /// </summary>
    public const uint StackTop = 0x3fcdef10;

    /// <summary>The instruction bus's address less the data bus's of an SRAM1 byte.</summary>
    public const uint IramDramOffset = 0x700000;

    /// <summary>The board, with the "heap" given (the board's own when null).</summary>
    public static TargetDescription WithHeap(string? heap = null) => With(heap, consolePort: null);

    /// <summary>
    /// The board with its console on <paramref name="consolePort"/> (Esp32c3Runtime's "usb" or "uart0"), as a board file of
    /// one's own that inherits it would have it.
    /// </summary>
    public static TargetDescription WithConsole(string consolePort) => With(heap: null, consolePort);

    private static TargetDescription With(string? heap, string? consolePort)
    {
        var settings = Board.Settings.DeepClone().AsObject();
        if (heap is not null)
        {
            settings["capabilities"]!["heap"] = heap;
        }

        if (consolePort is not null)
        {
            settings[Esp32c3Runtime.ConsolePortSetting] = consolePort;
        }

        var target = Board;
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
                ["heap"] = heap ?? Board.Capabilities["heap"],
            },
            HeapSize = SizeParser.Parse(heap ?? Board.Capabilities["heap"]),
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }

    /// <summary>What the whole-program pass says of the compiled C# <paramref name="assembly"/> for <paramref name="target"/>.</summary>
    public static AnalysisResult Check(byte[] assembly, string name, TargetDescription target) =>
        WholeProgramPass.Check(IlAssembly.Load(assembly, name + ".dll"), target);

    /// <summary>Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>.</summary>
    public static Esp32c3Program Build(string source, string name, string folder, TargetDescription? target = null) =>
        Build(CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name), name, folder, target ?? Board);

    /// <summary>Builds the compiled C# <paramref name="assembly"/> into <paramref name="folder"/> for <paramref name="target"/>.</summary>
    public static Esp32c3Program Build(byte[] assembly, string name, string folder, TargetDescription target)
    {
        var program = WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = new Esp32c3Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new Esp32c3Program(binary.Path, ElfFile.Read(binary.Path));
    }

    /// <summary>Runs an LLVM tool next to clang (llvm-objdump, llvm-readelf) on <paramref name="arguments"/>: its output.</summary>
    public static string Tool(string name, params string[] arguments)
    {
        var start = new ProcessStartInfo(PicoTools.LlvmTool(name))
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
}
