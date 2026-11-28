// ChipSharp's float routines for SDCC: IEEE 754 single precision, bit for bit as .NET computes on a PC, in place of
// SDCC's own (lib/src/_fsadd.c and the others), which round otherwise (they drop the bits a sum shifts out, add 2 for
// a 1 shifted out of a product), flush subnormal numbers to zero and do not carry NaN and infinity through. SDCC calls
// these helpers for C's float operators (__fsadd for +, __fs2slong for a float made a long, ...); the program's library
// is searched before SDCC's, so each one here takes the place of SDCC's of the same name. The C code generator calls
// them by name, as SDCC's own simplifications of float expressions are not IEEE 754's (x * 0.0f is 0, x != x is
// false, a <= b is !(b < a)).
//
// The toolchain cuts this file into modules, one for each function (the part from a line //@module and the function's
// name, with the text before the first such line), compiles those the program refers to (and those they refer to)
// and puts them in the program's library, so a program links only the operations it uses (SdccFloat).
//
// What each gives, as SSE does on the PC (where .NET's results come from) and IEEE 754 says:
//   - rounded to nearest, ties to even, with subnormal numbers, signed zeros, infinities and NaN;
//   - a NaN operand gives itself, made quiet (the first operand's when both are NaN); an invalid operation (0 * inf,
//     inf - inf, 0 / 0, inf / inf) the PC's default NaN, 0xffc00000;
//   - a float made an integer is rounded toward zero and saturated, NaN 0, as .NET 9 and later do it on every
//     platform (C leaves the rest undefined, so SDCC's own C may count on nothing more);
//   - chipsharp_float_compare(a, b) gives one bit, which the C code generator tests for each comparison: 1 less,
//     2 equal, 4 greater, 8 unordered (a NaN). __fslt, __fseq and __fsneq are made of it.
//
// The algorithms are those of LLVM's compiler-rt (compiler-rt/lib/builtins: fp_add_impl.inc, comparesf2.c,
// fixsfsi.c, floatsisf.c and the others, Apache-2.0 WITH LLVM-exception, see THIRD-PARTY-NOTICES.txt), made for an
// 8-bit processor: integers of 32 bits at most (but in the 64-bit conversions), no multiplication or division (a
// product is shifts and adds, a quotient one bit a step), and routines the operations share: chipsharp_float_nan,
// chipsharp_float_unpack, and chipsharp_float_round, which normalizes, rounds and packs every result. A float is read
// and written as its bits (BITS), which SDCC compiles smaller than a union. Freestanding: no headers; SDCC's int has
// 16 bits, its long 32.
//
// A significand here is a whole number with three bits below the result's last: guard, round and sticky (the sticky
// bit, bit 0, is the or of every bit shifted out below it). chipsharp_float_round(sign, e, m) is the float nearest
// m * 2^(e - 153): e is the biased exponent the float has when m's top bit is bit 26.

typedef unsigned char cs_float_u8;
typedef int cs_float_int;
typedef unsigned long cs_float_u32;
typedef long cs_float_s32;
typedef unsigned long long cs_float_u64;
typedef long long cs_float_s64;

// the file counts on a long of 32 bits (SDCC's, and Windows', where the tests build it too)
typedef char cs_float_long_has_32_bits[sizeof(cs_float_u32) == 4 ? 1 : -1];

// the bits of a float variable, and the float of a variable of bits
#define BITS(f) (*(cs_float_u32 *)&(f))
#define FLOAT(u) (*(float *)&(u))

// the top byte of a float's bits: its sign, and the high bits of its exponent
#define TOP(u) ((cs_float_u8)((u) >> 24))

#define CS_FLOAT_SIGN 0x80000000ul
#define CS_FLOAT_ABS 0x7ffffffful
#define CS_FLOAT_INFINITY 0x7f800000ul
#define CS_FLOAT_QUIET 0x00400000ul
#define CS_FLOAT_HIDDEN 0x00800000ul
#define CS_FLOAT_FRACTION 0x007ffffful
#define CS_FLOAT_ONE 0x3f800000ul

// the NaN an invalid operation makes on the PC (x64's default NaN), where .NET's results come from
#define CS_FLOAT_DEFAULT_NAN 0xffc00000ul

// a significand's top bit after chipsharp_float_round normalizes it, and the bit above
#define CS_FLOAT_TOP (1ul << 26)
#define CS_FLOAT_OVER (1ul << 27)

// the order chipsharp_float_compare gives
#define CS_FLOAT_LESS 1
#define CS_FLOAT_EQUAL 2
#define CS_FLOAT_GREATER 4
#define CS_FLOAT_UNORDERED 8

