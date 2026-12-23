using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>Where a line of assembly is: its file (a .s file, or a file it includes) and its line, from 1.</summary>
public readonly record struct PdkSource(string File, int Line)
{
    public override string ToString() => $"{File}:{Line}";
}

/// <summary>Which byte of a value an operand takes: all of it, its low byte (<c>#&lt;x</c>) or its high byte (<c>#&gt;x</c>).</summary>
public enum PdkSelect : byte
{
    None, Low, High,
}

/// <summary>
/// An operand the assembler cannot know, which the linker fills in: the instruction at word <paramref name="Offset"/> of
/// its section (<paramref name="Op"/>, with <paramref name="Bit"/> for a bit instruction) takes the address of
/// <paramref name="Symbol"/>, a symbol another file defines, or, when that is null, of its own object's section
/// <paramref name="Section"/>; plus <paramref name="Addend"/>, then <paramref name="Select"/>'s byte of it. Addresses are
/// a code area's in words and a RAM area's in bytes, as the linker places them. <paramref name="Operand"/> is the
/// operand as written, for the linker's messages.
/// </summary>
public sealed record PdkRelocation(int Offset, PdkOp Op, int Bit, string? Symbol, int Section, int Addend, PdkSelect Select,
    PdkSource Source, string Operand);

/// <summary>
/// One area of one file (an ASxxxx "area"): a code area's words, or a RAM area's bytes (<c>.ds</c>), and the operands the
/// linker fills in. The linker puts each area's sections, in link order, where the layout has that area
/// (<see cref="PdkLinker"/>).
/// </summary>
/// <param name="Area">The area's name: RESET, INTHEAD, INTSRC, INTTAIL, GSINIT, GSFINAL, CODE, CONST; PREG, DATA.</param>
/// <param name="IsCode">True for program memory (counted in words), false for RAM (in bytes).</param>
/// <param name="Words">A code area's instruction words, the operands the linker fills in 0.</param>
/// <param name="Bytes">A RAM area's bytes; a code area's words.</param>
/// <param name="Alignment">2 when the section must start at an even address (<c>.even</c> in a RAM area), else 1.</param>
public sealed record PdkSection(string Area, bool IsCode, IReadOnlyList<ushort> Words, int Bytes, int Alignment,
    IReadOnlyList<PdkRelocation> Relocations)
{
    /// <summary>The section's size in its area's unit: words in program memory, bytes in RAM.</summary>
    public int Size => IsCode ? Words.Count : Bytes;
}

/// <summary>
/// A symbol a file gives the others: a label (<c>name::</c>, or <c>name:</c> with <c>.globl name</c>) at
/// <paramref name="Value"/> in its section <paramref name="Section"/>, or a number (<c>NAME == 5</c>) when
/// <paramref name="Section"/> is -1.
/// </summary>
public sealed record PdkSymbol(string Name, int Section, int Value, PdkSource Source);

/// <summary>
/// What the assembler makes of one .s file (<see cref="PdkAssembler"/>): its sections, the symbols it gives the others
/// (<see cref="Exports"/>) and the ones it takes from them (<see cref="Imports"/>: each global name it uses or declares
/// with <c>.globl</c> and does not define, as ASxxxx's objects list them).
/// </summary>
public sealed record PdkObject(string FileName, string? Module, PdkCore Core, IReadOnlyList<PdkSection> Sections,
    IReadOnlyList<PdkSymbol> Exports, IReadOnlyList<string> Imports)
{
    /// <summary>The symbols of other files its operands use: what the linker must find, and takes a library file for.</summary>
    public IEnumerable<string> Uses => Sections.SelectMany(section => section.Relocations)
        .Select(relocation => relocation.Symbol).OfType<string>().Distinct(StringComparer.Ordinal);
}
