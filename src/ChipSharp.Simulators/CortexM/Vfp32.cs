// ChipSharp's own (not a port): single-precision floating point as the ARMv7-M Architecture Reference Manual (Arm DDI
// 0403E) defines it for FPv4-SP (A2.5): operands and results as their 32 bits, each operation computed exactly in
// integers and rounded once (FPRound, A2.5.3) in the FPSCR's rounding mode, with flush-to-zero (FZ, inputs and results),
// default NaN (DN), NaN propagation (FPProcessNaNs) and the cumulative exception flags. Where Renode 1.17.1's CPU gives
// otherwise, its result is kept and marked "Kept from Renode" (tools/chipsim-diff/armv7m-core/README.md lists them).
using System.Numerics;

namespace ChipSharp.Simulators.CortexM;

/// <summary>FPv4-SP's arithmetic on raw single-precision bits, its FPSCR passed in and its flags added to it.</summary>
internal static class Vfp32
{
    public const uint Ioc = 1u << 0; // invalid operation
    public const uint Dzc = 1u << 1; // division by zero
    public const uint Ofc = 1u << 2; // overflow
    public const uint Ufc = 1u << 3; // underflow
    public const uint Ixc = 1u << 4; // inexact
    public const uint Idc = 1u << 7; // input denormal
    public const uint DefaultNaN = 0x7fc00000;

    private const uint FpscrFz = 1u << 24;
    private const uint FpscrDn = 1u << 25;

    private enum Kind
    {
        Zero,
        Normal, // a normal or (with FZ off) a denormal number
        Infinity,
        QuietNaN,
        SignallingNaN,
    }

    private static bool Fz(uint fpscr) => (fpscr & FpscrFz) != 0;

    private static bool Dn(uint fpscr) => (fpscr & FpscrDn) != 0;

    private static int RoundingMode(uint fpscr) => (int)((fpscr >> 22) & 3);

    // FPUnpack (A2.5.3): the kind; a denormal is a zero with FZ set (IDC)
    private static Kind Unpack(uint bits, ref uint fpscr)
    {
        var exponent = (bits >> 23) & 0xff;
        var fraction = bits & 0x7fffff;
        if (exponent == 0)
        {
            if (fraction == 0)
            {
                return Kind.Zero;
            }

            if (Fz(fpscr))
            {
                fpscr |= Idc;
                return Kind.Zero;
            }

            return Kind.Normal;
        }

        if (exponent == 0xff)
        {
            return fraction == 0 ? Kind.Infinity : (fraction & 0x400000) != 0 ? Kind.QuietNaN : Kind.SignallingNaN;
        }

        return Kind.Normal;
    }

    private static bool IsNaN(Kind kind) => kind is Kind.QuietNaN or Kind.SignallingNaN;

    // the significand (the hidden bit set for a normal number) and the exponent of its least significant bit
    private static (ulong Significand, int Exponent) Decompose(uint bits)
    {
        var exponent = (int)((bits >> 23) & 0xff);
        var fraction = bits & 0x7fffff;
        return exponent == 0 ? (fraction, -149) : (fraction | 0x800000, exponent - 150);
    }

    private static uint Sign(uint bits) => bits & 0x80000000;

    private static uint Zero(uint sign) => sign;

    private static uint Infinity(uint sign) => sign | 0x7f800000;

    // FPProcessNaN (A2.5.3): the NaN quietened (IOC for a signalling one), or the default NaN with DN
    private static uint ProcessNaN(uint bits, Kind kind, ref uint fpscr)
    {
        if (kind == Kind.SignallingNaN)
        {
            fpscr |= Ioc;
        }

        return Dn(fpscr) ? DefaultNaN : bits | 0x400000;
    }

