// ChipSharp runtime for ARMv7-M chips: the helper functions the compiler calls.
//
// ARMv7-M divides 32-bit numbers itself (UDIV, SDIV: ARMv7-M ARM A7.7.127 and A7.7.169) and multiplies them into 64 bits
// (UMULL), and shifts 64-bit numbers with a few instructions, so of the ARM run-time ABI's (RTABI) helper functions LLVM
// calls only these here: the 64-bit division and remainder, and the copies of memory. ARMv6-M's 32-bit division,
// 64-bit multiply and shifts (armv6m_helpers.c, armv6m_divmod.S) are not needed.
//
//   __aeabi_uldivmod, __aeabi_ldivmod      64-bit division and remainder: the quotient in r0:r1, the remainder in r2:r3,
//                                          which C cannot return, so each is a few instructions of assembly around
//                                          chipsharp_udivmod64 and chipsharp_divmod64, which take a pointer to the
//                                          remainder on the stack
//   chipsharp_udivmod64, chipsharp_divmod64  the division itself: with a 32-bit divisor, two divisions of 64 by 32 bits
//                                          (Knuth's algorithm D in base 2^16, each step a UDIV: Hacker's Delight, 2nd
//                                          edition, 9-4, "divlu"); with a larger one, a quotient of 32 bits at most from
//                                          the divisor's top 32 bits, corrected by at most one (9-5, "udivdi3")
//   __aeabi_memcpy, __aeabi_memmove, __aeabi_memset, __aeabi_memclr (and their 4 and 8 forms), memcpy, memmove, memset,
//   memcmp                                 a word at a time where both addresses allow it, else byte by byte
//
// Division by zero never comes here: the code generator checks a divisor first (DivisionFunctions), as UDIV by zero
// gives 0 on a chip that does not trap it (CCR.DIV_0_TRP is 0 after reset). The file is compiled with -ffreestanding
// -fno-builtin (the target's clang flags), so that the copy loops are not turned into calls to memcpy; and the tests
// build it for the PC too, to check the division against .NET's (without the assembly, which is the chip's alone).

typedef unsigned int u32;
typedef int s32;
typedef unsigned long long u64;
typedef long long s64;
typedef __SIZE_TYPE__ size_t;

// ---- 64-bit division -----------------------------------------------------------------------------------------------

// The number of zero bits above the highest one bit; x is not 0 (CLZ, A7.7.24).
static u32 leading_zeros(u32 x)
{
    return (u32)__builtin_clz(x);
}

// (high:low) / divisor, high below the divisor so that the quotient fits 32 bits; the remainder too. Hacker's Delight's
// divlu: the divisor shifted until its top bit is 1, then two digits of 16 bits, each a 32-bit division by the divisor's
// top 16 bits that is at most 2 too big, corrected.
static u32 divide_64_by_32(u32 high, u32 low, u32 divisor, u32 *remainder)
{
    const u32 base = 0x10000u;
    u32 shift = leading_zeros(divisor);
    divisor <<= shift;
    u32 v1 = divisor >> 16;
    u32 v0 = divisor & 0xffffu;
    u32 u32_ = shift == 0 ? high : (high << shift) | (low >> (32u - shift));
    u32 u10 = low << shift;
    u32 u1 = u10 >> 16;
    u32 u0 = u10 & 0xffffu;

    u32 q1 = u32_ / v1;
    u32 rest = u32_ - q1 * v1;
    while (q1 >= base || q1 * v0 > base * rest + u1)
    {
        q1--;
        rest += v1;
        if (rest >= base)
        {
            break;
        }
    }

    u32 u21 = u32_ * base + u1 - q1 * divisor;
    u32 q0 = u21 / v1;
    rest = u21 - q0 * v1;
    while (q0 >= base || q0 * v0 > base * rest + u0)
    {
        q0--;
        rest += v1;
        if (rest >= base)
        {
            break;
        }
    }

    *remainder = (u21 * base + u0 - q0 * divisor) >> shift;
    return q1 * base + q0;
}

// dividend / divisor, the remainder stored; divisor is not 0.
u64 chipsharp_udivmod64(u64 dividend, u64 divisor, u64 *remainder)
{
    u32 n1 = (u32)(dividend >> 32);
    u32 n0 = (u32)dividend;
    u32 d1 = (u32)(divisor >> 32);
    u32 d0 = (u32)divisor;
    if (d1 == 0)
    {
        if (n1 == 0)
        {
            *remainder = n0 % d0;
            return n0 / d0;
        }

        // the high word first (its quotient and remainder), then the remainder and the low word, below the divisor
        u32 q1 = n1 / d0;
        u32 rest = n1 - q1 * d0;
        u32 q0 = divide_64_by_32(rest, n0, d0, &rest);
        *remainder = rest;
        return ((u64)q1 << 32) | q0;
    }

    if (dividend < divisor)
    {
        *remainder = dividend;
        return 0;
    }

    // a divisor of 33 bits or more: the quotient has 32 at most. From the divisor's top 32 bits (shifted until its top
    // bit is 1) and half the dividend (so that its high word is below them), a quotient at most one too big, before the
    // one too small that taking one away from it may leave
    u32 shift = leading_zeros(d1);
    u32 top = (u32)((divisor << shift) >> 32);
    u64 half = dividend >> 1;
    u32 ignored;
    u64 quotient = (u64)divide_64_by_32((u32)(half >> 32), (u32)half, top, &ignored) << shift >> 31;
    if (quotient != 0)
    {
        quotient--;
    }

    u64 rest = dividend - quotient * divisor;
    if (rest >= divisor)
    {
        quotient++;
        rest -= divisor;
    }

    *remainder = rest;
    return quotient;
}

