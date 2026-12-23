// What OpenThread, mbedTLS and the radio driver ask of a C library beyond memcpy and its kind, which the runtime has.
// snprintf knows what they use: %c %s %d %i %u %x %X %p %%, with 0, -, a width, a precision, *, and h, hh, l, ll, z
#include <stdarg.h>
#include <stddef.h>
#include <stdint.h>
__attribute__((noreturn)) void chipsharp_fail(const char *message);
size_t strlen(const char *s) { size_t n = 0; while (s[n]) n++; return n; }
int strcmp(const char *a, const char *b)
{
    while (*a && *a == *b) { a++; b++; }
    return (unsigned char)*a - (unsigned char)*b;
}
int iscntrl(int c) { return (c >= 0 && c < 32) || c == 127; }
int isprint(int c) { return c >= 32 && c < 127; }
__attribute__((noreturn)) void abort(void) { chipsharp_fail("System.InvalidOperationException: OpenThread stopped."); }
__attribute__((noreturn)) void exit(int code) { (void)code; abort(); }
__attribute__((noreturn)) void chipsharp_ot_assert(const char *file, int line) { (void)file; (void)line; abort(); }
void __cxa_pure_virtual(void) { abort(); }

int vsnprintf(char *to, size_t room, const char *format, va_list args)
{
    size_t n = 0;
#define PUT(c) do { char put = (char)(c); if (n + 1 < room) to[n] = put; n++; } while (0)
    for (; *format; format++)
    {
        if (*format != '%') { PUT(*format); continue; }
        int left = 0, zero = 0, width = 0, precision = -1, size = 0;
        for (format++; *format == '-' || *format == '0'; format++) { if (*format == '-') left = 1; else zero = 1; }
        if (*format == '*') { width = va_arg(args, int); format++; }
        else while (*format >= '0' && *format <= '9') width = width * 10 + (*format++ - '0');
        if (*format == '.')
        {
            precision = 0;
            if (*++format == '*') { precision = va_arg(args, int); format++; }
            else while (*format >= '0' && *format <= '9') precision = precision * 10 + (*format++ - '0');
        }
        for (; *format == 'l' || *format == 'h' || *format == 'z'; format++) size += *format == 'l';
        char digits[24];
        const char *text = digits;
        int length = 0, minus = 0;
        switch (*format)
        {
        case 0: goto done;
        case 'c': digits[0] = (char)va_arg(args, int); length = 1; zero = 0; break;
        case 's':
            text = va_arg(args, const char *);
            while ((precision < 0 || length < precision) && text[length]) length++;
            zero = 0;
            break;
        case 'd': case 'i': case 'u': case 'x': case 'X': case 'p':
        {
            unsigned long long value;
            if (*format == 'd' || *format == 'i')
            {
                long long v = size > 1 ? va_arg(args, long long) : va_arg(args, int);
                minus = v < 0;
                value = minus ? 0ull - (unsigned long long)v : (unsigned long long)v;
            }
            else value = size > 1 ? va_arg(args, unsigned long long) : va_arg(args, unsigned);
            unsigned base = *format == 'x' || *format == 'X' || *format == 'p' ? 16 : 10;
            char *at = digits + sizeof digits;
            do { unsigned d = (unsigned)(value % base); *--at = (char)(d < 10 ? '0' + d : (*format == 'X' ? 'A' : 'a') + d - 10); value /= base; } while (value);
            text = at;
            length = (int)(digits + sizeof digits - at);
            break;
        }
        default: digits[0] = *format; length = 1; break;
        }
        int pad = width - length - minus;
        if (!left && !zero) for (; pad > 0; pad--) PUT(' ');
        if (minus) PUT('-');
        if (!left && zero) for (; pad > 0; pad--) PUT('0');
        for (int i = 0; i < length; i++) PUT(text[i]);
        for (; pad > 0; pad--) PUT(' ');
    }
done:
    if (room) to[n < room ? n : room - 1] = 0;
    return (int)n;
}
int snprintf(char *to, size_t room, const char *format, ...)
{
    va_list args;
    va_start(args, format);
    int n = vsnprintf(to, room, format, args);
    va_end(args);
    return n;
}
