using ChipSharp.Build;

namespace ChipSharp.Tests.Measurements;

/// <summary>Where a piece of a linked program comes from: the program's own object (the C# compiled), or the runtime's.</summary>
internal enum PieceOrigin
{
    Program,
    Runtime,
}

/// <summary>What a piece of a linked program is: code, constants, variables with starting values (in flash and RAM), or zeroed variables (RAM only).</summary>
internal enum PieceKind
{
    Code,
    Constants,
    Data,
    Bss,
}

/// <summary>One input section of a linked program (ld.lld's map), or one area of one module (SDCC's): its name, its size.</summary>
internal sealed record LinkedPiece(string Name, PieceOrigin Origin, PieceKind Kind, long Size);

/// <summary>The parts the flash of a build is counted in.</summary>
internal enum FlashPart
{
    /// <summary>The program's code: the C# compiled to machine code (natively), or kept native in a hybrid build.</summary>
    Code,

    /// <summary>The program's constants (string literals, tables, type descriptors).</summary>
    Constants,

    /// <summary>The starting values of the program's variables.</summary>
    Data,

    /// <summary>The runtime: start-up, vectors, console, floats, the library in C; the same for every engine.</summary>
    Runtime,

    /// <summary>The interpreter's virtual machine (an engine with one).</summary>
    Vm,

    /// <summary>The program as bytecode (an engine with one).</summary>
    Bytecode,
}

/// <summary>
/// An engine a program is built with: native (the C# compiled ahead of time, as ChipSharp builds today), interpreter
/// (bytecode run by a VM in C) or hybrid. The harness measures each the same way: the same programs, chips, simulated
/// clocks, the window from the first instruction of <see cref="WindowStart"/> to the end, the waits counted apart. An
/// engine says how to build with it and how to read its build: which pieces of flash are its VM and its bytecode, and
/// which functions' cycles are the program's own.
/// </summary>
internal interface IMeasureEngine
{
    /// <summary>"native", "interpreter", "hybrid": the engine column of the measurements.</summary>
    string Name { get; }

    /// <summary>Why the engine cannot build for <paramref name="chip"/> yet; null when it can.</summary>
    string? Unavailable(MeasureChip chip);

    /// <summary>The options of a build with this engine, from those a native build has.</summary>
    BuildOptions Configure(BuildOptions native);

    /// <summary>The function whose first instruction starts the measured window (the start-up before it is the warm-up).</summary>
    string WindowStart { get; }

    /// <summary>Which part of the flash a piece of the linked program is.</summary>
    FlashPart Part(LinkedPiece piece);

    /// <summary>
    /// Whether the cycles of <paramref name="function"/> are the program's own (the compiled C#, or the VM running its
    /// bytecode) rather than the runtime's; <paramref name="definedByProgram"/>: the code generator's output defines it.
    /// </summary>
    bool IsProgram(string function, bool definedByProgram);
}

/// <summary>The engines, by name.</summary>
internal static class MeasureEngines
{
    public static IReadOnlyList<IMeasureEngine> All { get; } = [new NativeEngine(), new InterpreterEngine(), new HybridEngine()];

    public static IMeasureEngine Get(string name) =>
        All.SingleOrDefault(engine => string.Equals(engine.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"There is no engine '{name}': {string.Join(", ", All.Select(e => e.Name))}.");
}

/// <summary>The C# compiled to the chip's code, as chipsharp build builds it.</summary>
internal sealed class NativeEngine : IMeasureEngine
{
    public string Name => "native";

    public string? Unavailable(MeasureChip chip) => null;

    public BuildOptions Configure(BuildOptions native) => native;

    public string WindowStart => "chipsharp_entry";

    public FlashPart Part(LinkedPiece piece) => piece.Origin == PieceOrigin.Runtime
        ? FlashPart.Runtime
        : piece.Kind switch
        {
            PieceKind.Code => FlashPart.Code,
            PieceKind.Constants => FlashPart.Constants,
            _ => FlashPart.Data,
        };

    public bool IsProgram(string function, bool definedByProgram) => definedByProgram;
}

/// <summary>
/// The interpreter: the program as bytecode, run by a VM in C (M8 wave 1, <c>chipsharp build --engine interpreter</c>). Not
/// built yet: every measurement of it is "not-available", and the comparison says so. To plug it in, once the build
/// takes the engine: <see cref="Configure"/> asks for it (e.g. <c>native with { Engine = "interpreter" }</c>),
/// <see cref="Available"/> turns true, and the VM's functions are named chipsharp_vm_* (with -ffunction-sections, as the
/// chips' runtimes are compiled; on the STM8S103, its C files chipsharp_vm*.c) and its bytecode's symbols
/// chipsharp_bytecode* (or <see cref="Part"/> and <see cref="IsProgram"/> say how else to know them). The runtime's
/// start-up still calls chipsharp_entry, which starts the measured window.
/// </summary>
internal class InterpreterEngine : IMeasureEngine
{
    /// <summary>Whether ChipSharp builds with this engine yet.</summary>
    protected virtual bool Available => false;

    public virtual string Name => "interpreter";

    public string? Unavailable(MeasureChip chip) => Available
        ? null
        : $"the {Name} engine is not built yet (M8 wave 1: chipsharp build --engine {Name})";

    public virtual BuildOptions Configure(BuildOptions native) => native;

    /// <summary>The runtime's start-up calls chipsharp_entry, which runs the VM on the program's bytecode.</summary>
    public string WindowStart => "chipsharp_entry";

    public virtual FlashPart Part(LinkedPiece piece) => piece.Name switch
    {
        _ when IsVm(piece.Name) => FlashPart.Vm,
        _ when IsBytecode(piece.Name) => FlashPart.Bytecode,
        _ => new NativeEngine().Part(piece),
    };

    /// <summary>The program's cycles are the VM's (the bytecode runs in it) and the compiled code's, in a hybrid build.</summary>
    public virtual bool IsProgram(string function, bool definedByProgram) => definedByProgram || IsVm(function);

    /// <summary>A piece or function of the VM: chipsharp_vm and chipsharp_vm_* (an input section .text.chipsharp_vm_run).</summary>
    protected static bool IsVm(string name) => Symbol(name) is "chipsharp_vm" ||
        Symbol(name).StartsWith("chipsharp_vm_", StringComparison.Ordinal);

    /// <summary>A piece of the bytecode: chipsharp_bytecode* (an input section .rodata.chipsharp_bytecode).</summary>
    protected static bool IsBytecode(string name) => Symbol(name).StartsWith("chipsharp_bytecode", StringComparison.Ordinal);

    /// <summary>
    /// The symbol an input section is named after (.text.chipsharp_vm_run's chipsharp_vm_run), or the module an SDCC
    /// piece is of (chipsharp_vm.c/CODE's chipsharp_vm).
    /// </summary>
    private static string Symbol(string name)
    {
        if (name.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash)
        {
            var module = name[..slash];
            return module.EndsWith(".c", StringComparison.Ordinal) ? module[..^2] : module;
        }

        foreach (var prefix in new[] { ".text.", ".rodata.", ".srodata.", ".data.", ".sdata.", ".bss.", ".sbss." })
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return name[prefix.Length..];
            }
        }

        return name.TrimStart('_');
    }
}

/// <summary>
/// The hybrid: some methods compiled, the rest bytecode in the VM (after wave 1). Not built yet, as
/// <see cref="InterpreterEngine"/>; its compiled methods count as <see cref="FlashPart.Code"/>.
/// </summary>
internal sealed class HybridEngine : InterpreterEngine
{
    public override string Name => "hybrid";
}
