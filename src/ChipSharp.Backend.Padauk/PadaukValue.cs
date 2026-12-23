using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// Where one byte of a value is: a constant, a RAM byte, a constant the linker works out (a symbol's address), or the
/// sign of another byte (0 or 0xff, its bit 7), which a sign extension makes without writing it anywhere.
/// </summary>
internal abstract record B;

/// <summary>A byte known when the program is built.</summary>
internal sealed record BConst(int Value) : B;

/// <summary>A byte in RAM. <see cref="Volatile"/>: read each time it is used (a field the interrupt handler writes).</summary>
internal sealed record BMem(Cell Cell, bool Volatile = false) : B;

/// <summary>A byte the linker knows: a byte of a symbol's address.</summary>
internal sealed record BImm(Imm Imm) : B;

/// <summary>0 when bit 7 of <see cref="Of"/> is clear, else 0xff.</summary>
internal sealed record BSign(B Of) : B;

/// <summary>How the bytes past those a cell holds are made: zeros, or copies of the sign.</summary>
internal enum Extension
{
    Zero,
    Sign,
}

/// <summary>
/// A TIR value as the generated code has it: its bytes, low first, and, for an address the generator can follow
/// (<see cref="Address"/>), what it is made from, so that a load or store through it reaches the RAM byte directly, or
/// reads a constant from the table.
/// </summary>
internal sealed class Val
{
    public Val(B[] bytes, PadaukAddress? address = null)
    {
        Bytes = bytes;
        Address = address;
    }

    /// <summary>The bytes; for an address with an index, filled in when the address is first used as a number.</summary>
    public B[] Bytes { get; set; }

    public PadaukAddress? Address { get; }

    public int Size => Bytes.Length;

    /// <summary>True when every byte is a constant.</summary>
    public bool IsConstant => Bytes.All(b => b is BConst);

    /// <summary>The value of a constant (its bytes, low first, read as unsigned and sign-extended from the top byte).</summary>
    public long ConstantValue
    {
        get
        {
            ulong value = 0;
            for (var i = Bytes.Length - 1; i >= 0; i--)
            {
                value = (value << 8) | (uint)((BConst)Bytes[i]).Value;
            }

            var bits = Bytes.Length * 8;
            return bits >= 64 ? (long)value : (long)(value << (64 - bits)) >> (64 - bits);
        }
    }

    public static Val Constant(long value, int size)
    {
        var bytes = new B[size];
        for (var i = 0; i < size; i++)
        {
            bytes[i] = new BConst((int)((value >> (8 * Math.Min(i, 7))) & 0xff));
            if (i >= 8)
            {
                bytes[i] = new BConst(value < 0 ? 0xff : 0);
            }
        }

        return new Val(bytes);
    }

    public static Val OfCells(Cell start, int size, bool isVolatile = false) =>
        new([.. Enumerable.Range(0, size).Select(i => (B)new BMem(start.At(i), isVolatile))]);
}

/// <summary>What an address is made from: a RAM byte, a constant table, or an address the program computed.</summary>
internal abstract record PadaukRoot;

/// <summary>An address in RAM the linker knows: a slot's (<see cref="Slot"/>) or a field's (<see cref="Global"/>) first byte.</summary>
internal sealed record RamRoot(Cell Base, TirSlot? Slot, TirGlobal? Global) : PadaukRoot;

/// <summary>A constant global, in program memory as a table of <c>ret k</c>.</summary>
internal sealed record RomRoot(TirGlobal Global) : PadaukRoot;

/// <summary>
/// An address the program computed (a parameter, what a load read): SDCC's generic pointer, bit 15 set for program
/// memory. <see cref="Memory"/> is what TIR knows of it: <see cref="TirMemory.Variables"/> for RAM only.
/// </summary>
internal sealed record PointerRoot(Val Pointer, TirMemory Memory) : PadaukRoot;

/// <summary>
/// An address: <see cref="Root"/> plus <see cref="Offset"/> bytes, plus the bytes of <see cref="Index"/> when it is
/// not null (a value of 1 or 2 bytes, an element's offset the program works out).
/// </summary>
internal sealed record PadaukAddress(PadaukRoot Root, int Offset, Val? Index);
