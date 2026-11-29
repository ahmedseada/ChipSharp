namespace ChipSharp.Simulators.Xtensa;

/// <summary>
/// The single-precision arithmetic of the Xtensa Floating-Point Coprocessor as the ESP32 and ESP32-S3 have it (the DFPU,
/// single precision only; Xtensa ISA Reference Manual, 4.3.13): IEEE 754 binary32 with subnormals, the four rounding
/// modes of FCR.RM (0 to nearest, ties to even; 1 toward zero; 2 toward +infinity; 3 toward -infinity) and the five flags
/// FSR collects (<see cref="Inexact"/>, <see cref="Underflow"/> (tiny after rounding, and inexact), <see cref="Overflow"/>,
/// <see cref="DivideByZero"/>, <see cref="Invalid"/>); no exceptions are taken. A result is computed exactly and rounded
/// once (MADD.S and MSUB.S are fused). NaNs: a signaling NaN operand raises Invalid; a NaN operand gives a NaN result,
/// quieted (bit 22 set): of two operands the second's when it is one, else the first's; of MADD.S's three the
/// accumulator's, then the second factor's, then the first's; an invalid operation (inf - inf, 0 × inf, sqrt of a
/// negative) gives the default NaN, 0x7FC0_0000. Values are their bit patterns.
/// </summary>
public static class XtensaFloat
{
    /// <summary>The flags, as FSR has them from bit 7 (and FCR's enables from bit 2).</summary>
    public const int Inexact = 1, Underflow = 2, Overflow = 4, DivideByZero = 8, Invalid = 16;

    /// <summary>The rounding modes (FCR.RM, and what ROUND.S, TRUNC.S, CEIL.S and FLOOR.S use).</summary>
    public const int ToNearest = 0, TowardZero = 1, Upward = 2, Downward = 3;

    /// <summary>The default NaN.</summary>
    public const uint DefaultNaN = 0x7FC0_0000;

    private const uint SignBit = 0x8000_0000, QuietBit = 0x0040_0000, Infinity = 0x7F80_0000;

    public static bool IsNaN(uint a) => (a & 0x7FFF_FFFF) > Infinity;

    private static bool IsSignalingNaN(uint a) => IsNaN(a) && (a & QuietBit) == 0;

    private static bool IsInfinity(uint a) => (a & 0x7FFF_FFFF) == Infinity;

    private static bool IsZero(uint a) => (a & 0x7FFF_FFFF) == 0;

    /// <summary>a + b.</summary>
    public static uint Add(uint a, uint b, int mode, ref int flags) => AddSigned(a, b, mode, ref flags);

    /// <summary>a - b.</summary>
    public static uint Subtract(uint a, uint b, int mode, ref int flags)
    {
        if (IsNaN(a) || IsNaN(b))
        {
            return PickNaN(a, b, ref flags);
        }

        return AddSigned(a, b ^ SignBit, mode, ref flags);
    }

    /// <summary>a × b.</summary>
    public static uint Multiply(uint a, uint b, int mode, ref int flags)
    {
        if (IsNaN(a) || IsNaN(b))
        {
            return PickNaN(a, b, ref flags);
        }

        var sign = (a ^ b) & SignBit;
        if (IsInfinity(a) || IsInfinity(b))
        {
            if (IsZero(a) || IsZero(b))
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            return sign | Infinity;
        }

        if (IsZero(a) || IsZero(b))
        {
            return sign;
        }

        var (ma, ea) = Unpack(a);
        var (mb, eb) = Unpack(b);
        return RoundPack(sign != 0, ea + eb, ma * mb, mode, ref flags);
    }

