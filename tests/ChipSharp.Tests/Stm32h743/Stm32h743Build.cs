using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32h743;

/// <summary>A program built for the STM32H743VI: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record Stm32h743Program(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the WeAct MiniSTM32H743 (the STM32H743VI) the whole way to its .elf, as <c>chipsharp build -t
/// weact-h743</c> does: Roslyn (with ChipSharp.Hardware referenced, and the libraries given), the whole-program pass, IL to
/// TIR, the llvm code generator for thumbv7em with the double-precision FPU, the runtime "stm32h743" on the runtime
/// "armv7m", clang and ld.lld.
/// </summary>
internal static class Stm32h743Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("weact-h743");

    /// <summary>The flash, where the program is linked (BOOT_ADD0), and its end: 2 MB.</summary>
    public const uint FlashStart = 0x08000000, FlashEnd = 0x08200000;

    /// <summary>The DTCM (the variables and the stack) and its end, the top of the stack: 128 KB.</summary>
    public const uint DtcmStart = 0x20000000, DtcmEnd = 0x20020000;

    /// <summary>The AXI SRAM (the heap) and its end: 512 KB.</summary>
    public const uint AxiSramStart = 0x24000000, AxiSramEnd = 0x24080000;

    /// <summary>Compiles <paramref name="source"/> (with ChipSharp.Hardware and <paramref name="libraries"/>) and builds it into <paramref name="folder"/>.</summary>
    public static Stm32h743Program Build(string source, string name, string folder, params string[] libraries)
    {
        var bytes = CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location, .. libraries], name);
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(
            IlAssembly.Load(bytes, name + ".dll", [.. libraries.Select(IlAssembly.Load)]), Board);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        var target = module.UsesHeap ? Board : Board.WithoutHeap();
        IArchRuntime runtime = new Stm32h743Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new Stm32h743Program(binary.Path, ElfFile.Read(binary.Path));
    }

    /// <summary>Runs an LLVM tool next to clang (llvm-objdump, llvm-readobj) on <paramref name="arguments"/>: its output.</summary>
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

    /// <summary>The disassembly of one function, from its label to the blank line after it.</summary>
    public static string Function(string code, string name)
    {
        var start = code.IndexOf($"<{name}>:", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not in the program");
        var body = code[start..];
        var end = body.IndexOf("\n\n", StringComparison.Ordinal);
        return end < 0 ? body : body[..end];
    }
}
