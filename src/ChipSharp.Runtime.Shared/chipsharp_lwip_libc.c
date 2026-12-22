// The C library functions lwIP 2.1.3's files call that ChipSharp's ARM runtimes do not have (chipsharp_lwip_libc.h says
// which and where from): strlen, strcmp, strncmp, strstr and atoi, as the C standard says (C11 7.24, 7.22.1.2).
// Freestanding: built with -ffreestanding, so the compiler does not turn these loops back into calls of themselves; each
// in a section of its own (-ffunction-sections), which the linker drops when nothing calls it.
#include "chipsharp_lwip_libc.h"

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
    const unsigned char *x = (const unsigned char *)a;
    const unsigned char *y = (const unsigned char *)b;
    while (*x != 0 && *x == *y)
    {
        x++;
        y++;
    }

    return *x == *y ? 0 : *x < *y ? -1 : 1;
}

int strncmp(const char *a, const char *b, size_t count)
{
    const unsigned char *x = (const unsigned char *)a;
    const unsigned char *y = (const unsigned char *)b;
    for (size_t i = 0; i < count; i++)
    {
        if (x[i] != y[i])
        {
            return x[i] < y[i] ? -1 : 1;
        }

        if (x[i] == 0)
        {
            break;
        }
    }

    return 0;
}

char *strstr(const char *text, const char *part)
{
    if (*part == 0)
    {
        return (char *)text;
    }

    for (; *text != 0; text++)
    {
        size_t i = 0;
        while (part[i] != 0 && text[i] == part[i])
        {
            i++;
        }

        if (part[i] == 0)
        {
            return (char *)text;
        }
    }

    return 0;
}

// Leading white space, a sign, then decimal digits (C11 7.22.1.2, as strtol in base 10); 0 when none. A number past
// int's range wraps rather than being undefined: lwIP reads only an interface's small number with it.
int atoi(const char *text)
{
    while (*text == ' ' || (*text >= '\t' && *text <= '\r'))
    {
        text++;
    }

    int negative = *text == '-';
    if (*text == '-' || *text == '+')
    {
        text++;
    }

    unsigned int value = 0;
    while (*text >= '0' && *text <= '9')
    {
        value = value * 10u + (unsigned int)(*text - '0');
        text++;
    }

    return (int)(negative ? 0u - value : value);
}
