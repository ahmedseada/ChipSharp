// ChipSharp runtime for Padauk chips: Console.Write and Console.WriteLine of a float, as .NET writes it, for the
// toolchain "sdcc" only (ChipSharp's own Padauk back end refuses floats). A file of its own in the library: a program
// that writes no float takes none of it.
//
//   ChipSharp_Runtime_WriteFloat32, WriteLineFloat32   Console.Write(float), WriteLine(float)
//
// The text is that of src/ChipSharp.Runtime.Shared/chipsharp_float_text.c, which every other target prints a float
// with, by the same steps: Steele and White's free-format algorithm (Dragon4), on exact big integers, for the fewest
// digits that read back as the value (on a tie, the even digit); plain notation from 0.0001 up to below 10^9, else one
// digit, the point and an exponent of two digits ("1E+09", "1.5E-05"); "0", "-0", "NaN", "Infinity", "-Infinity".
// That file, as SDCC compiles it for these chips, takes 2744 words and 626 bytes of RAM (its big integers are of 32-bit
// words, on the stack it does not have here); this one is written for an 8-bit chip whose C keeps every value in RAM:
//   - the big integers are of bytes, all three in one array of 60 bytes, each found by where it starts in it. A float's
//     largest is below 2^150 * 10 * 10 (the smallest float's scale, times 10 twice): 157 bits, 20 bytes;
//   - half the distance to the next value below, when it is half as far as the next one above (a power of 2), is
//     above / 2 exactly: it is compared through sum_sign(value, value, above), not kept in a fourth big integer;
//   - k, the digits before the point, is found by multiplying by 10 until the value is between scale / 10 and scale,
//     not estimated from a logarithm (32-bit multiplications, which SDCC does in a helper);
//   - the characters go to the console one by one (padauk_console.s), not into a buffer.
// 662 words (678 on the PDK13); RAM of its own 98 bytes (the 60, 10 digits, the parameter's 4, SDCC's cells for the
// rest), and 15 of the cells SDCC overlays for functions that call none. So it fits a PDK15 chip (256 bytes of RAM)
// beside a small program, hardly a PDK14 one (128), not a PDK13 (64).
//
// Sources: chipsharp_float_text.c (its steps, its comments); G. L. Steele and J. L. White, "How to print floating-point
// numbers accurately", PLDI 1990; IEEE 754's binary32 (1 sign bit, 8 exponent bits biased by 127, 23 fraction bits);
// .NET's Single.ToString(), "R" since .NET Core 3.0.

// The float's 4 bytes, the lowest first: the parameter of both entries (entries, below).
extern unsigned char padauk_float_bits[4];

// Each big integer's place in big: 20 bytes, the lowest first. NONE stands for 0 in sum_sign.
#define BYTES 20
#define VALUE 0
#define SCALE BYTES
#define ABOVE (2 * BYTES)
#define NONE 0xff

static unsigned char big[3 * BYTES];
static unsigned char digits[10];
static unsigned char count;
static unsigned char next;
static signed char point;
static unsigned char even;
static unsigned char below;
static unsigned char out;

// out to the console (padauk_console.s): a call, which SDCC takes as changing A and p.
static void put(void) __naked
{
    __asm
        mov a, _out
        goto _padauk_console_put
    __endasm;
}

#define PUT(c) (out = (c), put())

// The next digit, or 0 past the last.
static void put_digit(void)
{
    PUT(next < count ? '0' + digits[next++] : '0');
}

// x = x * 2^shift.
static void big_shift(unsigned char x, unsigned char shift)
{
    for (; shift != 0; shift--)
    {
        unsigned char i;
        unsigned char carry = 0;
        for (i = x; i < x + BYTES; i++)
        {
            unsigned char b = big[i];
            big[i] = (unsigned char)(b << 1) | carry;
            carry = b >> 7;
        }
    }
}

