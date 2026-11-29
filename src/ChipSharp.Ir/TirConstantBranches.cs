namespace ChipSharp.Ir;

/// <summary>
/// The branches on a constant: C#'s <c>if (typeof(T) == typeof(float))</c> in an instance of generic code, which the
/// frontend made true or false, goes one way only, and the code of the other way is never run. The code generators
/// write neither it nor what only it calls or names (the double code of a generic sort's instance for ints), so that a
/// chip whose C has no 64-bit double still takes that instance: the C code generator and the bytecode emitter alike.
/// </summary>
public static class TirConstantBranches
{
    /// <summary>The block <paramref name="branch"/> goes to when its condition is made of constants alone; null for a branch that may go either way.</summary>
    public static TirBlock? Taken(TirBranch branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        return Constant(branch.Condition) switch
        {
            null => null,
            0 => branch.WhenFalse,
            _ => branch.WhenTrue,
        };
    }

    /// <summary>The blocks <paramref name="function"/> reaches from its entry, a branch on a constant going one way only, in no order.</summary>
    public static HashSet<TirBlock> ReachableBlocks(TirFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        var reached = new HashSet<TirBlock>();
        var work = new Stack<TirBlock>();
        if (function.EntryBlock is { } entry)
        {
            work.Push(entry);
        }

        while (work.TryPop(out var block))
        {
            if (!reached.Add(block))
            {
                continue;
            }

            IReadOnlyList<TirBlock> next = block.Terminator switch
            {
                TirBranch branch when Taken(branch) is { } taken => [taken],
                { } terminator => terminator.Targets,
                null => [],
            };
            foreach (var target in next)
            {
                work.Push(target);
            }
        }

        return reached;
    }

    /// <summary>The value of an integer or bool made of constants alone (a constant, a comparison or conversion of them); null for any other.</summary>
    private static long? Constant(TirValue value)
    {
        switch (value)
        {
            case TirConst constant when constant.Type.IsInteger || constant.Type == TirType.Bool:
                return constant.IntegerValue;
            case TirConvert convert when !convert.Type.IsFloat && !convert.Value.Type.IsFloat
                && Constant(convert.Value) is { } converted:
                return Fits(converted, convert.Type, convert.Value.Type, convert.IsUnsigned);
            case TirCompare compare when !compare.Left.Type.IsFloat && !compare.Left.Type.IsAddress
                && Constant(compare.Left) is { } left && Constant(compare.Right) is { } right:
                var bits = compare.Left.Type == TirType.Bool ? 1 : Bits(compare.Left.Type);
                if (bits is null)
                {
                    return null;
                }

                var (signedLeft, signedRight) = (Signed(left, bits.Value), Signed(right, bits.Value));
                var (unsignedLeft, unsignedRight) = (Unsigned(left, bits.Value), Unsigned(right, bits.Value));
                return (compare.Op switch
                {
                    TirCompareOp.Eq => unsignedLeft == unsignedRight,
                    TirCompareOp.Ne => unsignedLeft != unsignedRight,
                    TirCompareOp.Lt => signedLeft < signedRight,
                    TirCompareOp.Le => signedLeft <= signedRight,
                    TirCompareOp.Gt => signedLeft > signedRight,
                    TirCompareOp.Ge => signedLeft >= signedRight,
                    TirCompareOp.LtUnsigned => unsignedLeft < unsignedRight,
                    TirCompareOp.LeUnsigned => unsignedLeft <= unsignedRight,
                    TirCompareOp.GtUnsigned => unsignedLeft > unsignedRight,
                    _ => unsignedLeft >= unsignedRight,
                }) ? 1 : 0;
            default:
                return null;
        }
    }

    /// <summary>A constant converted from <paramref name="from"/> to <paramref name="to"/>, as TIR converts it; null where the width is the target's.</summary>
    private static long? Fits(long value, TirType to, TirType from, bool unsigned)
    {
        var (toBits, fromBits) = (to == TirType.Bool ? 1 : Bits(to), from == TirType.Bool ? 1 : Bits(from));
        if (toBits is null || fromBits is null)
        {
            return null;
        }

        var widened = unsigned || from == TirType.Bool ? (long)Unsigned(value, fromBits.Value) : Signed(value, fromBits.Value);
        return (long)Unsigned(widened, toBits.Value);
    }

    /// <summary>The bits of an integer type; null for nint, whose width only the target knows.</summary>
    private static int? Bits(TirType type) => type.Kind switch
    {
        TirTypeKind.I8 => 8,
        TirTypeKind.I16 => 16,
        TirTypeKind.I32 => 32,
        TirTypeKind.I64 => 64,
        _ => null,
    };

    private static ulong Unsigned(long value, int bits) => bits >= 64 ? (ulong)value : (ulong)value & ((1UL << bits) - 1);

    private static long Signed(long value, int bits) => bits >= 64 ? value : (long)(Unsigned(value, bits) << (64 - bits)) >> (64 - bits);
}