cs_float_u32 chipsharp_float_nan(cs_float_u32 x, cs_float_u32 y);
cs_float_u32 chipsharp_float_unpack(cs_float_u32 magnitude, cs_float_int *exponent);
cs_float_u32 chipsharp_float_round(cs_float_u32 sign, cs_float_int exponent, cs_float_u32 significand);
cs_float_u8 chipsharp_float_compare(float a, float b);
float __fsadd(float a, float b);
signed long __fs2slong(float value);
unsigned long __fs2ulong(float value);
float __slong2fs(signed long value);
float __ulong2fs(unsigned long value);

//@module chipsharp_float_nan
// The NaN an operation of x and y gives when either is one: x made quiet when it is NaN, else y made quiet; 0 (no
// NaN) when neither is.
cs_float_u32 chipsharp_float_nan(cs_float_u32 x, cs_float_u32 y)
{
    if ((x & CS_FLOAT_ABS) > CS_FLOAT_INFINITY)
    {
        return x | CS_FLOAT_QUIET;
    }

    if ((y & CS_FLOAT_ABS) > CS_FLOAT_INFINITY)
    {
        return y | CS_FLOAT_QUIET;
    }

    return 0;
}

//@module chipsharp_float_unpack
// The significand of a finite magnitude other than 0, its leading 1 at bit 23, and its biased exponent: a subnormal
// one is shifted up to bit 23, its exponent going below 1.
cs_float_u32 chipsharp_float_unpack(cs_float_u32 magnitude, cs_float_int *exponent)
{
    cs_float_int e = (cs_float_int)(magnitude >> 23);
    cs_float_u32 significand = magnitude & CS_FLOAT_FRACTION;
    if (e == 0)
    {
        e = 1;
        while ((significand & CS_FLOAT_HIDDEN) == 0)
        {
            significand <<= 1;
            e--;
        }
    }
    else
    {
        significand |= CS_FLOAT_HIDDEN;
    }

    *exponent = e;
    return significand;
}

//@module chipsharp_float_round
// The float nearest significand * 2^(exponent - 153), with sign (0 or CS_FLOAT_SIGN): the significand (not 0) shifted
// until its top bit is bit 26 (to the right keeping the sticky bit), a result below the smallest normal number shifted
// on to the right to a subnormal one, rounded to nearest with ties to even, a result too large infinite. The rounding's
// carry goes into the exponent: the largest significand rounded up is the next power of two, or infinity.
cs_float_u32 chipsharp_float_round(cs_float_u32 sign, cs_float_int exponent, cs_float_u32 significand)
{
    while (significand >= CS_FLOAT_OVER)
    {
        significand = (significand >> 1) | (significand & 1);
        exponent++;
    }

    while (significand < CS_FLOAT_TOP)
    {
        significand <<= 1;
        exponent--;
    }

    if (exponent >= 255)
    {
        return sign | CS_FLOAT_INFINITY;
    }

    if (exponent < 1)
    {
        // a subnormal result: exponent 1, the significand 1 - exponent bits to the right; past the sticky bit, only it
        cs_float_int shift = 1 - exponent;
        if (shift > 26)
        {
            significand = 1;
        }
        else
        {
            while (shift-- > 0)
            {
                significand = (significand >> 1) | (significand & 1);
            }
        }

        exponent = 1;
    }

    // exponent - 1 and the hidden bit (bit 23 of the significand without its 3 bits) make the exponent; a subnormal
    // result has no hidden bit and exponent 0
    cs_float_u32 result = sign | (((cs_float_u32)(exponent - 1) << 23) + (significand >> 3));
    cs_float_u8 rest = (cs_float_u8)significand & 7u;
    if (rest > 4u || (rest == 4u && (result & 1u) != 0))
    {
        result++;
    }

    return result;
}

