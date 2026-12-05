// ChipSharp runtime for Xtensa chips without DIV32 and MUL32_HIGH (the ESP8266's LX106): what clang calls for a 32-bit
// division and a 64-bit product, which such a core has no instruction for.
//
// The LX106 has MULL (MUL32) but no QUOS, QUOU, REMS, REMU (XCHAL_HAVE_DIV32 0) and no MULUH, MULSH (XCHAL_HAVE_MUL32_HIGH
// 0): QEMU's core-lx106/core-isa.h. So for C#'s / and % on int and uint clang calls the libgcc functions __divsi3,
// __udivsi3, __modsi3 and __umodsi3, and for a long's * __muldi3 (it has no 32x32 -> 64 multiply to build one inline),
// with libgcc's meanings (gcc.gnu.org/onlinedocs/gccint/Integer-library-routines.html): the quotient rounded toward
// zero, the remainder with the dividend's sign, the product's low 64 bits. The 64-bit division (__udivdi3 and friends)
// is the RISC-V runtime's riscv32_helpers.c, portable C whose 32-bit divisions come here.
//
// A division by zero never reaches these: the code generator checks the divisor first (C#'s DivideByZeroException), and
// so does riscv32_helpers.c; one would be the runtime's own mistake, which stops the program as the check does.
//
// None of them divides or multiplies 64 bits itself, or clang would call them again: the quotient is found by shifting
// and subtracting, as many steps as the quotient has bits (NSAU, XCHAL_HAVE_NSA, counts the leading zeros), and the
// product from four 16 x 16-bit products, which MULL makes exactly.

typedef unsigned int u32;
typedef int s32;
typedef unsigned long long u64;
typedef long long s64;

__attribute__((noreturn)) void ChipSharp_Runtime_DivideByZero(void);

// The quotient of n by d (d not 0), and the remainder in *remainder.
static u32 udivmod32(u32 n, u32 d, u32 *remainder)
{
    if (d == 0)
    {
        ChipSharp_Runtime_DivideByZero();
    }

    if (d > n)
    {
        *remainder = n;
        return 0;
    }

    // d shifted up under n's highest bit, then one bit of the quotient a step, highest first
    unsigned int shift = (unsigned int)(__builtin_clz(d) - __builtin_clz(n));
    d <<= shift;
    u32 quotient = 0;
    for (unsigned int step = 0; step <= shift; step++)
    {
        quotient <<= 1;
        if (n >= d)
        {
            n -= d;
            quotient |= 1;
        }

        d >>= 1;
    }

    *remainder = n;
    return quotient;
}

u32 __udivsi3(u32 dividend, u32 divisor)
{
    u32 remainder;
    return udivmod32(dividend, divisor, &remainder);
}

u32 __umodsi3(u32 dividend, u32 divisor)
{
    u32 remainder;
    (void)udivmod32(dividend, divisor, &remainder);
    return remainder;
}

// The magnitudes divided, then the signs: the quotient negative when they differ, the remainder the dividend's.
// int.MinValue / -1 (an OverflowException in C#, which the code generator checks first) gives int.MinValue.
s32 __divsi3(s32 dividend, s32 divisor)
{
    u32 n = dividend < 0 ? 0u - (u32)dividend : (u32)dividend;
    u32 d = divisor < 0 ? 0u - (u32)divisor : (u32)divisor;
    u32 remainder;
    u32 quotient = udivmod32(n, d, &remainder);
    return (dividend < 0) != (divisor < 0) ? (s32)(0u - quotient) : (s32)quotient;
}

s32 __modsi3(s32 dividend, s32 divisor)
{
    u32 n = dividend < 0 ? 0u - (u32)dividend : (u32)dividend;
    u32 d = divisor < 0 ? 0u - (u32)divisor : (u32)divisor;
    u32 remainder;
    (void)udivmod32(n, d, &remainder);
    return dividend < 0 ? (s32)(0u - remainder) : (s32)remainder;
}

// The full 64-bit product of two 32-bit numbers, from their 16-bit halves.
static u64 product32(u32 a, u32 b)
{
    u32 a0 = a & 0xffffu, a1 = a >> 16;
    u32 b0 = b & 0xffffu, b1 = b >> 16;
    u32 low = a0 * b0;
    u32 middle1 = a0 * b1;
    u32 middle2 = a1 * b0;
    u32 high = a1 * b1;
    u32 carry = (low >> 16) + (middle1 & 0xffffu) + (middle2 & 0xffffu);
    u32 lowWord = (low & 0xffffu) | (carry << 16);
    u32 highWord = high + (middle1 >> 16) + (middle2 >> 16) + (carry >> 16);
    return ((u64)highWord << 32) | lowWord;
}

// a * b, the low 64 bits (signed and unsigned alike): the low words' full product, and the cross products' low words in
// the high word.
s64 __muldi3(s64 a, s64 b)
{
    u32 aLow = (u32)(u64)a, aHigh = (u32)((u64)a >> 32);
    u32 bLow = (u32)(u64)b, bHigh = (u32)((u64)b >> 32);
    u64 result = product32(aLow, bLow);
    u32 high = (u32)(result >> 32) + aLow * bHigh + aHigh * bLow;
    return (s64)(((u64)high << 32) | (u32)result);
}