    // FPProcessNaNs: the first signalling NaN, else the first quiet NaN; null when neither operand is a NaN
    private static uint? ProcessNaNs(uint a, Kind ka, uint b, Kind kb, ref uint fpscr)
    {
        if (ka == Kind.SignallingNaN)
        {
            return ProcessNaN(a, ka, ref fpscr);
        }

        if (kb == Kind.SignallingNaN)
        {
            return ProcessNaN(b, kb, ref fpscr);
        }

        if (ka == Kind.QuietNaN)
        {
            return ProcessNaN(a, ka, ref fpscr);
        }

        if (kb == Kind.QuietNaN)
        {
            return ProcessNaN(b, kb, ref fpscr);
        }

        return null;
    }

    private static uint InvalidNaN(ref uint fpscr)
    {
        fpscr |= Ioc;
        return DefaultNaN;
    }

    /// <summary>
    /// FPRound (A2.5.3): sign × significand × 2^exponent, exact (a nonzero <paramref name="sticky"/> stands for bits
    /// below the significand's lowest), rounded to single precision in the FPSCR's mode; overflow, underflow (tiny before
    /// rounding, and inexact) and inexact flags, and flush to zero.
    /// </summary>
    private static uint Round(uint sign, UInt128 significand, int exponent, bool sticky, ref uint fpscr) =>
        Round(sign, significand, exponent, sticky, RoundingMode(fpscr), Fz(fpscr), ref fpscr);

    private static uint Round(uint sign, UInt128 significand, int exponent, bool sticky, int mode, bool flushToZero,
        ref uint fpscr)
    {
        if (significand == 0)
        {
            // an exact zero (a sticky bit alone cannot come without a significand)
            return Zero(sign);
        }

        var top = 127 - (int)UInt128.LeadingZeroCount(significand); // the position of the highest set bit
        var unbiased = top + exponent; // the value is in [2^unbiased, 2^(unbiased+1))
        if (unbiased < -126 && flushToZero)
        {
            fpscr |= Ufc;
            return Zero(sign);
        }

        // the weight of the result's lowest bit: 24 bits for a normal number, 2^-149 for a denormal one
        var lowest = Math.Max(unbiased - 23, -149);
        var drop = lowest - exponent;
        UInt128 kept;
        bool roundBit, rest;
        if (drop > 0)
        {
            kept = drop >= 128 ? 0 : significand >> drop;
            roundBit = drop <= 128 && ((significand >> (drop - 1)) & 1) != 0;
            var below = drop - 1 >= 128 ? significand : significand & ((UInt128.One << (drop - 1)) - 1);
            rest = below != 0 || sticky;
        }
        else
        {
            kept = significand << -drop;
            roundBit = false;
            rest = sticky;
        }

        var inexact = roundBit || rest;
        var up = mode switch
        {
            0 => roundBit && (rest || (kept & 1) != 0),
            1 => inexact && sign == 0,
            2 => inexact && sign != 0,
            _ => false,
        };
        if (up)
        {
            kept++;
        }

        if (unbiased < -126 && inexact)
        {
            fpscr |= Ufc;
        }

        // kept now holds the significand at the weight 2^lowest: a carry out of 24 bits moves the exponent up
        if (kept >> 24 != 0)
        {
            kept >>= 1;
            lowest++;
        }

        uint biased;
        if (kept < 0x800000)
        {
            biased = 0; // a denormal number (or a zero, from a value that rounded down)
        }
        else
        {
            biased = (uint)(lowest + 150);
        }

        if (biased >= 0xff)
        {
            fpscr |= Ofc | Ixc;
            var toInfinity = mode == 0 || (mode == 1 && sign == 0) || (mode == 2 && sign != 0);
            return toInfinity ? Infinity(sign) : sign | 0x7f7fffff;
        }

        if (inexact)
        {
            fpscr |= Ixc;
        }

        return sign | biased << 23 | ((uint)kept & 0x7fffff);
    }

    // ---- the operations (A2.5.3: FPAdd, FPSub, FPMul, FPDiv, FPSqrt, FPMulAdd) ----

