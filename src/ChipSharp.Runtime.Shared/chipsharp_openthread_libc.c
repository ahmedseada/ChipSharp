// The few C library functions OpenThread, mbedTLS and the nRF52840's radio driver call beyond memcpy and its kind, which
// the chip's runtime has (chipsharp_openthread_libc.h, whose top says how they come here). Only what they call: another one
// is missing when the program is linked, so nothing here is a guess.
//
// snprintf knows what their format strings have: %c %s %d %i %u %x %X %p %%, the flags 0 and -, a width and a precision (as
// numbers or *), and the lengths hh, h, l, ll and z. It counts and cuts as C's does (C11 7.21.6.5): the text always ends
// with a 0 where there is room for one, and the result is the whole text's length.

#include "chipsharp_openthread_libc.h"

// Stops the program with <message> (the runtime's failures).
__attribute__((noreturn)) void chipsharp_fail(const char *message);

size_t strlen(const char *text)
{
    size_t count = 0;
    while (text[count] != 0)
    {
        count++;
    }

    return count;
}

int strcmp(const char *a, const char *b)
{
    while (*a != 0 && *a == *b)
    {
        a++;
        b++;
    }

    return (unsigned char)*a - (unsigned char)*b;
}

int iscntrl(int letter)
{
    return (letter >= 0 && letter < 32) || letter == 127;
}

int isprint(int letter)
{
    return letter >= 32 && letter < 127;
}

__attribute__((noreturn)) void chipsharp_openthread_assert(void)
{
    chipsharp_fail("System.InvalidOperationException: Thread's software found itself in a state it cannot go on from.");
}

__attribute__((noreturn)) void abort(void)
{
    chipsharp_openthread_assert();
}

__attribute__((noreturn)) void exit(int code)
{
    (void)code;
    chipsharp_openthread_assert();
}

// What a C++ class's virtual function without a body is (the Itanium C++ ABI's name for it): nothing calls it.
void __cxa_pure_virtual(void)
{
    chipsharp_openthread_assert();
}

// The text being made: what does not fit is counted, not written.
struct text
{
    char *to;
    size_t room;
    size_t count;
};

static void put(struct text *text, char letter)
{
    if (text->count + 1 < text->room)
    {
        text->to[text->count] = letter;
    }

    text->count++;
}

static void pad(struct text *text, char letter, int count)
{
    for (; count > 0; count--)
    {
        put(text, letter);
    }
}

// A width or a precision: digits, or * for the next value.
static int number(const char **format, va_list *values)
{
    if (**format == '*')
    {
        (*format)++;
        return va_arg(*values, int);
    }

    int value = 0;
    for (; **format >= '0' && **format <= '9'; (*format)++)
    {
        value = value * 10 + (**format - '0');
    }

    return value;
}

int vsnprintf(char *to, size_t room, const char *format, va_list given)
{
    struct text text = { to, room, 0 };
    va_list values;
    va_copy(values, given);
    for (; *format != 0; format++)
    {
        if (*format != '%')
        {
            put(&text, *format);
            continue;
        }

        int left = 0;
        int zeros = 0;
        for (format++; *format == '-' || *format == '0'; format++)
        {
            left |= *format == '-';
            zeros |= *format == '0';
        }

        int width = number(&format, &values);
        int precision = -1;
        if (*format == '.')
        {
            format++;
            precision = number(&format, &values);
        }

        int longs = 0; // int, long and size_t are 32 bits on these chips: only ll is wider
        for (; *format == 'h' || *format == 'l' || *format == 'z'; format++)
        {
            longs += *format == 'l';
        }

        char digits[20]; // 2^64 has 20
        const char *from = digits;
        int length = 1;
        int minus = 0;
        if (*format == 0)
        {
            break;
        }
        else if (*format == 'c')
        {
            digits[0] = (char)va_arg(values, int);
            zeros = 0;
        }
        else if (*format == 's')
        {
            from = va_arg(values, const char *);
            for (length = 0; (precision < 0 || length < precision) && from[length] != 0; length++)
            {
            }

            zeros = 0;
        }
        else if (*format == 'd' || *format == 'i' || *format == 'u' || *format == 'x' || *format == 'X' || *format == 'p')
        {
            unsigned long long value;
            if (*format == 'd' || *format == 'i')
            {
                long long with_sign = longs > 1 ? va_arg(values, long long) : va_arg(values, int);
                minus = with_sign < 0;
                value = minus ? 0ull - (unsigned long long)with_sign : (unsigned long long)with_sign;
            }
            else
            {
                value = longs > 1 ? va_arg(values, unsigned long long) : va_arg(values, unsigned);
            }

            unsigned base = *format == 'x' || *format == 'X' || *format == 'p' ? 16 : 10;
            char ten = *format == 'X' ? 'A' : 'a';
            char *at = digits + sizeof digits;
            do
            {
                unsigned digit = (unsigned)(value % base);
                *--at = (char)(digit < 10 ? '0' + digit : ten + digit - 10);
                value /= base;
            }
            while (value != 0);
            from = at;
            length = (int)(digits + sizeof digits - at);
        }
        else
        {
            digits[0] = *format; // %% itself
        }

        int free_places = width - length - minus;
        if (!left && !zeros)
        {
            pad(&text, ' ', free_places);
        }

        if (minus)
        {
            put(&text, '-');
        }

        if (!left && zeros)
        {
            pad(&text, '0', free_places);
        }

        for (int i = 0; i < length; i++)
        {
            put(&text, from[i]);
        }

        if (left)
        {
            pad(&text, ' ', free_places);
        }
    }

    va_end(values);
    if (room > 0)
    {
        to[text.count < room ? text.count : room - 1] = 0;
    }

    return (int)text.count;
}

int snprintf(char *to, size_t room, const char *format, ...)
{
    va_list values;
    va_start(values, format);
    int count = vsnprintf(to, room, format, values);
    va_end(values);
    return count;
}