    /// <summary>
    /// accumulator + a × b (or - a × b, <paramref name="negateProduct"/>), rounded once: MADD.S and MSUB.S.
    /// </summary>
    public static uint MultiplyAdd(uint accumulator, uint a, uint b, bool negateProduct, int mode, ref int flags)
    {
        if (IsNaN(accumulator) || IsNaN(a) || IsNaN(b))
        {
            if (IsSignalingNaN(accumulator) || IsSignalingNaN(a) || IsSignalingNaN(b))
            {
                flags |= Invalid;
            }

            if ((IsInfinity(a) && IsZero(b)) || (IsZero(a) && IsInfinity(b)))
            {
                flags |= Invalid;
            }

            return (IsNaN(accumulator) ? accumulator : IsNaN(b) ? b : a) | QuietBit;
        }

        var productSign = ((a ^ b) & SignBit) ^ (negateProduct ? SignBit : 0);
        if (IsInfinity(a) || IsInfinity(b))
        {
            if (IsZero(a) || IsZero(b))
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            if (IsInfinity(accumulator) && (accumulator & SignBit) != productSign)
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            return productSign | Infinity;
        }

        if (IsInfinity(accumulator))
        {
            return accumulator;
        }

        if (IsZero(a) || IsZero(b))
        {
            // the product is an exact zero: accumulator + (±0)
            return AddSigned(accumulator, productSign, mode, ref flags);
        }

        var (ma, ea) = Unpack(a);
        var (mb, eb) = Unpack(b);
        var product = ma * mb;
        var productExponent = ea + eb;
        if (IsZero(accumulator))
        {
            return RoundPack(productSign != 0, productExponent, product, mode, ref flags);
        }

        var (mc, ec) = Unpack(accumulator);
        return SumRounded(productSign != 0, product, productExponent, (accumulator & SignBit) != 0, mc, ec, mode, ref flags);
    }

    /// <summary>a / b (MKDADJ.S's model, RECIP0.S).</summary>
    public static uint Divide(uint a, uint b, int mode, ref int flags)
    {
        if (IsNaN(a) || IsNaN(b))
        {
            return PickNaN(a, b, ref flags);
        }

        var sign = (a ^ b) & SignBit;
        if (IsInfinity(a))
        {
            if (IsInfinity(b))
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            return sign | Infinity;
        }

        if (IsInfinity(b))
        {
            return sign;
        }

        if (IsZero(b))
        {
            if (IsZero(a))
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            flags |= DivideByZero;
            return sign | Infinity;
        }

        if (IsZero(a))
        {
            return sign;
        }

        var (ma, ea) = Unpack(a);
        var (mb, eb) = Unpack(b);
        var dividend = ma << 39;
        var quotient = dividend / mb;
        var jam = dividend % mb != 0 ? 1UL : 0;
        return RoundPack(sign != 0, ea - 39 - eb, quotient | jam, mode, ref flags);
    }

    /// <summary>√a (MKSADJ.S's model).</summary>
    public static uint SquareRoot(uint a, int mode, ref int flags)
    {
        if (IsNaN(a))
        {
            if (IsSignalingNaN(a))
            {
                flags |= Invalid;
            }

            return a | QuietBit;
        }

        if (IsZero(a))
        {
            return a;
        }

        if ((a & SignBit) != 0)
        {
            flags |= Invalid;
            return DefaultNaN;
        }

        if (IsInfinity(a))
        {
            return a;
        }

        var (m, e) = Unpack(a);

        // the significand (a subnormal's too) up to bit 60 or 61, the exponent left even: a root of 31 bits
        var shift = 61 - Bits(m);
        if (((e - shift) & 1) != 0)
        {
            shift++;
        }

        var scaled = m << shift;
        e -= shift;
        var root = (ulong)Math.Sqrt(scaled);
        while (root * root > scaled)
        {
            root--;
        }

        while ((root + 1) * (root + 1) <= scaled)
        {
            root++;
        }

        var jam = root * root != scaled ? 1UL : 0;
        return RoundPack(false, e / 2, root | jam, mode, ref flags);
    }