//@module __fsadd
// a + b (compiler-rt's fp_add_impl.inc): x the operand of the larger magnitude, whose sign the result has; the other's
// significand shifted to x's exponent, keeping the sticky bit, then added or subtracted.
float __fsadd(float a, float b)
{
    cs_float_u32 x = BITS(a);
    cs_float_u32 y = BITS(b);
    cs_float_u32 result = chipsharp_float_nan(x, y);
    if (result != 0)
    {
        return FLOAT(result);
    }

    cs_float_u32 ax = x & CS_FLOAT_ABS;
    cs_float_u32 ay = y & CS_FLOAT_ABS;
    if (ay > ax)
    {
        result = x;
        x = y;
        y = result;
        result = ax;
        ax = ay;
        ay = result;
    }

    result = x;
    if (ax == CS_FLOAT_INFINITY)
    {
        if (ay == CS_FLOAT_INFINITY && x != y)
        {
            result = CS_FLOAT_DEFAULT_NAN; // inf - inf
        }
    }
    else if (ay == 0)
    {
        if (ax == 0)
        {
            result &= y; // +0 + -0 is +0; x + 0 is x
        }
    }
    else
    {
        cs_float_int ex, ey;
        cs_float_u32 mx = chipsharp_float_unpack(ax, &ex) << 3;
        cs_float_u32 my = chipsharp_float_unpack(ay, &ey) << 3;
        cs_float_int shift = ex - ey;
        if (shift > 26)
        {
            my = 1; // all of it below the sticky bit
        }
        else
        {
            while (shift-- > 0)
            {
                my = (my >> 1) | (my & 1);
            }
        }

        if ((TOP(x) ^ TOP(y)) & 0x80u)
        {
            mx -= my;
        }
        else
        {
            mx += my;
        }

        // x - x is +0 when rounding to nearest
        result = mx == 0 ? 0 : chipsharp_float_round(x & CS_FLOAT_SIGN, ex, mx);
    }

    return FLOAT(result);
}

//@module __fssub
// a - b: a + (-b), but for a NaN b, which the sum gives as it is (the PC's subtraction does not change its sign)
float __fssub(float a, float b)
{
    if ((BITS(b) & CS_FLOAT_ABS) <= CS_FLOAT_INFINITY)
    {
        BITS(b) ^= CS_FLOAT_SIGN;
    }

    return __fsadd(a, b);
}

//@module __fsmul
// a * b: the product of the two 24-bit significands, made by shifts and adds, one bit of b's a step, from its lowest;
// what is shifted out to the right goes into the sticky bit.
float __fsmul(float a, float b)
{
    cs_float_u32 x = BITS(a);
    cs_float_u32 y = BITS(b);
    cs_float_u32 sign = (cs_float_u32)((TOP(x) ^ TOP(y)) & 0x80u) << 24;
    cs_float_u32 ax = x & CS_FLOAT_ABS;
    cs_float_u32 ay = y & CS_FLOAT_ABS;
    cs_float_u32 result = chipsharp_float_nan(x, y);
    if (result != 0)
    {
    }
    else if (ax == CS_FLOAT_INFINITY || ay == CS_FLOAT_INFINITY)
    {
        result = ax == 0 || ay == 0 ? CS_FLOAT_DEFAULT_NAN : sign | CS_FLOAT_INFINITY; // inf * 0 is NaN
    }
    else if (ax == 0 || ay == 0)
    {
        result = sign;
    }
    else
    {
        cs_float_int ex, ey;
        cs_float_u32 mx = chipsharp_float_unpack(ax, &ex) << 4;
        cs_float_u32 my = chipsharp_float_unpack(ay, &ey);

        // mx * my / 2^20, below 2^28: mx times 16 added for each bit of my, the sum shifted right once a bit
        result = 0;
        for (cs_float_u8 i = 0; i < 24u; i++)
        {
            if (my & 1)
            {
                result += mx;
            }

            my >>= 1;
            result = (result >> 1) | (result & 1);
        }

        result = chipsharp_float_round(sign, ex + ey - 127, result);
    }

    return FLOAT(result);
}

//@module __fsdiv
// a / b: the quotient of the significands one bit a step (restoring division), 28 bits of it, the remainder's being
// not 0 the sticky bit.
float __fsdiv(float a, float b)
{
    cs_float_u32 x = BITS(a);
    cs_float_u32 y = BITS(b);
    cs_float_u32 sign = (cs_float_u32)((TOP(x) ^ TOP(y)) & 0x80u) << 24;
    cs_float_u32 ax = x & CS_FLOAT_ABS;
    cs_float_u32 ay = y & CS_FLOAT_ABS;
    cs_float_u32 result = chipsharp_float_nan(x, y);
    if (result != 0)
    {
    }
    else if (ax == CS_FLOAT_INFINITY)
    {
        result = ay == CS_FLOAT_INFINITY ? CS_FLOAT_DEFAULT_NAN : sign | CS_FLOAT_INFINITY; // inf / inf is NaN
    }
    else if (ay == 0)
    {
        result = ax == 0 ? CS_FLOAT_DEFAULT_NAN : sign | CS_FLOAT_INFINITY; // 0 / 0 is NaN
    }
    else if (ax == 0 || ay == CS_FLOAT_INFINITY)
    {
        result = sign;
    }
    else
    {
        cs_float_int ex, ey;
        cs_float_u32 mx = chipsharp_float_unpack(ax, &ex);
        cs_float_u32 my = chipsharp_float_unpack(ay, &ey);

        // mx * 2^27 / my, from 2^26 to below 2^28; the remainder below 2 * my, under 2^25
        result = 0;
        for (cs_float_u8 i = 0; i < 28u; i++)
        {
            result <<= 1;
            if (mx >= my)
            {
                mx -= my;
                result |= 1;
            }

            mx <<= 1;
        }

        result = chipsharp_float_round(sign, ex - ey + 126, result | (mx != 0));
    }

    return FLOAT(result);
}