    public static uint Add(uint a, uint b, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        var kb = Unpack(b, ref fpscr);
        if (ProcessNaNs(a, ka, b, kb, ref fpscr) is uint nan)
        {
            return nan;
        }

        if (ka == Kind.Infinity && kb == Kind.Infinity)
        {
            return Sign(a) == Sign(b) ? a : InvalidNaN(ref fpscr);
        }

        if (ka == Kind.Infinity)
        {
            return Infinity(Sign(a));
        }

        if (kb == Kind.Infinity)
        {
            return Infinity(Sign(b));
        }

        if (ka == Kind.Zero && kb == Kind.Zero)
        {
            // +0 + -0 is +0, but -0 in round toward minus infinity
            return Sign(a) == Sign(b) ? Sign(a) : RoundingMode(fpscr) == 2 ? 0x80000000u : 0u;
        }

        if (ka == Kind.Zero)
        {
            return Round(Sign(b), Decompose(b).Significand, Decompose(b).Exponent, false, ref fpscr);
        }

        if (kb == Kind.Zero)
        {
            return Round(Sign(a), Decompose(a).Significand, Decompose(a).Exponent, false, ref fpscr);
        }

        return AddExact(Sign(a), Decompose(a), Sign(b), Decompose(b), 0, ref fpscr);
    }

    // FPSub: FPAdd with the second operand negated, but a NaN propagated with its own sign
    public static uint Sub(uint a, uint b, ref uint fpscr)
    {
        var probe = fpscr;
        if (IsNaN(Unpack(a, ref probe)) || IsNaN(Unpack(b, ref probe)))
        {
            var ka = Unpack(a, ref fpscr);
            var kb = Unpack(b, ref fpscr);
            return ProcessNaNs(a, ka, b, kb, ref fpscr)!.Value;
        }

        return Add(a, b ^ 0x80000000, ref fpscr);
    }

    // the exact sum of two nonzero finite numbers, rounded once (an exact zero sum is +0, or -0 rounding to minus)
    private static uint AddExact(uint sa, (ulong S, int E) a, uint sb, (ulong S, int E) b, int extraExponent,
        ref uint fpscr)
    {
        var exponent = Math.Min(a.E, b.E);
        // both significands (48 bits at most, a product's) at the lower exponent: a difference above 64 leaves the
        // smaller one a sticky bit
        UInt128 ma, mb;
        var sticky = false;
        if (a.E - exponent > 64)
        {
            exponent = a.E - 64;
            ma = (UInt128)a.S << 64;
            mb = 0;
            sticky = true;
        }
        else if (b.E - exponent > 64)
        {
            exponent = b.E - 64;
            mb = (UInt128)b.S << 64;
            ma = 0;
            sticky = true;
        }
        else
        {
            ma = (UInt128)a.S << (a.E - exponent);
            mb = (UInt128)b.S << (b.E - exponent);
        }

        if (sticky)
        {
            // the tiny operand only nudges the result: work one bit lower so that the nudge can be told from a tie
            var big = ma != 0 ? ma : mb;
            var bigSign = ma != 0 ? sa : sb;
            var smallSign = ma != 0 ? sb : sa;
            big <<= 2;
            exponent -= 2;
            if (bigSign == smallSign)
            {
                return Round(bigSign, big, exponent + extraExponent, true, ref fpscr);
            }

            return Round(bigSign, big - 1, exponent + extraExponent, true, ref fpscr);
        }

        if (sa == sb)
        {
            return Round(sa, ma + mb, exponent + extraExponent, false, ref fpscr);
        }

        if (ma == mb)
        {
            return RoundingMode(fpscr) == 2 ? 0x80000000u : 0u;
        }

        return ma > mb
            ? Round(sa, ma - mb, exponent + extraExponent, false, ref fpscr)
            : Round(sb, mb - ma, exponent + extraExponent, false, ref fpscr);
    }