    /// <summary>A 32-bit integer (signed, or not) over 2^<paramref name="scale"/>: FLOAT.S, UFLOAT.S.</summary>
    public static uint FromInteger(uint value, bool signed, int scale, int mode, ref int flags)
    {
        var negative = signed && (int)value < 0;
        ulong magnitude = negative ? (ulong)(-(long)(int)value) : value;
        return magnitude == 0 ? 0 : RoundPack(negative, -scale, magnitude, mode, ref flags);
    }

    /// <summary>
    /// <paramref name="a"/> × 2^<paramref name="scale"/> as a signed 32-bit integer, rounded by <paramref name="mode"/>:
    /// ROUND.S, TRUNC.S, FLOOR.S, CEIL.S. Out of range (or infinite) it saturates, a NaN gives 0x7FFF_FFFF; both raise
    /// Invalid.
    /// </summary>
    public static uint ToInteger(uint a, int scale, int mode, ref int flags)
    {
        if (IsNaN(a))
        {
            flags |= Invalid;
            return int.MaxValue;
        }

        var negative = (a & SignBit) != 0;
        ScaleFlags(a, scale, ref flags);
        if (!ToMagnitude(a, scale, mode, ref flags, out var magnitude, out var exact))
        {
            flags |= Invalid;
            return negative ? 0x8000_0000 : int.MaxValue;
        }

        if (negative ? magnitude > 0x8000_0000UL : magnitude > int.MaxValue)
        {
            flags |= Invalid;
            return negative ? 0x8000_0000 : int.MaxValue;
        }

        flags |= exact ? 0 : Inexact;
        return negative ? (uint)-(long)magnitude : (uint)magnitude;
    }

    /// <summary>
    /// <paramref name="a"/> × 2^<paramref name="scale"/> as an unsigned 32-bit integer, toward zero: UTRUNC.S. Above
    /// 0xFFFF_FFFF it saturates, a NaN gives 0xFFFF_FFFF (Invalid); a negative value converts as TRUNC.S does, and
    /// raises Invalid unless it truncates to 0.
    /// </summary>
    public static uint ToUnsigned(uint a, int scale, int mode, ref int flags)
    {
        if (IsNaN(a))
        {
            flags |= Invalid;
            return uint.MaxValue;
        }

        if ((a & SignBit) != 0)
        {
            var local = flags;
            var result = ToInteger(a, scale, mode, ref local);
            flags = result != 0 ? Invalid : local;
            return result;
        }

        ScaleFlags(a, scale, ref flags);
        if (!ToMagnitude(a, scale, mode, ref flags, out var magnitude, out var exact) || magnitude > uint.MaxValue)
        {
            flags |= Invalid;
            return uint.MaxValue;
        }

        flags |= exact ? 0 : Inexact;
        return (uint)magnitude;
    }

    /// <summary>The result of a comparison (OEQ.S, OLT.S, ...): <paramref name="signaling"/> raises Invalid for a quiet NaN too.</summary>
    public static int Compare(uint a, uint b, bool signaling, ref int flags)
    {
        if (IsNaN(a) || IsNaN(b))
        {
            if (signaling || IsSignalingNaN(a) || IsSignalingNaN(b))
            {
                flags |= Invalid;
            }

            return 2; // unordered
        }

        if (IsZero(a) && IsZero(b))
        {
            return 0;
        }

        var ka = Key(a);
        var kb = Key(b);
        return ka < kb ? -1 : ka > kb ? 1 : 0;

        static long Key(uint v) => (v & SignBit) != 0 ? -(long)(v & 0x7FFF_FFFF) : v;
    }

    /// <summary>
    /// The flags of scaling a finite <paramref name="a"/> by 2^<paramref name="scale"/> before the conversion, as the FPU
    /// (and QEMU's scalbn) does: past the largest float it overflows (Overflow, Inexact), and converts as infinity then.
    /// </summary>
    private static void ScaleFlags(uint a, int scale, ref int flags)
    {
        if (!IsInfinity(a) && !IsZero(a) && !IsNaN(a))
        {
            var (m, e) = Unpack(a);
            if (e + Bits(m) - 1 + scale > 127)
            {
                flags |= Overflow | Inexact;
            }
        }
    }

