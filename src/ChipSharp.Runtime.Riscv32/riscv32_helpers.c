// ChipSharp runtime for 32-bit RISC-V chips (RV32IMAC): the helper functions the compiler calls.
//
// RV32's M extension multiplies and divides 32-bit values, and LLVM makes a 64-bit product, the 64-bit shifts and
// compares out of 32-bit instructions; what it cannot make, it calls, and no library provides it here:
//
//   __udivdi3, __divdi3, __umoddi3, __moddi3   64-bit division and remainder (compiler-rt's names, as LLVM calls them
//                                              on every target but ARM's)
//   memcpy, memmove, memset, memcmp            the copies LLVM makes calls of (a struct or an array copied, cleared,
//                                              filled), and what the runtime's C calls
//
// Float and double arithmetic in software (no F or D) is compiler-rt's (the armv6m runtime's CompilerRt files, which
// define the plain names on RISC-V: __addsf3, __muldf3, __ltdf2, __fixdfsi, ...), and so are __clzsi2 and __clzdi2.
//
// Written with 32-bit division only: a 64-bit one would be compiled into a call of itself. The file is compiled with
// -ffreestanding -fno-builtin (the target's clang flags), so that the copy loops are not turned into calls to memcpy.

typedef unsigned int u32;
typedef unsigned long long u64;
typedef long long s64;
typedef __SIZE_TYPE__ size_t;
typedef __UINTPTR_TYPE__ uintptr_t;

// riscv32_failures.c (weak), or the chip runtime's: says so, and stops
__attribute__((noreturn)) void ChipSharp_Runtime_DivideByZero(void);

// ---- 64-bit division ----------------------------------------------------------------------------------------------

// The number of zero bits above the highest one bit of a value that is not 0.
static int leading_zeros(u64 x)
{
    int count = 0;
    for (u64 bit = 1ull << 63; (x & bit) == 0; bit >>= 1)
    {
        count++;
    }

    return count;
}

// Long division, one quotient bit per step, from where the divisor lines up with the dividend's highest bit; a 32-bit
// dividend and divisor take divu and remu. Division by zero stops the program (DivideByZeroException).
static u64 udivmod64(u64 dividend, u64 divisor, u64 *remainder)
{
    if (divisor == 0)
    {
        ChipSharp_Runtime_DivideByZero();
    }

    if ((dividend >> 32) == 0 && (divisor >> 32) == 0)
    {
        u32 a = (u32)dividend, b = (u32)divisor;
        *remainder = a % b;
        return a / b;
    }

    u64 quotient = 0;
    if (dividend >= divisor)
    {
        int shift = leading_zeros(divisor) - leading_zeros(dividend);
        divisor <<= shift; // its highest bit is now the dividend's: nothing is shifted out
        for (int step = 0; step <= shift; step++)
        {
            quotient <<= 1;
            if (dividend >= divisor)
            {
                dividend -= divisor;
                quotient |= 1;
            }

            divisor >>= 1;
        }
    }

    *remainder = dividend;
    return quotient;
}

static u64 magnitude64(s64 value)
{
    return value < 0 ? 0ull - (u64)value : (u64)value;
}

u64 __udivdi3(u64 dividend, u64 divisor)
{
    u64 remainder;
    return udivmod64(dividend, divisor, &remainder);
}

u64 __umoddi3(u64 dividend, u64 divisor)
{
    u64 remainder;
    udivmod64(dividend, divisor, &remainder);
    return remainder;
}

// Signed division rounds toward zero, and the remainder has the dividend's sign (as in C and C#).
s64 __divdi3(s64 dividend, s64 divisor)
{
    u64 remainder;
    u64 quotient = udivmod64(magnitude64(dividend), magnitude64(divisor), &remainder);
    return (dividend ^ divisor) < 0 ? (s64)(0ull - quotient) : (s64)quotient;
}

s64 __moddi3(s64 dividend, s64 divisor)
{
    u64 remainder;
    udivmod64(magnitude64(dividend), magnitude64(divisor), &remainder);
    return dividend < 0 ? (s64)(0ull - remainder) : (s64)remainder;
}

// ---- Memory -------------------------------------------------------------------------------------------------------
//
// By words where both addresses are as far from a multiple of 4 as each other, else by bytes: a RISC-V core may trap on a
// word at an address that is no multiple of 4, and part of an ESP32's RAM takes whole words only. Memory only: nothing here
// may be used on a peripheral's registers or FIFO, whose width and order matter (the drivers there have loops of their own).
// In C, the Xtensa's too: ESP32 boards with PSRAM build with -mfix-esp32-psram-cache-issue, which keeps the stores of
// compiled code clear of a bug of the chip's revisions 0 to 2, and would not touch assembly.

#if defined(__riscv_32e) || defined(__XTENSA_CALL0_ABI__)

// The CH32V003 and the ESP8266: small. The CH32V003 has 16 KB of flash, of which the functions below would take 200 bytes
// more, and 2 KB of RAM, so few copies long enough to gain by them.
void *memcpy(void *destination, const void *source, size_t count)
{
    unsigned char *to = destination;
    const unsigned char *from = source;
    if ((((uintptr_t)to | (uintptr_t)from) & 3) == 0)
    {
        for (; count >= 4; count -= 4, to += 4, from += 4)
        {
            *(u32 *)to = *(const u32 *)from;
        }
    }

    while (count-- > 0)
    {
        *to++ = *from++;
    }

    return destination;
}

void *memmove(void *destination, const void *source, size_t count)
{
    unsigned char *to = destination;
    const unsigned char *from = source;
    if (to <= from || to >= from + count)
    {
        return memcpy(destination, source, count);
    }

    // they overlap and the destination is after the source: from the end, back
    while (count-- > 0)
    {
        to[count] = from[count];
    }

    return destination;
}

