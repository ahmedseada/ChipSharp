using System.Buffers.Binary;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>
/// One instruction of a method while it is written: an opcode in its generic form (LD_L with any local, LDC_I32 with
/// any value, ...), a label (the start of a block) or a branch to a block. <see cref="CodeEncoder"/> picks each one's
/// shortest encoding (LD_L_3, LDC_I32_S8, a branch's 8- or 16-bit offset).
/// </summary>
internal sealed class Ins
{
    public InsKind Kind { get; init; }

    public Opcode Op { get; set; }

    public long A { get; set; }

    public long B { get; set; }

    /// <summary>A branch's block, a label's block.</summary>
    public TirBlock? Target { get; init; }

    /// <summary>A branch whose 8-bit offset does not reach: written in its long form.</summary>
    public bool Long { get; set; }

    public override string ToString() => Kind switch
    {
        InsKind.Label => $"{Target!.Name}:",
        InsKind.Branch => $"{Op} -> {Target!.Name}{(Long ? " (long)" : "")}",
        _ => $"{Op} {A} {B}",
    };
}

internal enum InsKind
{
    Op,
    Label,
    Branch,
}

/// <summary>
/// The encoding of a method's instructions: the shortest form of each generic one, the peephole fusions (LD_F_I32,
/// STR_F_I32, LD_G_I32, ST_G_I32, ADD_I32_S8, INC_L) and the branches' offsets, made long where an 8-bit one does not
/// reach, until none changes.
/// </summary>
internal static class CodeEncoder
{
    /// <summary>The fusions of two or three instructions into one, within a block.</summary>
    public static List<Ins> Peephole(List<Ins> code)
    {
        var output = new List<Ins>(code.Count);
        foreach (var ins in code)
        {
            output.Add(ins);
            while (Fuse(output))
            {
            }
        }

        return output;
    }

    private static bool Fuse(List<Ins> code)
    {
        if (code.Count < 2 || code[^1].Kind != InsKind.Op || code[^2].Kind != InsKind.Op)
        {
            return false;
        }

        var (first, second) = (code[^2], code[^1]);
        Ins? fused = (first.Op, second.Op) switch
        {
            (Opcode.AddrOff, Opcode.LdI32) when first.A < 256 => Op(Opcode.LdFI32, first.A),
            (Opcode.AddrOff, Opcode.LdP) when first.A < 256 => Op(Opcode.LdFP, first.A),
            (Opcode.AddrOff, Opcode.StRI32) when first.A < 256 => Op(Opcode.StRFI32, first.A),
            (Opcode.AddrOff, Opcode.StRP) when first.A < 256 => Op(Opcode.StRFP, first.A),
            (Opcode.AddrOff, Opcode.AddrOff) when first.A + second.A < 65536 => Op(Opcode.AddrOff, first.A + second.A),
            (Opcode.AddrG, Opcode.LdI32) when first.A < 65536 => Op(Opcode.LdGI32, first.A),
            (Opcode.AddrG, Opcode.StRI32) when first.A < 65536 => Op(Opcode.StGI32, first.A),
            (Opcode.LdcI32, Opcode.AddI32) when first.A is >= sbyte.MinValue and <= sbyte.MaxValue and not (>= -1 and <= 8)
                => Op(Opcode.AddI32S8, first.A),
            (Opcode.LdcI32, Opcode.SubI32) when -first.A is >= sbyte.MinValue and <= sbyte.MaxValue and not (>= -1 and <= 8)
                => Op(Opcode.AddI32S8, -first.A),
            _ => null,
        };
        if (fused is not null)
        {
            code.RemoveRange(code.Count - 2, 2);
            code.Add(fused);
            return true;
        }

        // LD_L n; LDC k (or ADD_I32_S8 k); ADD; ST_L n -> INC_L n, k
        if (code.Count >= 3 && second.Op == Opcode.StL && second.A < 256 && code[^3].Kind == InsKind.Op
            && code[^3].Op == Opcode.LdL && code[^3].A == second.A && first.Op == Opcode.AddI32S8)
        {
            var local = second.A;
            var amount = first.A;
            code.RemoveRange(code.Count - 3, 3);
            code.Add(new Ins { Kind = InsKind.Op, Op = Opcode.IncL, A = local, B = amount });
            return true;
        }

        if (code.Count >= 4 && second.Op == Opcode.StL && second.A < 256 && first.Op == Opcode.AddI32
            && code[^3] is { Kind: InsKind.Op, Op: Opcode.LdcI32, A: >= sbyte.MinValue and <= sbyte.MaxValue } constant
            && code[^4] is { Kind: InsKind.Op, Op: Opcode.LdL } load && load.A == second.A)
        {
            var (local, amount) = (second.A, constant.A);
            code.RemoveRange(code.Count - 4, 4);
            code.Add(new Ins { Kind = InsKind.Op, Op = Opcode.IncL, A = local, B = amount });
            return true;
        }

        return false;
    }