//@module chipsharp_float_compare
// The order of a and b (compiler-rt's comparesf2.c): unordered when either is NaN, equal for +0 and -0; else their bits
// as signed numbers are in their order, but for two negative ones, whose order is the opposite.
cs_float_u8 chipsharp_float_compare(float a, float b)
{
    cs_float_u32 x = BITS(a);
    cs_float_u32 y = BITS(b);
    if (chipsharp_float_nan(x, y) != 0)
    {
        return CS_FLOAT_UNORDERED;
    }

    if (x == y || ((x | y) & CS_FLOAT_ABS) == 0)
    {
        return CS_FLOAT_EQUAL;
    }

    if (TOP(x) & TOP(y) & 0x80u)
    {
        return x > y ? CS_FLOAT_LESS : CS_FLOAT_GREATER;
    }

    return (cs_float_s32)x < (cs_float_s32)y ? CS_FLOAT_LESS : CS_FLOAT_GREATER;
}

//@module __fslt
// a < b, false when either is NaN (SDCC writes a > b as b < a; the C code generator calls chipsharp_float_compare)
_Bool __fslt(float a, float b)
{
    return chipsharp_float_compare(a, b) == CS_FLOAT_LESS;
}

//@module __fseq
// a == b: false when either is NaN, true for +0 and -0
_Bool __fseq(float a, float b)
{
    return chipsharp_float_compare(a, b) == CS_FLOAT_EQUAL;
}

//@module __fsneq
// a != b: true when either is NaN
_Bool __fsneq(float a, float b)
{
    return chipsharp_float_compare(a, b) != CS_FLOAT_EQUAL;
}

//@module __fs2slong
// (int)value as .NET makes it (compiler-rt's fixsfsi.c, saturated): toward zero; NaN 0; -2^31 and below the
// smallest int, 2^31 and above the largest. The significand with its hidden bit at bit 31, shifted right by 158 less
// the exponent: from 1 (2^30 and above) to 31 (1 and above).
signed long __fs2slong(float value)
{
    cs_float_u32 ax = BITS(value) & CS_FLOAT_ABS;
    cs_float_s32 whole = 0; // below 1 in magnitude, or NaN
    if (ax < CS_FLOAT_ONE)
    {
    }
    else if (ax < 0x4f000000ul)
    {
        whole = (cs_float_s32)(((ax << 8) | CS_FLOAT_SIGN) >> (158 - (cs_float_int)(ax >> 23)));
        if (TOP(BITS(value)) & 0x80u)
        {
            whole = -whole;
        }
    }
    else if (ax <= CS_FLOAT_INFINITY)
    {
        whole = (TOP(BITS(value)) & 0x80u) ? (-2147483647l - 1) : 2147483647l; // 2^31 and above
    }

    return whole;
}

//@module __fs2ulong
// (uint)value as .NET makes it: toward zero; NaN and below 0 give 0, 2^32 and above the largest uint
unsigned long __fs2ulong(float value)
{
    cs_float_u32 x = BITS(value);
    if (x < CS_FLOAT_ONE)
    {
        return 0; // from +0 to below 1
    }

    if (x < 0x4f800000ul)
    {
        return ((x << 8) | CS_FLOAT_SIGN) >> (158 - (cs_float_int)(x >> 23));
    }

    return x <= CS_FLOAT_INFINITY ? 0xfffffffful : 0; // 2^32 and above; NaN, or below 0
}

//@module __fs2sint
// a float made a 16-bit int: (int)value, saturated to -32768 and 32767
signed int __fs2sint(float value)
{
    cs_float_s32 whole = __fs2slong(value);
    return whole < -32768l ? -32767 - 1 : whole > 32767l ? 32767 : (signed int)whole;
}

//@module __fs2uint
// a float made a 16-bit unsigned int: (uint)value, saturated to 65535
unsigned int __fs2uint(float value)
{
    cs_float_u32 whole = __fs2ulong(value);
    return whole > 65535ul ? 65535u : (unsigned int)whole;
}