    /// <summary>The magnitude of a × 2^scale rounded to an integer; false when it is infinite or too big to count.</summary>
    private static bool ToMagnitude(uint a, int scale, int mode, ref int flags, out ulong magnitude, out bool exact)
    {
        exact = true;
        magnitude = 0;
        if (IsInfinity(a))
        {
            return false;
        }

        if (IsZero(a))
        {
            return true;
        }

        var negative = (a & SignBit) != 0;
        var (m, e) = Unpack(a);
        e += scale;
        if (e >= 0)
        {
            if (e > 40)
            {
                return false;
            }

            magnitude = m << e;
            return true;
        }

        var (kept, rest, half) = Split(m, -e);
        exact = rest == 0;
        magnitude = kept + (Increment(kept, rest, half, negative, mode) ? 1UL : 0);
        return true;
    }

    /// <summary>
    /// <paramref name="m"/> without its low <paramref name="drop"/> bits (at least 1): what is kept, what is dropped, and
    /// half of the lowest kept bit (above anything dropped when that is below bit 63).
    /// </summary>
    private static (ulong Kept, ulong Dropped, ulong Half) Split(ulong m, int drop) => drop >= 64
        ? (0, m, drop == 64 ? 1UL << 63 : ulong.MaxValue)
        : (m >> drop, m & ((1UL << drop) - 1), 1UL << (drop - 1));

    /// <summary>Whether rounding <paramref name="kept"/> (the dropped bits <paramref name="rest"/>, half being <paramref name="half"/>) goes up.</summary>
    private static bool Increment(ulong kept, ulong rest, ulong half, bool negative, int mode) => rest != 0 && mode switch
    {
        ToNearest => rest > half || (rest == half && (kept & 1) != 0),
        Upward => !negative,
        Downward => negative,
        _ => false,
    };

    /// <summary>The significand (with its hidden bit) and the exponent of its lowest bit, of a finite non-zero value.</summary>
    private static (ulong Significand, int Exponent) Unpack(uint a)
    {
        var exponent = (int)((a >> 23) & 0xFF);
        var fraction = a & 0x7F_FFFF;
        return exponent == 0 ? (fraction, -149) : (fraction | 0x80_0000, exponent - 150);
    }

    private static uint PickNaN(uint a, uint b, ref int flags)
    {
        if (IsSignalingNaN(a) || IsSignalingNaN(b))
        {
            flags |= Invalid;
        }

        return (IsNaN(b) ? b : a) | QuietBit;
    }

    private static uint AddSigned(uint a, uint b, int mode, ref int flags)
    {
        if (IsNaN(a) || IsNaN(b))
        {
            return PickNaN(a, b, ref flags);
        }

        if (IsInfinity(a) || IsInfinity(b))
        {
            if (IsInfinity(a) && IsInfinity(b) && ((a ^ b) & SignBit) != 0)
            {
                flags |= Invalid;
                return DefaultNaN;
            }

            return IsInfinity(a) ? a : b;
        }

        if (IsZero(a) && IsZero(b))
        {
            return ((a & b) & SignBit) != 0 || (((a ^ b) & SignBit) != 0 && mode == Downward) ? SignBit : 0;
        }

        if (IsZero(a))
        {
            return b;
        }

        if (IsZero(b))
        {
            return a;
        }

        var (ma, ea) = Unpack(a);
        var (mb, eb) = Unpack(b);
        return SumRounded((a & SignBit) != 0, ma, ea, (b & SignBit) != 0, mb, eb, mode, ref flags);
    }