// Rounds toward zero; the remainder has the dividend's sign (as in C and C#).
u64 chipsharp_divmod64(u64 dividend, u64 divisor, u64 *remainder)
{
    u32 dividend_negative = (u32)(dividend >> 63);
    u32 divisor_negative = (u32)(divisor >> 63);
    u64 rest;
    u64 quotient = chipsharp_udivmod64(dividend_negative ? 0u - dividend : dividend,
        divisor_negative ? 0u - divisor : divisor, &rest);
    *remainder = dividend_negative ? 0u - rest : rest;
    return dividend_negative != divisor_negative ? 0u - quotient : quotient;
}

#if defined(__arm__)
// The RTABI's entry points: the dividend in r0:r1, the divisor in r2:r3, as the C functions take them; their fifth
// argument, the remainder's address, on the stack ([sp]), the remainder itself at [sp + 8] (8-byte aligned), loaded into
// r2:r3 after the call.
__asm__(
    "    .syntax unified\n"
    "    .section .text.__aeabi_uldivmod, \"ax\", %progbits\n"
    "    .global __aeabi_uldivmod\n"
    "    .type __aeabi_uldivmod, %function\n"
    "    .thumb_func\n"
    "__aeabi_uldivmod:\n"
    "    push {r4, lr}\n"
    "    sub sp, sp, #16\n"
    "    add r4, sp, #8\n"
    "    str r4, [sp]\n"
    "    bl chipsharp_udivmod64\n"
    "    ldrd r2, r3, [sp, #8]\n"
    "    add sp, sp, #16\n"
    "    pop {r4, pc}\n"
    "    .size __aeabi_uldivmod, . - __aeabi_uldivmod\n"
    "\n"
    "    .section .text.__aeabi_ldivmod, \"ax\", %progbits\n"
    "    .global __aeabi_ldivmod\n"
    "    .type __aeabi_ldivmod, %function\n"
    "    .thumb_func\n"
    "__aeabi_ldivmod:\n"
    "    push {r4, lr}\n"
    "    sub sp, sp, #16\n"
    "    add r4, sp, #8\n"
    "    str r4, [sp]\n"
    "    bl chipsharp_divmod64\n"
    "    ldrd r2, r3, [sp, #8]\n"
    "    add sp, sp, #16\n"
    "    pop {r4, pc}\n"
    "    .size __aeabi_ldivmod, . - __aeabi_ldivmod\n");
#endif

// ---- Memory ----------------------------------------------------------------------------------------------------------

// Word by word while both addresses are multiples of 4 (a copy of an array of ints or objects), then the bytes left;
// byte by byte when they are not.
void __aeabi_memcpy(void *target, const void *source, size_t count)
{
    unsigned char *to = (unsigned char *)target;
    const unsigned char *from = (const unsigned char *)source;
    if ((((size_t)to | (size_t)from) & 3u) == 0)
    {
        for (; count >= 4u; count -= 4u, to += 4, from += 4)
        {
            *(u32 *)to = *(const u32 *)from;
        }
    }

    while (count-- > 0)
    {
        *to++ = *from++;
    }
}

void __aeabi_memmove(void *target, const void *source, size_t count)
{
    unsigned char *to = (unsigned char *)target;
    const unsigned char *from = (const unsigned char *)source;
    if (to <= from || to >= from + count)
    {
        __aeabi_memcpy(target, source, count);
        return;
    }

    while (count-- > 0)
    {
        to[count] = from[count];
    }
}

// The RTABI's memset takes the count before the value.
void __aeabi_memset(void *target, size_t count, int value)
{
    unsigned char *to = (unsigned char *)target;
    unsigned char byte = (unsigned char)value;
    if (((size_t)to & 3u) == 0)
    {
        u32 word = byte * 0x01010101u;
        for (; count >= 4u; count -= 4u, to += 4)
        {
            *(u32 *)to = word;
        }
    }

    while (count-- > 0)
    {
        *to++ = byte;
    }
}

void __aeabi_memclr(void *target, size_t count)
{
    __aeabi_memset(target, count, 0);
}

void __aeabi_memcpy4(void *target, const void *source, size_t count) __attribute__((alias("__aeabi_memcpy")));
void __aeabi_memcpy8(void *target, const void *source, size_t count) __attribute__((alias("__aeabi_memcpy")));
void __aeabi_memmove4(void *target, const void *source, size_t count) __attribute__((alias("__aeabi_memmove")));
void __aeabi_memmove8(void *target, const void *source, size_t count) __attribute__((alias("__aeabi_memmove")));
void __aeabi_memset4(void *target, size_t count, int value) __attribute__((alias("__aeabi_memset")));
void __aeabi_memset8(void *target, size_t count, int value) __attribute__((alias("__aeabi_memset")));
void __aeabi_memclr4(void *target, size_t count) __attribute__((alias("__aeabi_memclr")));
void __aeabi_memclr8(void *target, size_t count) __attribute__((alias("__aeabi_memclr")));

void *memcpy(void *target, const void *source, size_t count)
{
    __aeabi_memcpy(target, source, count);
    return target;
}

void *memmove(void *target, const void *source, size_t count)
{
    __aeabi_memmove(target, source, count);
    return target;
}

void *memset(void *target, int value, size_t count)
{
    __aeabi_memset(target, count, value);
    return target;
}

int memcmp(const void *a, const void *b, size_t count)
{
    const unsigned char *x = (const unsigned char *)a;
    const unsigned char *y = (const unsigned char *)b;
    for (size_t i = 0; i < count; i++)
    {
        if (x[i] != y[i])
        {
            return x[i] < y[i] ? -1 : 1;
        }
    }

    return 0;
}