//@module __fs2schar
// a float made a signed char: (int)value, saturated to -128 and 127
signed char __fs2schar(float value)
{
    cs_float_s32 whole = __fs2slong(value);
    return whole < -128l ? -128 : whole > 127l ? 127 : (signed char)whole;
}

//@module __fs2uchar
// a float made an unsigned char: (uint)value, saturated to 255
unsigned char __fs2uchar(float value)
{
    cs_float_u32 whole = __fs2ulong(value);
    return whole > 255ul ? 255u : (unsigned char)whole;
}

//@module __fs2slonglong
// (long)value as .NET makes it: toward zero; NaN 0; -2^63 and below the smallest long, 2^63 and above the largest
signed long long __fs2slonglong(float value)
{
    cs_float_u32 ax = BITS(value) & CS_FLOAT_ABS;
    cs_float_s64 whole = 0;
    if (ax < CS_FLOAT_ONE)
    {
    }
    else if (ax < 0x5f000000ul)
    {
        whole = (cs_float_s64)(((cs_float_u64)((ax << 8) | CS_FLOAT_SIGN) << 32) >> (190 - (cs_float_int)(ax >> 23)));
        if (TOP(BITS(value)) & 0x80u)
        {
            whole = -whole;
        }
    }
    else if (ax <= CS_FLOAT_INFINITY)
    {
        whole = (TOP(BITS(value)) & 0x80u) ? (-9223372036854775807ll - 1) : 9223372036854775807ll;
    }

    return whole;
}

//@module __fs2ulonglong
// (ulong)value as .NET makes it: toward zero; NaN and below 0 give 0, 2^64 and above the largest ulong
unsigned long long __fs2ulonglong(float value)
{
    cs_float_u32 x = BITS(value);
    if (x < CS_FLOAT_ONE)
    {
        return 0;
    }

    if (x < 0x5f800000ul)
    {
        return ((cs_float_u64)((x << 8) | CS_FLOAT_SIGN) << 32) >> (190 - (cs_float_int)(x >> 23));
    }

    return x <= CS_FLOAT_INFINITY ? 0xffffffffffffffffull : 0;
}

//@module __slong2fs
// (float)value, rounded to nearest (compiler-rt's floatsisf.c): the magnitude, with the sign
float __slong2fs(signed long value)
{
    cs_float_u32 result = 0;
    if (value < 0)
    {
        result = chipsharp_float_round(CS_FLOAT_SIGN, 153, 0ul - (cs_float_u32)value);
    }
    else if (value != 0)
    {
        result = chipsharp_float_round(0, 153, (cs_float_u32)value);
    }

    return FLOAT(result);
}

//@module __ulong2fs
// (float)value of an unsigned long, rounded to nearest
float __ulong2fs(unsigned long value)
{
    if (value != 0)
    {
        value = chipsharp_float_round(0, 153, value);
    }

    return FLOAT(value);
}

//@module __sint2fs
// (float)value of a 16-bit int: exact
float __sint2fs(signed int value)
{
    return __slong2fs(value);
}

//@module __uint2fs
// (float)value of a 16-bit unsigned int: exact
float __uint2fs(unsigned int value)
{
    return __ulong2fs(value);
}

//@module __schar2fs
// (float)value of a signed char: exact
float __schar2fs(signed char value)
{
    return __slong2fs(value);
}

//@module __uchar2fs
// (float)value of an unsigned char (and of a bool): exact
float __uchar2fs(unsigned char value)
{
    return __ulong2fs(value);
}

//@module __slonglong2fs
// (float)value of a long long, rounded to nearest: the magnitude shifted right into 32 bits keeping the sticky bit,
// then rounded as a long's
float __slonglong2fs(signed long long value)
{
    cs_float_u32 result = 0;
    if (value != 0)
    {
        cs_float_u32 sign = value < 0 ? CS_FLOAT_SIGN : 0;
        cs_float_u64 magnitude = value < 0 ? 0ull - (cs_float_u64)value : (cs_float_u64)value;
        cs_float_int exponent = 153;
        while (magnitude >> 32)
        {
            magnitude = (magnitude >> 1) | (magnitude & 1);
            exponent++;
        }

        result = chipsharp_float_round(sign, exponent, (cs_float_u32)magnitude);
    }

    return FLOAT(result);
}

//@module __ulonglong2fs
// (float)value of an unsigned long long, rounded to nearest
float __ulonglong2fs(unsigned long long value)
{
    cs_float_u32 result = 0;
    if (value != 0)
    {
        cs_float_int exponent = 153;
        while (value >> 32)
        {
            value = (value >> 1) | (value & 1);
            exponent++;
        }

        result = chipsharp_float_round(0, exponent, (cs_float_u32)value);
    }

    return FLOAT(result);
}
