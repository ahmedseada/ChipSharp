using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>What the emitter made of a program: the image, and what a native build around it needs to know.</summary>
/// <param name="Image">The <c>.csbc</c> image (see <see cref="BytecodeFormat"/>).</param>
/// <param name="Methods">Each method of the method table, by index.</param>
/// <param name="Externals">Each external of the externals table, by index: what CALL_EXT calls.</param>
/// <param name="DataSymbols">Each symbol of the data-symbol table, by index (e.g. chipsharp_string_type).</param>
/// <param name="Interrupts">The handlers the runtime calls: their method, and the symbol a native build exports.</param>
/// <param name="UsedOpcodes">Every opcode the code has (a VM may leave the others out).</param>
/// <param name="Sizes">How many bytes each part of the image takes.</param>
public sealed record BytecodeProgram(
    byte[] Image,
    IReadOnlyList<BytecodeMethod> Methods,
    IReadOnlyList<BytecodeExternal> Externals,
    IReadOnlyList<string> DataSymbols,
    IReadOnlyList<BytecodeInterrupt> Interrupts,
    IReadOnlySet<Opcode> UsedOpcodes,
    BytecodeSizes Sizes)
{
    /// <summary>True when the program uses the heap (the image's <see cref="BytecodeFlags.UsesHeap"/>).</summary>
    public bool UsesHeap { get; init; }
}

/// <summary>A method of the image.</summary>
/// <param name="Name">The TIR function's name, e.g. <c>Program.Square</c>.</param>
/// <param name="CodeOffset">Where its code starts, from the start of the code.</param>
/// <param name="CodeSize">The bytes of its code.</param>
/// <param name="ParameterCells">The cells of its parameters.</param>
/// <param name="FrameCells">The cells of its frame, the parameters included.</param>
/// <param name="MaxStack">The most cells its operand stack holds.</param>
/// <param name="ReturnCells">The cells of what it returns.</param>
public sealed record BytecodeMethod(string Name, int CodeOffset, int CodeSize, int ParameterCells, int FrameCells, int MaxStack,
    int ReturnCells);

/// <summary>An external function the image calls (an entry of its externals table).</summary>
/// <param name="Name">The TIR name, e.g. <c>ChipSharp.Runtime.WriteLineInt32</c>.</param>
/// <param name="Symbol">The C symbol the runtime defines it under, e.g. <c>ChipSharp_Runtime_WriteLineInt32</c>.</param>
/// <param name="AbiIndex">Its index in <see cref="BytecodeAbi.Externals"/>; null when it is not in that list.</param>
/// <param name="ReturnType">What it returns.</param>
/// <param name="ParameterTypes">What it takes, in order.</param>
/// <param name="ArgumentCells">The cells of its arguments on the operand stack.</param>
/// <param name="ReturnCells">The cells of its result.</param>
public sealed record BytecodeExternal(string Name, string Symbol, int? AbiIndex, TirType ReturnType,
    IReadOnlyList<TirType> ParameterTypes, int ArgumentCells, int ReturnCells)
{
    /// <summary>True for a function of the runtime that makes objects or works on the heap.</summary>
    public bool MakesObjects { get; init; }
}

/// <summary>A handler the runtime calls: its method's index and the symbol a native build exports it under.</summary>
public sealed record BytecodeInterrupt(int Method, string Symbol);

/// <summary>The bytes of each part of an image.</summary>
/// <param name="Code">The code.</param>
/// <param name="Const">The constant data (and the pool).</param>
/// <param name="Tables">The header, the info block and the tables (methods, externals, symbols, interrupts, relocations, roots).</param>
/// <param name="StaticsInit">The statics' initial values.</param>
/// <param name="Names">The names, for the disassembler (none without them).</param>
/// <param name="Statics">The RAM the statics take (not in the image).</param>
public sealed record BytecodeSizes(int Code, int Const, int Tables, int StaticsInit, int Names, int Statics)
{
    /// <summary>The image's bytes without the names: what a chip needs.</summary>
    public int WithoutNames => Code + Const + Tables + StaticsInit;
}