    public static uint Mul(uint a, uint b, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        var kb = Unpack(b, ref fpscr);
        if (ProcessNaNs(a, ka, b, kb, ref fpscr) is uint nan)
        {
            return nan;
        }

        var sign = Sign(a) ^ Sign(b);
        if ((ka == Kind.Infinity && kb == Kind.Zero) || (ka == Kind.Zero && kb == Kind.Infinity))
        {
            return InvalidNaN(ref fpscr);
        }

        if (ka == Kind.Infinity || kb == Kind.Infinity)
        {
            return Infinity(sign);
        }

        if (ka == Kind.Zero || kb == Kind.Zero)
        {
            return Zero(sign);
        }

        var (sa, ea) = Decompose(a);
        var (sb, eb) = Decompose(b);
        return Round(sign, (UInt128)sa * sb, ea + eb, false, ref fpscr);
    }

    public static uint Div(uint a, uint b, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        var kb = Unpack(b, ref fpscr);
        if (ProcessNaNs(a, ka, b, kb, ref fpscr) is uint nan)
        {
            return nan;
        }

        var sign = Sign(a) ^ Sign(b);
        if ((ka == Kind.Infinity && kb == Kind.Infinity) || (ka == Kind.Zero && kb == Kind.Zero))
        {
            return InvalidNaN(ref fpscr);
        }

        if (ka == Kind.Infinity || kb == Kind.Zero)
        {
            if (kb == Kind.Zero && ka != Kind.Infinity)
            {
                fpscr |= Dzc;
            }

            return Infinity(sign);
        }

        if (ka == Kind.Zero || kb == Kind.Infinity)
        {
            return Zero(sign);
        }

        var (sa, ea) = Decompose(a);
        var (sb, eb) = Decompose(b);
        // 60 more bits of quotient than any rounding needs, the remainder a sticky bit
        var dividend = (UInt128)sa << 60;
        var quotient = dividend / sb;
        var remainder = dividend % sb;
        return Round(sign, quotient, ea - eb - 60, remainder != 0, ref fpscr);
    }

    public static uint Sqrt(uint a, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        if (IsNaN(ka))
        {
            return ProcessNaN(a, ka, ref fpscr);
        }

        if (ka == Kind.Zero)
        {
            return Zero(Sign(a));
        }

        if (Sign(a) != 0)
        {
            return InvalidNaN(ref fpscr);
        }

        if (ka == Kind.Infinity)
        {
            return a;
        }

        var (s, e) = Decompose(a);
        // an even exponent, then 30 more bits of root than needed, the remainder a sticky bit
        if ((e & 1) != 0)
        {
            s <<= 1;
            e--;
        }

        var radicand = (UInt128)s << 60;
        var root = IntegerSqrt(radicand);
        return Round(0, root, (e - 60) / 2, root * root != radicand, ref fpscr);
    }

    private static UInt128 IntegerSqrt(UInt128 value)
    {
        // Newton's method from above, in integers: the floor of the square root
        if (value == 0)
        {
            return 0;
        }

        var bits = 128 - (int)UInt128.LeadingZeroCount(value);
        var x = UInt128.One << ((bits + 1) / 2);
        while (true)
        {
            var y = (x + value / x) >> 1;
            if (y >= x)
            {
                return x;
            }

            x = y;
        }
    }