// x = x * 10: each byte times 10 plus the carry is at most 2559, its high byte the next carry.
static void big_times10(unsigned char x)
{
    unsigned char i;
    unsigned char carry = 0;
    for (i = x; i < x + BYTES; i++)
    {
        unsigned int t = big[i];
        t = (t << 3) + (t << 1) + carry;
        big[i] = (unsigned char)t;
        carry = (unsigned char)(t >> 8);
    }
}

// The sign of a + b - c (b NONE: a - c), worked out without making a + b: c - a - b byte by byte, the borrow up to 2.
static signed char sum_sign(unsigned char a, unsigned char b, unsigned char c)
{
    unsigned char i;
    unsigned char borrow = 0;
    unsigned char rest = 0;
    for (i = 0; i < BYTES; i++)
    {
        int d = (int)big[c + i] - big[a + i] - borrow;
        if (b != NONE)
        {
            d -= big[b + i];
        }

        rest |= (unsigned char)d;
        borrow = (unsigned char)(0 - (d >> 8));
    }

    return borrow != 0 ? 1 : rest != 0 ? -1 : 0;
}

// value = value - scale, where scale is not above value.
static void subtract_scale(void)
{
    unsigned char i;
    unsigned char borrow = 0;
    for (i = 0; i < BYTES; i++)
    {
        int d = (int)big[VALUE + i] - big[SCALE + i] - borrow;
        big[VALUE + i] = (unsigned char)d;
        borrow = (unsigned char)(d >> 8) & 1;
    }
}

// The shortest digits of value / scale (each 0-9; the first and the last not 0) into digits and count, and point,
// where the decimal point goes: the value is 0.d1d2d3... * 10^point. above / scale is half the distance to the next
// value up, and to the next one down too, unless below is VALUE: then that one is half as far, and value - above / 2
// is compared as 2 * value - above. even: the value's last bit is 0, so reading rounds a tie to it, and the ends of
// the range read back as the value too.
static void shortest_digits(void)
{
    point = 0;
    while (sum_sign(VALUE, NONE, SCALE) < 0)
    {
        big_times10(VALUE);
        big_times10(ABOVE);
        point--;
    }

    while (sum_sign(VALUE, NONE, SCALE) >= 0)
    {
        big_times10(SCALE);
        point++;
    }

    // One digit at a time, until the digits so far, or the digits so far with the last one more, are within the
    // range that reads back as the value (down: value - below <= 0, or < 0 when odd; up: value + above - scale >= 0,
    // or > 0 when odd).
    count = 0;
    for (;;)
    {
        unsigned char digit = 0;
        unsigned char down;
        unsigned char up;
        big_times10(VALUE);
        big_times10(ABOVE);
        while (sum_sign(VALUE, NONE, SCALE) >= 0)
        {
            subtract_scale();
            digit++;
        }

        down = sum_sign(VALUE, below, ABOVE) < (signed char)even;
        up = (signed char)(sum_sign(VALUE, ABOVE, SCALE) + even) > 0;
        if (!down && !up)
        {
            digits[count++] = digit;
            continue;
        }

        // When both are within range, the closer one (2 * value - scale's sign); on a tie, the even digit.
        if (down && up)
        {
            up = (signed char)(sum_sign(VALUE, VALUE, SCALE) + (digit & 1)) > 0;
        }

        digit += up;

        // A 9 rounded up carries into the digits before it; 9s all the way up make the value 1 * 10^point.
        while (digit > 9)
        {
            if (count == 0)
            {
                digit = 1;
                point++;
                break;
            }

            digit = digits[--count] + 1;
        }

        digits[count++] = digit;
        break;
    }

    while (digits[count - 1] == 0)
    {
        count--;
    }
}

