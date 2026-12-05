using System.Buffers.Binary;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Hardware;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Rp2350;

/// <summary>A program built for the RP2350's Arm cores: the linked .elf, and what the ELF reader makes of it.</summary>
internal sealed record Rp2350Program(string Elf, ElfFile File);

/// <summary>
/// Builds C# for the Waveshare RP2350-Zero the whole way to its .elf, as <c>chipsharp build -t rp2350-zero</c> does:
/// Roslyn (with ChipSharp.Hardware referenced), the whole-program pass, IL to TIR, the llvm code generator for
/// thumbv8m.main, the runtime "rp2350" on the runtime "armv7m", clang and ld.lld.
/// </summary>
internal static class Rp2350Build
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The board, as its target files say.</summary>
    public static TargetDescription Board => Targets.Load("rp2350-zero");

    /// <summary>The flash (XIP), where the image starts, and the board's 4 MB end.</summary>
    public const uint FlashStart = 0x10000000, FlashEnd = 0x10400000;

    /// <summary>The SRAM: SRAM0-9, 520 KB; its end is the top of the stack.</summary>
    public const uint SramStart = 0x20000000, SramEnd = 0x20082000;

    /// <summary>Compiles <paramref name="source"/> (with ChipSharp.Hardware) and builds it into <paramref name="folder"/>.</summary>
    public static Rp2350Program Build(string source, string name, string folder, TargetDescription? target = null)
    {
        target ??= Board;
        var assembly = CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name);
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);

        // as chipsharp build does: a program that never uses the heap is built for the target without one
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = new Rp2350Runtime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name })
            .Build(code, target);
        return new Rp2350Program(binary.Path, ElfFile.Read(binary.Path));
    }

    /// <summary><paramref name="count"/> words of the program's flash from <paramref name="address"/> on.</summary>
    public static uint[] Words(ElfFile elf, uint address, int count)
    {
        var segment = elf.Segments.Single(s => s.Data.Length > 0 && s.PhysicalAddress <= address
            && address + 4 * (uint)count <= s.PhysicalAddress + (uint)s.Data.Length);
        var offset = (int)(address - segment.PhysicalAddress);
        return [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(segment.Data.AsSpan(offset + 4 * i)))];
    }
}
