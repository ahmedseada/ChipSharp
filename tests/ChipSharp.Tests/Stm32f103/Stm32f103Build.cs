using System.Diagnostics;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Stm32f103;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>A program built for the STM32F103C8: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record Stm32f103Program(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the Blue Pill (the STM32F103C8) the whole way to its .elf, as <c>chipsharp build -t bluepill</c> does:
/// Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for
/// thumbv7m, the runtime "stm32f103" on the runtime "armv7m", clang and ld.lld. And targets of the same chip with
/// another core's facts, written as a later chip's file would (an M4F's FPU, an M7's), to show the base takes them as data.
/// </summary>
internal static class Stm32f103Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("bluepill");

    /// <summary>The flash, where the program is linked (the core finds it at its alias, 0x00000000), and its end: 64 KB.</summary>
    public const uint FlashStart = 0x08000000, FlashEnd = 0x08010000;

    /// <summary>The SRAM and its end, the top of the stack: 20 KB.</summary>
    public const uint SramStart = 0x20000000, SramEnd = 0x20005000;

    /// <summary>
    /// The Blue Pill with the settings of <paramref name="changes"/> (a JSON object, merged over the board's file as a
    /// board inheriting it would), in a folder of target files of its own; e.g. a Cortex-M4F's
    /// <c>{ "triple": "thumbv7em-none-eabihf", "cpu": "cortex-m4", "mfpu": "fpv4-sp-d16", "mfloatAbi": "hard" }</c>.
    /// </summary>
    public static TargetDescription With(string folder, string name, string changes)
    {
        var targets = Path.Combine(folder, "targets");
        CopyFolder(Path.Combine(AppContext.BaseDirectory, "targets"), targets);
        var settings = JsonNode.Parse(changes)!.AsObject();
        settings["name"] = name;
        settings["inherits"] = "bluepill";
        Directory.CreateDirectory(Path.Combine(targets, "board"));
        File.WriteAllText(Path.Combine(targets, "board", name + ".json"), settings.ToJsonString());
        return new TargetLoader(targets).Load(name);
    }

    /// <summary>
    /// Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>; without
    /// the build cache (<paramref name="useCache"/> false) each object is compiled there, named after its file
    /// (stm32f103_usb.c.o), and the linker's map (<c>name.map</c>) names them so.
    /// </summary>
    public static Stm32f103Program Build(string source, string name, string folder, TargetDescription? target = null,
        bool useCache = true) =>
        Build(CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name), name, folder, target ?? Board, useCache);

    /// <summary>Builds the compiled C# <paramref name="assembly"/> into <paramref name="folder"/> for <paramref name="target"/>.</summary>
    public static Stm32f103Program Build(byte[] assembly, string name, string folder, TargetDescription target,
        bool useCache = true)
    {
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = new Stm32f103Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name, UseCache = useCache })
            .Build(code, target);
        return new Stm32f103Program(binary.Path, ElfFile.Read(binary.Path));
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

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