void *memset(void *destination, int value, size_t count)
{
    unsigned char *to = destination;
    unsigned char byte = (unsigned char)value;
    if (((uintptr_t)to & 3) == 0)
    {
        u32 word = byte * 0x01010101u;
        for (; count >= 4; count -= 4, to += 4)
        {
            *(u32 *)to = word;
        }
    }

    while (count-- > 0)
    {
        *to++ = byte;
    }

    return destination;
}

#else

// Four words at a time from 16 bytes on, which takes half the time of one by one from about 128 bytes on. Most copies are
// small, so those come first: the tests below are in the order that keeps 1 to 15 bytes as fast as a plain loop has them
// (with the ESP32-CAM's flag above, 1 or 2 cycles slower).
#define OFTEN(condition) __builtin_expect(condition, 1)
#define RARELY(condition) __builtin_expect(condition, 0)

// The pointer as it is now, in a register: without, clang keeps a second copy of it in step, one more instruction a byte.
#define SETTLED(pointer) __asm__("" : "+r"(pointer))

static inline __attribute__((always_inline)) void *copy_up(void *destination, const void *source, size_t count)
{
    unsigned char *to = destination;
    const unsigned char *from = source;
    if (RARELY(count >= 16) && (((uintptr_t)to ^ (uintptr_t)from) & 3) == 0)
    {
        for (; ((uintptr_t)to & 3) != 0; count--)
        {
            *to++ = *from++;
        }

        // the bytes up to a multiple of 4 may leave fewer than 16
        for (; count >= 16; count -= 16, to += 16, from += 16)
        {
            u32 a = ((const u32 *)from)[0], b = ((const u32 *)from)[1], c = ((const u32 *)from)[2], d = ((const u32 *)from)[3];
            ((u32 *)to)[0] = a;
            ((u32 *)to)[1] = b;
            ((u32 *)to)[2] = c;
            ((u32 *)to)[3] = d;
        }
    }

    unsigned char *end = to + count;
    if ((((uintptr_t)to | (uintptr_t)from) & 3) == 0 && count >= 4)
    {
        unsigned char *last = end - 3;
        do
        {
            u32 word = *(const u32 *)from;
            from += 4;
            *(u32 *)to = word;
            to += 4;
        }
        while (to < last);
    }

    while (to != end)
    {
        unsigned char byte = *from;
        from++;
        *to = byte;
        to++;
        SETTLED(to);
    }

    return destination;
}

// noinline: memmove would have a copy of it
__attribute__((noinline)) void *memcpy(void *destination, const void *source, size_t count)
{
    return copy_up(destination, source, count);
}

void *memmove(void *destination, const void *source, size_t count)
{
    // the destination before the source, or the two apart: from the start on never writes a byte still to be read
    if (OFTEN((uintptr_t)destination - (uintptr_t)source >= count))
    {
#ifdef __riscv
        __attribute__((musttail)) return memcpy(destination, source, count);
#else
        return copy_up(destination, source, count); // the windowed ABI has no such jump, and a call takes 10 cycles
#endif
    }

    // they overlap and the destination is after the source: from the end, back
    unsigned char *to = destination;
    const unsigned char *from = source;
    if (count >= 8 && (((uintptr_t)to ^ (uintptr_t)from) & 3) == 0)
    {
        while (((uintptr_t)(to + count) & 3) != 0)
        {
            count--;
            to[count] = from[count];
        }

        do
        {
            count -= 4;
            *(u32 *)(to + count) = *(const u32 *)(from + count);
        }
        while (count >= 4);
    }

    while (count-- > 0)
    {
        to[count] = from[count];
    }

    return destination;
}

// Words from to on, four at a time, then one; returns where fewer than 4 bytes are left before end.
static inline __attribute__((always_inline)) unsigned char *fill_words(unsigned char *to, unsigned char *end, u32 word)
{
    for (unsigned char *last = end - 15; to < last; to += 16)
    {
        ((u32 *)to)[0] = word;
        ((u32 *)to)[1] = word;
        ((u32 *)to)[2] = word;
        ((u32 *)to)[3] = word;
    }

    for (unsigned char *last = end - 3; to < last; to += 4)
    {
        *(u32 *)to = word;
    }

    return to;
}

void *memset(void *destination, int value, size_t count)
{
    unsigned char *to = destination;
    unsigned char *end = to + count;
    if (OFTEN(((uintptr_t)to & 3) == 0))
    {
        if (count >= 4)
        {
            // one word after the other as long as there are any: the size is looked at once for each
            u32 word = (unsigned char)value * 0x01010101u;
            ((u32 *)to)[0] = word;
            if (count < 8)
            {
                to += 4;
            }
            else
            {
                ((u32 *)to)[1] = word;
                if (count < 12)
                {
                    to += 8;
                }
                else
                {
                    ((u32 *)to)[2] = word;
                    to = count < 16 ? to + 12 : fill_words(to + 12, end, word);
                }
            }
        }
    }
    else if (count >= 16)
    {
        do
        {
            *to++ = (unsigned char)value;
        }
        while (((uintptr_t)to & 3) != 0);

        to = fill_words(to, end, (unsigned char)value * 0x01010101u);
    }

    while (to != end)
    {
        *to = (unsigned char)value;
        to++;
        SETTLED(to);
    }

    return destination;
}

#endif

int memcmp(const void *left, const void *right, size_t count)
{
    const unsigned char *a = left, *b = right;
    for (size_t i = 0; i < count; i++)
    {
        if (a[i] != b[i])
        {
            return a[i] < b[i] ? -1 : 1;
        }
    }

    return 0;
}