// The text of the float in padauk_float_bits, after Console.Write's start (padauk_console_end, in entries).
static void float_text(void)
{
    unsigned char biased = (unsigned char)(padauk_float_bits[3] << 1);
    unsigned char fraction = padauk_float_bits[2];
    signed char exponent;
    if ((fraction & 0x80) != 0)
    {
        biased++;
    }

    fraction = padauk_float_bits[0] | padauk_float_bits[1] | (fraction & 0x7f);
    if (biased == 0xff && fraction != 0)
    {
        PUT('N');
        PUT('a');
        PUT('N');
        return;
    }

    if ((padauk_float_bits[3] & 0x80) != 0)
    {
        PUT('-');
    }

    if (biased == 0xff)
    {
        PUT('I');
        PUT('n');
        PUT('f');
        PUT('i');
        PUT('n');
        PUT('i');
        PUT('t');
        PUT('y');
        return;
    }

    if ((biased | fraction) == 0)
    {
        PUT('0');
        return;
    }

    // value = m * 2^exponent, m with the implicit bit above the fraction when the number is normal. One with only that
    // bit (a power of 2) has its next value below half as far as the next one above, but the smallest normal number,
    // whose next value below, the largest subnormal one, is as far (as chipsharp_float_text.c). All times 2, which
    // makes above, half the distance to the next value up, a whole number: value = m * 2^(up + 1), scale =
    // 2^(down + 1), above = 2^up, where up is the exponent when it is above 0, else 0, and down its magnitude when it is
    // below 0, else 0.
    for (next = 0; next < 3 * BYTES; next++)
    {
        big[next] = 0;
    }

    big[VALUE] = padauk_float_bits[0];
    big[VALUE + 1] = padauk_float_bits[1];
    big[VALUE + 2] = padauk_float_bits[2] & 0x7f;
    big[SCALE] = 1;
    big[ABOVE] = 1;
    even = (padauk_float_bits[0] & 1) ^ 1;
    below = NONE;
    if (biased != 0)
    {
        big[VALUE + 2] |= 0x80;
        if (biased != 1 && fraction == 0)
        {
            below = VALUE;
        }
    }
    else
    {
        biased = 1;
    }

    // the exponent is biased - 150, -149 to 104
    next = biased > 150 ? biased - 150 : 0;
    big_shift(VALUE, next + 1);
    big_shift(SCALE, biased < 150 ? 151 - biased : 1);
    big_shift(ABOVE, next);
    shortest_digits();

    // .NET's general format: an exponent when the point is more than 9 digits in (a float's precision), or 4 or more
    // zeros would follow it, and then one digit before the point; else the digits before the point (0 when none, and
    // zeros past the last digit), then the point, zeros and the rest when there is a rest.
    exponent = -128;
    if (point > 9 || point < -3)
    {
        exponent = point - 1;
        point = 1;
    }

    next = 0;
    if (point <= 0)
    {
        PUT('0');
    }

    for (biased = (unsigned char)point; (signed char)biased > 0; biased--)
    {
        put_digit();
    }

    if (next < count)
    {
        PUT('.');
        for (; point < 0; point++)
        {
            PUT('0');
        }

        while (next < count)
        {
            put_digit();
        }
    }

    // A float's exponent has two digits: 45 at most (1E-45), 38 up (3.4028235E+38).
    if (exponent != -128)
    {
        PUT('E');
        out = '+';
        if (exponent < 0)
        {
            out = '-';
            exponent = -exponent;
        }

        put();
        for (biased = '0'; exponent >= 10; exponent -= 10)
        {
            biased++;
        }

        PUT(biased);
        PUT('0' + (unsigned char)exponent);
    }
}

// The entries, as SDCC calls them: one parameter for both, the float's 4 bytes at a fixed address; Console.Write's
// start (a high surrogate still waiting written as U+FFFD: padauk_console_text.s), then the text; WriteLine's "\r\n".
static void entries(void) __naked
{
    __asm
        .area DATA
_ChipSharp_Runtime_WriteFloat32_PARM_1::
_ChipSharp_Runtime_WriteLineFloat32_PARM_1::
_padauk_float_bits::
        .ds 4
        .area CODE
_ChipSharp_Runtime_WriteLineFloat32::
        call _ChipSharp_Runtime_WriteFloat32
        goto _ChipSharp_Runtime_WriteLine
_ChipSharp_Runtime_WriteFloat32::
        call _padauk_console_end
        goto _float_text
    __endasm;
}