    /// <summary>
    /// FPMulAdd (A2.5.3): addend + op1 × op2, rounded once; the NaN order addend, op1, op2, and the default NaN (IOC) for
    /// infinity times zero with a quiet NaN addend.
    /// </summary>
    public static uint MulAdd(uint addend, uint op1, uint op2, ref uint fpscr)
    {
        var ka = Unpack(addend, ref fpscr);
        var k1 = Unpack(op1, ref fpscr);
        var k2 = Unpack(op2, ref fpscr);
        var infTimesZero = (k1 == Kind.Infinity && k2 == Kind.Zero) || (k1 == Kind.Zero && k2 == Kind.Infinity);
        if (ka == Kind.SignallingNaN || k1 == Kind.SignallingNaN || k2 == Kind.SignallingNaN
            || ka == Kind.QuietNaN || k1 == Kind.QuietNaN || k2 == Kind.QuietNaN)
        {
            uint nan;
            if (ka == Kind.SignallingNaN)
            {
                nan = ProcessNaN(addend, ka, ref fpscr);
            }
            else if (k1 == Kind.SignallingNaN)
            {
                nan = ProcessNaN(op1, k1, ref fpscr);
            }
            else if (k2 == Kind.SignallingNaN)
            {
                nan = ProcessNaN(op2, k2, ref fpscr);
            }
            else if (ka == Kind.QuietNaN)
            {
                nan = ProcessNaN(addend, ka, ref fpscr);
            }
            else if (k1 == Kind.QuietNaN)
            {
                nan = ProcessNaN(op1, k1, ref fpscr);
            }
            else
            {
                nan = ProcessNaN(op2, k2, ref fpscr);
            }

            if (ka == Kind.QuietNaN && infTimesZero)
            {
                return InvalidNaN(ref fpscr);
            }

            return nan;
        }

        var productSign = Sign(op1) ^ Sign(op2);
        if (infTimesZero)
        {
            return InvalidNaN(ref fpscr);
        }

        var productInfinite = k1 == Kind.Infinity || k2 == Kind.Infinity;
        if (ka == Kind.Infinity && productInfinite && Sign(addend) != productSign)
        {
            return InvalidNaN(ref fpscr);
        }

        if (ka == Kind.Infinity)
        {
            return Infinity(Sign(addend));
        }

        if (productInfinite)
        {
            return Infinity(productSign);
        }

        var productZero = k1 == Kind.Zero || k2 == Kind.Zero;
        if (productZero)
        {
            if (ka == Kind.Zero)
            {
                return Sign(addend) == productSign ? productSign : RoundingMode(fpscr) == 2 ? 0x80000000u : 0u;
            }

            var (s, e) = Decompose(addend);
            return Round(Sign(addend), s, e, false, ref fpscr);
        }

        var (s1, e1) = Decompose(op1);
        var (s2, e2) = Decompose(op2);
        var product = ((ulong)(s1 * s2), e1 + e2);
        if (ka == Kind.Zero)
        {
            return Round(productSign, product.Item1, product.Item2, false, ref fpscr);
        }

        return AddExact(Sign(addend), Decompose(addend), productSign, product, 0, ref fpscr);
    }

    // ---- compare, conversions ----

    /// <summary>
    /// FPCompare (A2.5.3): the NZCV flags (equal 0110, less 1000, greater 0010, unordered 0011); IOC for a signalling NaN,
    /// or any NaN when <paramref name="quietNaNExc"/> (VCMPE).
    /// </summary>
    public static uint Compare(uint a, uint b, bool quietNaNExc, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        var kb = Unpack(b, ref fpscr);
        if (IsNaN(ka) || IsNaN(kb))
        {
            if (ka == Kind.SignallingNaN || kb == Kind.SignallingNaN || quietNaNExc)
            {
                fpscr |= Ioc;
            }

            return 0x3;
        }

        var va = Value(a, ka);
        var vb = Value(b, kb);
        return va == vb ? 0x6u : va < vb ? 0x8u : 0x2u;
    }

    // a non-NaN operand as a double (exact for every single-precision value); a flushed denormal is a zero
    private static double Value(uint bits, Kind kind) => kind switch
    {
        Kind.Zero => 0.0,
        Kind.Infinity => Sign(bits) != 0 ? double.NegativeInfinity : double.PositiveInfinity,
        _ => BitConverter.UInt32BitsToSingle(bits),
    };