    private static Ins Op(Opcode op, long a) => new() { Kind = InsKind.Op, Op = op, A = a };

    /// <summary>The method's bytes: the shortest forms, then the branches made long until every offset reaches.</summary>
    public static byte[] Encode(List<Ins> code, Func<long, int> poolIndex)
    {
        while (true)
        {
            var labels = new Dictionary<TirBlock, long>();
            var position = 0L;
            var ends = new long[code.Count];
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].Kind == InsKind.Label)
                {
                    labels[code[i].Target!] = position;
                }

                position += Size(code[i], poolIndex);
                ends[i] = position;
            }

            var changed = false;
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i] is { Kind: InsKind.Branch, Long: false } branch)
                {
                    var offset = labels[branch.Target!] - ends[i];
                    if (offset is < sbyte.MinValue or > sbyte.MaxValue)
                    {
                        branch.Long = true;
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                continue;
            }

            var output = new List<byte>((int)position);
            for (var i = 0; i < code.Count; i++)
            {
                var ins = code[i];
                if (ins.Kind == InsKind.Branch)
                {
                    WriteBranch(output, ins, labels[ins.Target!] - ends[i]);
                }
                else if (ins.Kind == InsKind.Op)
                {
                    Write(output, ins, poolIndex);
                }
            }

            return [.. output];
        }
    }

    private static int Size(Ins ins, Func<long, int> poolIndex)
    {
        if (ins.Kind == InsKind.Label)
        {
            return 0;
        }

        var bytes = new List<byte>();
        if (ins.Kind == InsKind.Branch)
        {
            WriteBranch(bytes, ins, 0);
        }
        else
        {
            Write(bytes, ins, poolIndex);
        }

        return bytes.Count;
    }

    /// <summary>The compare-and-branch opcodes' comparisons: what a long one is written as, with BRTRUE_S16.</summary>
    private static Opcode CompareOf(Opcode branch) => branch switch
    {
        Opcode.BeqS8 => Opcode.EqI32,
        Opcode.BneS8 => Opcode.NeI32,
        Opcode.BltS8 => Opcode.LtI32,
        Opcode.BleS8 => Opcode.LeI32,
        Opcode.BgtS8 => Opcode.GtI32,
        Opcode.BgeS8 => Opcode.GeI32,
        Opcode.BltUS8 => Opcode.LtUI32,
        Opcode.BleUS8 => Opcode.LeUI32,
        Opcode.BgtUS8 => Opcode.GtUI32,
        Opcode.BgeUS8 => Opcode.GeUI32,
        _ => throw new ArgumentOutOfRangeException(nameof(branch), branch, null),
    };

    private static void WriteBranch(List<byte> output, Ins ins, long offset)
    {
        if (!ins.Long)
        {
            output.Add((byte)ins.Op);
            output.Add((byte)(sbyte)offset);
            return;
        }

        var op = ins.Op switch
        {
            Opcode.JmpS8 => Opcode.JmpS16,
            Opcode.BrTrueS8 => Opcode.BrTrueS16,
            Opcode.BrFalseS8 => Opcode.BrFalseS16,
            _ => (Opcode?)null,
        };
        if (op is null)
        {
            output.Add((byte)CompareOf(ins.Op));
            op = Opcode.BrTrueS16;
        }

        if (offset is < short.MinValue or > short.MaxValue)
        {
            throw new Abstractions.ChipSharpException(
                $"A method is too large for bytecode: a branch goes {offset} bytes, more than a 16-bit offset reaches. " +
                "Split the method.");
        }

        output.Add((byte)op.Value);
        Add16(output, offset);
    }

    private static void Write(List<byte> output, Ins ins, Func<long, int> poolIndex)
    {
        var (a, b) = (ins.A, ins.B);
        switch (ins.Op)
        {
            case Opcode.LdL:
                Local(output, a, Opcode.LdL0, Opcode.LdL, Opcode.LdLW);
                return;
            case Opcode.StL:
                Local(output, a, Opcode.StL0, Opcode.StL, Opcode.StLW);
                return;
            case Opcode.LdLL:
                Wide(output, a, Opcode.LdLL, Opcode.LdLLW);
                return;
            case Opcode.StLL:
                Wide(output, a, Opcode.StLL, Opcode.StLLW);
                return;
            case Opcode.AddrL:
                Wide(output, a, Opcode.AddrL, Opcode.AddrLW);
                return;
            case Opcode.LdLN:
                if (a < 256 && b < 256)
                {
                    output.Add((byte)Opcode.LdLN);
                    output.Add((byte)a);
                    output.Add((byte)b);
                }
                else
                {
                    Wide(output, a, Opcode.AddrL, Opcode.AddrLW);
                    Bytes(output, b * 4, Opcode.LdAgg, Opcode.LdAggW);
                }

                return;
            case Opcode.StLN:
                if (a < 256 && b < 256)
                {
                    output.Add((byte)Opcode.StLN);
                    output.Add((byte)a);
                    output.Add((byte)b);
                }
                else
                {
                    Wide(output, a, Opcode.AddrL, Opcode.AddrLW);
                    Bytes(output, b * 4, Opcode.StRAgg, Opcode.StRAggW);
                }

                return;
            case Opcode.AddrK:
                Address(output, a, Opcode.AddrK, Opcode.AddrKW);
                return;
            case Opcode.AddrG:
                Address(output, a, Opcode.AddrG, Opcode.AddrGW);
                return;
            case Opcode.LdGI32 or Opcode.StGI32 or Opcode.LdFI32 or Opcode.LdFP or Opcode.StRFI32 or Opcode.StRFP:
                output.Add((byte)ins.Op);
                if (ins.Op is Opcode.LdGI32 or Opcode.StGI32)
                {
                    Add16(output, a);
                }
                else
                {
                    output.Add((byte)a);
                }

                return;
            case Opcode.AddrOff:
                if (a < 256)
                {
                    output.Add((byte)Opcode.AddrOff);
                    output.Add((byte)a);
                }
                else if (a < 65536)
                {
                    output.Add((byte)Opcode.AddrOffW);
                    Add16(output, a);
                }
                else
                {
                    Constant(output, a);
                    output.Add((byte)Opcode.AddrIdx);
                    output.Add(1);
                }

                return;
            case Opcode.AddrSub:
                if (a < 256)
                {
                    output.Add((byte)Opcode.AddrSub);
                    output.Add((byte)a);
                }
                else
                {
                    Constant(output, -a);
                    output.Add((byte)Opcode.AddrIdx);
                    output.Add(1);
                }

                return;
            case Opcode.AddrIdx:
                if (a < 256)
                {
                    output.Add((byte)Opcode.AddrIdx);
                    output.Add((byte)a);
                }
                else if (a < 65536)
                {
                    output.Add((byte)Opcode.AddrIdxW);
                    Add16(output, a);
                }
                else
                {
                    Constant(output, a);
                    output.Add((byte)Opcode.MulI32);
                    output.Add((byte)Opcode.AddrIdx);
                    output.Add(1);
                }

                return;
            case Opcode.LdAgg:
                Bytes(output, a, Opcode.LdAgg, Opcode.LdAggW);
                return;
            case Opcode.StAgg:
                Bytes(output, a, Opcode.StAgg, Opcode.StAggW);
                return;
            case Opcode.StRAgg:
                Bytes(output, a, Opcode.StRAgg, Opcode.StRAggW);
                return;
            case Opcode.ZeroN:
                Bytes(output, a, Opcode.ZeroN, Opcode.ZeroNW);
                return;
            case Opcode.PopN:
                if (a == 1)
                {
                    output.Add((byte)Opcode.Pop);
                }
                else if (a == 2)
                {
                    output.Add((byte)Opcode.Pop2);
                }
                else
                {
                    for (var left = a; left > 0; left -= Math.Min(left, 255))
                    {
                        output.Add((byte)Opcode.PopN);
                        output.Add((byte)Math.Min(left, 255));
                    }
                }

                return;
            case Opcode.LdcI32:
                Constant(output, a);
                return;
            case Opcode.LdcI64:
                if (a is >= sbyte.MinValue and <= sbyte.MaxValue)
                {
                    output.Add((byte)Opcode.LdcI64S8);
                    output.Add((byte)(sbyte)a);
                }
                else if (a is >= int.MinValue and <= int.MaxValue)
                {
                    output.Add((byte)Opcode.LdcI64S32);
                    Add32(output, a);
                }
                else
                {
                    Wide(output, poolIndex(a), Opcode.Ldk64, Opcode.Ldk64W);
                }

                return;
            case Opcode.Ldk64:
                Wide(output, poolIndex(a), Opcode.Ldk64, Opcode.Ldk64W);
                return;
            case Opcode.LdcF32:
                output.Add((byte)Opcode.LdcF32);
                Add32(output, a);
                return;
            case Opcode.Call:
                Wide(output, a, Opcode.Call, Opcode.CallW);
                return;
            case Opcode.CallExt:
                Wide(output, a, Opcode.CallExt, Opcode.CallExtW);
                return;
            case Opcode.LdFn:
                output.Add((byte)Opcode.LdFn);
                Add16(output, a);
                return;
            case Opcode.LdSym or Opcode.CallI:
                output.Add((byte)ins.Op);
                output.Add(checked((byte)a));
                return;
            case Opcode.IncL:
                output.Add((byte)Opcode.IncL);
                output.Add((byte)a);
                output.Add((byte)(sbyte)b);
                return;
            case Opcode.AddI32S8:
                output.Add((byte)Opcode.AddI32S8);
                output.Add((byte)(sbyte)a);
                return;
        }

        var info = OpcodeTable.Of(ins.Op);
        if (info.Operands != OperandFormat.None)
        {
            throw new InvalidOperationException($"The emitter has no encoding for {info.Name} with operands.");
        }

        output.Add((byte)ins.Op);
    }

    private static void Constant(List<byte> output, long value)
    {
        var v = (int)value;
        if (v is >= -1 and <= 8)
        {
            output.Add((byte)((int)Opcode.LdcI32_0 + v));
        }
        else if (v is >= sbyte.MinValue and <= sbyte.MaxValue)
        {
            output.Add((byte)Opcode.LdcI32S8);
            output.Add((byte)(sbyte)v);
        }
        else if (v is >= short.MinValue and <= short.MaxValue)
        {
            output.Add((byte)Opcode.LdcI32S16);
            Add16(output, v);
        }
        else
        {
            output.Add((byte)Opcode.LdcI32);
            Add32(output, v);
        }
    }

    private static void Local(List<byte> output, long cell, Opcode first, Opcode u8, Opcode u16)
    {
        if (cell < 8)
        {
            output.Add((byte)((int)first + cell));
        }
        else
        {
            Wide(output, cell, u8, u16);
        }
    }

    private static void Wide(List<byte> output, long value, Opcode u8, Opcode u16)
    {
        if (value < 256)
        {
            output.Add((byte)u8);
            output.Add((byte)value);
        }
        else
        {
            output.Add((byte)u16);
            Add16(output, checked((ushort)value));
        }
    }

    private static void Bytes(List<byte> output, long count, Opcode u8, Opcode u16) => Wide(output, count, u8, u16);

    private static void Address(List<byte> output, long offset, Opcode u16, Opcode u32)
    {
        if (offset < 65536)
        {
            output.Add((byte)u16);
            Add16(output, offset);
        }
        else
        {
            output.Add((byte)u32);
            Add32(output, checked((uint)offset));
        }
    }

    private static void Add16(List<byte> output, long value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, unchecked((ushort)value));
        output.AddRange(bytes);
    }

    private static void Add32(List<byte> output, long value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, unchecked((uint)value));
        output.AddRange(bytes);
    }
}
