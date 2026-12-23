using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Nrf52840;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>A program built for the nRF52840: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record Nrf52840Program(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the nRF52840 SuperMini the whole way to its .elf, as <c>chipsharp build -t nrf52840-supermini</c> does
/// before the .uf2: Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code
/// generator for thumbv7em with the hard-float ABI, the runtime "nrf52840" on the runtime "armv7m", clang and ld.lld.
/// </summary>
internal static class Nrf52840Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("nrf52840-supermini");

    /// <summary>The flash the program has under Adafruit's bootloader: after the SoftDevice, below the application data.</summary>
    public const uint FlashStart = 0x26000, FlashEnd = 0xEA000;

    /// <summary>The Data RAM after the 8 bytes the MBR and the SoftDevice keep, and its end, the top of the stack.</summary>
    public const uint RamStart = 0x20000008, RamEnd = 0x20040000;

    /// <summary>
    /// Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>; without
    /// the build cache (<paramref name="useCache"/> false) each runtime file's object is &lt;file&gt;.o there, by name in
    /// the linker's map (&lt;name&gt;.map).
    /// </summary>
    public static Nrf52840Program Build(string source, string name, string folder, TargetDescription? target = null,
        bool useCache = true) =>
        Build(CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name), name, folder, target ?? Board, useCache);

    /// <summary>
    /// Builds the compiled C# <paramref name="assembly"/> into <paramref name="folder"/> for <paramref name="target"/>, with
    /// the source trees <paramref name="libraries"/> beside it.
    /// </summary>
    public static Nrf52840Program Build(byte[] assembly, string name, string folder, TargetDescription target, bool useCache = true,
        params SourceLibrary[] libraries)
    {
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = new Nrf52840Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ])
        {
            Libraries = libraries,
        };
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name, UseCache = useCache })
            .Build(code, target);
        return new Nrf52840Program(binary.Path, ElfFile.Read(binary.Path));
    }
}