    /// <summary>
    /// FPToFixed (A2.5.3): the value times 2^<paramref name="fractionBits"/>, rounded (toward zero for VCVT, else the
    /// FPSCR's mode) to a signed or unsigned integer of <paramref name="width"/> bits, saturated (IOC); a NaN is 0 (IOC).
    /// </summary>
    public static uint ToFixed(uint a, int width, int fractionBits, bool unsigned, bool roundTowardZero, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        if (IsNaN(ka))
        {
            fpscr |= Ioc;
            return 0;
        }

        long min = unsigned ? 0 : -(1L << (width - 1));
        long max = unsigned ? (1L << width) - 1 : (1L << (width - 1)) - 1;
        if (ka == Kind.Infinity)
        {
            fpscr |= Ioc;
            return (uint)(Sign(a) != 0 ? min : max);
        }

        if (ka == Kind.Zero)
        {
            return 0;
        }

        var (s, e) = Decompose(a);
        e += fractionBits;
        // the integer part and the rest, at most 2^(24+...) small enough for a long when the exponent is not too big
        BigInteger integer;
        bool roundBit, rest;
        if (e >= 0)
        {
            integer = (BigInteger)s << e;
            roundBit = false;
            rest = false;
        }
        else if (-e > 40)
        {
            integer = 0;
            roundBit = false;
            rest = true;
        }
        else
        {
            integer = s >> -e;
            roundBit = ((s >> (-e - 1)) & 1) != 0;
            rest = (s & ((1UL << (-e - 1)) - 1)) != 0;
        }

        var negative = Sign(a) != 0;
        var mode = roundTowardZero ? 3 : RoundingMode(fpscr);
        var inexact = roundBit || rest;
        var up = mode switch
        {
            0 => roundBit && (rest || !integer.IsEven),
            1 => inexact && !negative,
            2 => inexact && negative,
            _ => false,
        };
        if (up)
        {
            integer += 1;
        }

        var value = negative ? -integer : integer;
        if (inexact)
        {
            // kept from Renode: IXC for a value with a fraction, saturated (IOC) or not; the architecture gives IOC
            // alone for a saturated one
            fpscr |= Ixc;
        }

        if (value < min || value > max)
        {
            fpscr |= Ioc;
            return (uint)(value < min ? min : max);
        }

        return (uint)(long)value;
    }

    /// <summary>FixedToFP (A2.5.3): a signed or unsigned integer over 2^<paramref name="fractionBits"/>, rounded in the FPSCR's mode.</summary>
    public static uint FromFixed(uint value, int width, int fractionBits, bool unsigned, ref uint fpscr)
    {
        long integer = width == 16
            ? unsigned ? value & 0xffff : (short)value
            : unsigned ? value : (int)value;
        var sign = integer < 0 ? 0x80000000u : 0;
        var magnitude = (ulong)Math.Abs(integer);
        return Round(sign, magnitude, -fractionBits, false, ref fpscr);
    }

    /// <summary>
    /// FPHalfToSingle (A2.7): a half-precision value (IEEE, or AHP's alternative format: no infinities or NaNs) as a
    /// single, exact; a signalling NaN quietened (IOC), the default NaN with DN.
    /// </summary>
    public static uint HalfToSingle(uint half, bool alternative, ref uint fpscr)
    {
        var sign = (half & 0x8000) << 16;
        var exponent = (int)((half >> 10) & 0x1f);
        var fraction = half & 0x3ff;
        if (exponent == 0x1f && !alternative)
        {
            if (fraction == 0)
            {
                return Infinity(sign);
            }

            if ((fraction & 0x200) == 0)
            {
                fpscr |= Ioc;
            }

            return Dn(fpscr) ? DefaultNaN : sign | 0x7fc00000 | fraction << 13;
        }

        if (exponent == 0 && fraction == 0)
        {
            return Zero(sign);
        }

        var significand = exponent == 0 ? fraction : fraction | 0x400;
        var e = exponent == 0 ? -24 : exponent - 25;
        return Round(sign, significand, e, false, 0, false, ref fpscr);
    }