    /// <summary>(±ma × 2^ea) + (±mb × 2^eb), both non-zero, rounded once.</summary>
    private static uint SumRounded(bool signA, ulong ma, int ea, bool signB, ulong mb, int eb, int mode, ref int flags)
    {
        // the bigger one (by its top bit) at bit 61, the other aligned to it, the bits shifted out jammed into bit 0
        var topA = ea + Bits(ma);
        var topB = eb + Bits(mb);
        if (topA < topB)
        {
            (signA, ma, ea, signB, mb, eb) = (signB, mb, eb, signA, ma, ea);
        }

        var up = 62 - Bits(ma);
        ma <<= up;
        ea -= up;
        var shift = ea - eb; // how far mb must go right to share ea (may be negative: left)
        if (shift <= 0)
        {
            mb <<= -shift;
        }
        else if (shift >= 63)
        {
            mb = 1; // nothing of it but its sign's effect on rounding
        }
        else
        {
            var lost = (mb & ((1UL << shift) - 1)) != 0;
            mb = (mb >> shift) | (lost ? 1UL : 0);
        }

        if (signA == signB)
        {
            return RoundPack(signA, ea, ma + mb, mode, ref flags, carry: true);
        }

        if (ma == mb)
        {
            return mode == Downward ? SignBit : 0;
        }

        return ma > mb
            ? RoundPack(signA, ea, ma - mb, mode, ref flags)
            : RoundPack(signB, ea, mb - ma, mode, ref flags);
    }

    private static int Bits(ulong value) => 64 - System.Numerics.BitOperations.LeadingZeroCount(value);

    /// <summary>
    /// ±<paramref name="m"/> × 2^<paramref name="e"/> (m non-zero, below 2^63; its bit 0 may hold jammed bits) rounded to
    /// binary32 by <paramref name="mode"/>, with its flags. <paramref name="carry"/>: m may have its bit 63 set.
    /// </summary>
    private static uint RoundPack(bool negative, int e, ulong m, int mode, ref int flags, bool carry = false)
    {
        if (carry && (m >> 63) != 0)
        {
            m = (m >> 1) | (m & 1);
            e++;
        }

        var bits = Bits(m);
        // the exponent of the lowest kept bit: 24 bits of significand, or the subnormals' 2^-149
        var lowest = Math.Max(e + bits - 24, -149);
        var drop = lowest - e;
        ulong kept;
        var inexact = false;
        if (drop > 0)
        {
            (kept, var rest, var half) = Split(m, drop);
            inexact = rest != 0;
            if (Increment(kept, rest, half, negative, mode))
            {
                kept++;
            }

            if (kept >> 24 != 0)
            {
                kept >>= 1;
                lowest++;
            }
        }
        else
        {
            kept = m << -drop;
        }

        if (inexact)
        {
            flags |= Inexact;
            if (Tiny(negative, e, m, mode))
            {
                flags |= Underflow;
            }
        }

        var sign = negative ? SignBit : 0;
        if (kept == 0)
        {
            return sign;
        }

        if (kept < 0x80_0000)
        {
            return sign | (uint)kept; // a subnormal (lowest is -149)
        }

        var exponent = lowest + 150;
        if (exponent >= 255)
        {
            flags |= Overflow | Inexact;
            var toInfinity = mode == ToNearest || (mode == Upward && !negative) || (mode == Downward && negative);
            return sign | (toInfinity ? Infinity : 0x7F7F_FFFF);
        }

        return sign | ((uint)exponent << 23) | (uint)(kept & 0x7F_FFFF);
    }

    /// <summary>Whether the value, rounded to 24 bits as if the exponent had no bound, is below 2^-126 (tininess after rounding).</summary>
    private static bool Tiny(bool negative, int e, ulong m, int mode)
    {
        var bits = Bits(m);
        if (e + bits - 1 >= -126)
        {
            return false;
        }

        var drop = bits - 24;
        if (drop <= 0)
        {
            return true;
        }

        var kept = m >> drop;
        var rest = m & ((1UL << drop) - 1);
        if (Increment(kept, rest, 1UL << (drop - 1), negative, mode))
        {
            kept++;
        }

        // rounding carried it to 2^24 × 2^(e + drop): 2^-126 when the top bit was at -127
        return !(kept >> 24 != 0 && e + bits - 1 == -127);
    }
}
