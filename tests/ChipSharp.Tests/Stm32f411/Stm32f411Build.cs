using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Stm32f411;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f411;

/// <summary>
/// Builds C# for the Black Pill (the STM32F411CE) the whole way to its .elf, as <c>chipsharp build -t blackpill-f411</c>
/// does: Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for
/// thumbv7em with the hard-float ABI, the runtime "stm32f411" on the runtime "armv7m", clang and ld.lld. And the board
/// with other settings, written as a board file inheriting it would.
/// </summary>
internal static class Stm32f411Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("blackpill-f411");

    /// <summary>The flash, where the program is linked (the core finds it at its alias, 0x00000000), and its end: 512 KB.</summary>
    public const uint FlashStart = 0x08000000, FlashEnd = 0x08080000;

    /// <summary>The SRAM and its end, the top of the stack: 128 KB.</summary>
    public const uint SramStart = 0x20000000, SramEnd = 0x20020000;

    /// <summary>
    /// The Black Pill with the settings of <paramref name="changes"/> (a JSON object, merged over the board's file as a
    /// board inheriting it would), in a folder of target files of its own.
    /// </summary>
    public static TargetDescription With(string folder, string name, string changes)
    {
        var targets = Path.Combine(folder, "targets");
        CopyFolder(Path.Combine(AppContext.BaseDirectory, "targets"), targets);
        var settings = JsonNode.Parse(changes)!.AsObject();
        settings["name"] = name;
        settings["inherits"] = "blackpill-f411";
        Directory.CreateDirectory(Path.Combine(targets, "board"));
        File.WriteAllText(Path.Combine(targets, "board", name + ".json"), settings.ToJsonString());
        return new TargetLoader(targets).Load(name);
    }

    /// <summary>Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>.</summary>
    public static Stm32f103Program Build(string source, string name, string folder, TargetDescription? target = null) =>
        Build(CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name), name, folder, target ?? Board);

    /// <summary>Builds the compiled C# <paramref name="assembly"/> into <paramref name="folder"/> for <paramref name="target"/>.</summary>
    public static Stm32f103Program Build(byte[] assembly, string name, string folder, TargetDescription target)
    {
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = new Stm32f411Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new Stm32f103Program(binary.Path, ElfFile.Read(binary.Path));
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