    /// <summary>
    /// FPSingleToHalf (A2.7): rounded in the FPSCR's mode to half precision (IEEE: overflow to infinity; AHP: a NaN or
    /// infinity is IOC and 0 or the largest value, overflow saturates with IOC); flush to zero for single inputs.
    /// </summary>
    public static uint SingleToHalf(uint a, bool alternative, ref uint fpscr)
    {
        var ka = Unpack(a, ref fpscr);
        var sign = (a >> 16) & 0x8000;
        if (IsNaN(ka))
        {
            if (alternative)
            {
                // AHP has no NaN: 0 (kept from Renode: IOC for a signalling NaN only)
                if (ka == Kind.SignallingNaN)
                {
                    fpscr |= Ioc;
                }

                return sign;
            }

            if (ka == Kind.SignallingNaN)
            {
                fpscr |= Ioc;
            }

            // kept from Renode: a signalling NaN is quietened without its sign
            if (Dn(fpscr))
            {
                return 0x7e00;
            }

            return (ka == Kind.SignallingNaN ? 0 : sign) | 0x7e00 | ((a >> 13) & 0x3ff);
        }

        if (ka == Kind.Infinity)
        {
            if (alternative)
            {
                fpscr |= Ioc;
                return sign | 0x7fff;
            }

            return sign | 0x7c00;
        }

        if (ka == Kind.Zero)
        {
            return sign;
        }

        if ((a & 0x7f800000) == 0)
        {
            // kept from Renode: a single-precision denormal becomes a zero, raising UFC, whatever the rounding mode
            fpscr |= Ufc;
            return sign;
        }

        var (s, e) = Decompose(a);
        return RoundHalf(a, sign, s, e, alternative, ref fpscr);
    }

    // FPRound to half precision (A2.7) as Renode's CPU does it (kept from Renode, measured value by value: the README).
    // The value is rounded in the FPSCR's mode to the alternative format's range (AHP: exponents up to 31, no
    // infinity), IEEE half precision then reading an exponent of 31 as an infinity; a value below 2^-25 is a zero in
    // every mode. An inexact result raises UFC alone (whatever its size), an IEEE infinity from a finite value OFC and
    // IXC too, an overflow of the alternative format IOC and IXC (AHP, the largest value) or OFC and IXC (IEEE). The
    // architecture raises IXC for an inexact result, UFC with it for a tiny one, OFC and IXC for an overflow.
    private static uint RoundHalf(uint bits, uint sign, ulong significand, int exponent, bool alternative, ref uint fpscr)
    {
        if (((bits >> 23) & 0xff) < 102)
        {
            fpscr |= Ufc;
            return sign;
        }

        var top = 63 - BitOperations.LeadingZeroCount(significand);
        var unbiased = top + exponent;
        var lowest = Math.Max(unbiased - 10, -24);
        var drop = lowest - exponent;
        ulong kept;
        bool roundBit, rest;
        if (drop > 0)
        {
            kept = drop >= 64 ? 0 : significand >> drop;
            roundBit = drop <= 64 && ((significand >> (drop - 1)) & 1) != 0;
            rest = drop - 1 >= 64 ? significand != 0 : (significand & ((1UL << (drop - 1)) - 1)) != 0;
        }
        else
        {
            kept = significand << -drop;
            roundBit = false;
            rest = false;
        }

        var inexact = roundBit || rest;
        if (inexact)
        {
            fpscr |= Ufc;
        }

        var up = RoundingMode(fpscr) switch
        {
            0 => roundBit && (rest || (kept & 1) != 0),
            1 => inexact && sign == 0,
            2 => inexact && sign != 0,
            _ => false,
        };
        if (up)
        {
            kept++;
        }

        if (kept >> 11 != 0)
        {
            kept >>= 1;
            lowest++;
        }

        var biased = kept < 0x400 ? 0u : (uint)(lowest + 25);
        if (biased >= 0x20)
        {
            if (alternative)
            {
                fpscr |= Ioc | Ixc;
                return sign | 0x7fff;
            }

            fpscr |= Ofc | Ixc;
            return sign | 0x7c00;
        }

        if (biased == 0x1f && !alternative)
        {
            fpscr |= Ofc | Ixc;
            return sign | 0x7c00;
        }

        return sign | biased << 10 | ((uint)kept & 0x3ff);
    }
}
