// ChipSharp runtime for Linux x86-64 programs: the few Windows functions that the windows-x64 runtime's portable files
// call (chipsharp_failures.c: the failures' messages; chipsharp_ble_windows.c: the Bluetooth LE stand-in's script and
// trace), written on Linux's system calls, so that those files are compiled for Linux as they are. The target's flags
// make their "__declspec(x)" an "__attribute__((x))" and their "__stdcall" nothing; their types are theirs (DWORD is
// their "unsigned long", WCHAR the compiler's wchar_t: 32 bits here, a whole code point), and the same here.
//
// Freestanding: no headers and no C library.
//
//   GetStdHandle(-10, -11, -12)   standard input, output and error
//   WriteFile, ReadFile           write and read; a closed pipe or an error gives FALSE. Standard error's lines end
//                                 with "\n", as .NET's on Linux: a "\r" before a "\n" in what the failures' messages
//                                 write there (chipsharp_failures.c writes Windows' "\r\n") is left out
//   CreateFileW                   open (GENERIC_READ and OPEN_EXISTING) or create anew (GENERIC_WRITE and CREATE_ALWAYS:
//                                 O_CREAT | O_TRUNC, the user's umask on 0666), the name from WCHARs to UTF-8
//   CloseHandle                   close
//   GetEnvironmentVariableW       the environment (chipsharp_linux_environment), its value from UTF-8 to WCHARs; the
//                                 sizes as Windows gives them (the WCHARs written, or those a buffer too small needs)
//   ExitProcess                   exit_group with the code, except the two .NET ends a process with on Windows (an
//                                 exception nothing caught, 0x80131506; a stack overflow, 0xC00000FD), which end it as
//                                 .NET ends it on Linux: by SIGABRT (chipsharp_linux_abort)
//
// A HANDLE is the file descriptor plus one, so that 0 is "no handle" as the stand-in has it, and -1 is
// INVALID_HANDLE_VALUE.

typedef void *HANDLE;
typedef unsigned long DWORD;
typedef int BOOL;
typedef __WCHAR_TYPE__ WCHAR;

#define SYS_READ 0
#define SYS_WRITE 1
#define SYS_CLOSE 3
#define SYS_OPENAT 257
#define SYS_EXIT_GROUP 231

#define AT_FDCWD (-100)
#define O_RDONLY 0
#define O_WRONLY 01
#define O_CREAT 0100
#define O_TRUNC 01000
#define O_CLOEXEC 02000000
#define EINTR 4

#define GENERIC_READ 0x80000000u
#define GENERIC_WRITE 0x40000000u
#define CREATE_ALWAYS 2u
#define INVALID_HANDLE_VALUE ((HANDLE)(long long)-1)

#define STATUS_STACK_OVERFLOW 0xC00000FDu
#define DOTNET_UNHANDLED 0x80131506u

// The longest path made from a name, in UTF-8 bytes (Linux's PATH_MAX).
#define PATH_BYTES 4096

long chipsharp_linux_syscall(long number, long a, long b, long c, long d, long e, long f);
__attribute__((noreturn)) void chipsharp_linux_abort(void);
extern char **chipsharp_linux_environment;

static int descriptor_of(HANDLE handle)
{
    return (int)((long long)handle - 1);
}

static HANDLE handle_of(long descriptor)
{
    return (HANDLE)(long long)(descriptor + 1);
}

HANDLE GetStdHandle(DWORD which)
{
    int number = (int)which; // -10, -11, -12
    return number >= -12 && number <= -10 ? handle_of(-10 - number) : INVALID_HANDLE_VALUE;
}

// Writes to standard error without the "\r" of each "\r\n" (a "\r" at the end waits for what comes next); the count
// written is the count given, as all of it was taken.
static BOOL write_error(const unsigned char *bytes, DWORD count, DWORD *written)
{
    static int held_return; // a "\r" ended the last write: written before the next byte unless that is "\n"
    unsigned char line[512];
    DWORD at = 0;
    for (DWORD i = 0; i < count; i++)
    {
        unsigned char c = bytes[i];
        if (held_return && c != '\n')
        {
            line[at++] = '\r';
        }

        held_return = c == '\r';
        if (!held_return)
        {
            line[at++] = c;
        }

        if (at >= sizeof line - 2 || i + 1 == count)
        {
            for (DWORD sent = 0; sent < at;)
            {
                long result = chipsharp_linux_syscall(SYS_WRITE, 2, (long)(line + sent), (long)(at - sent), 0, 0, 0);
                if (result == -EINTR)
                {
                    continue;
                }

                if (result <= 0)
                {
                    if (written != 0)
                    {
                        *written = 0;
                    }

                    return 0;
                }

                sent += (DWORD)result;
            }

            at = 0;
        }
    }

    if (written != 0)
    {
        *written = count;
    }

    return 1;
}

BOOL WriteFile(HANDLE file, const void *buffer, DWORD count, DWORD *written, void *overlapped)
{
    (void)overlapped;
    if (descriptor_of(file) == 2)
    {
        return write_error((const unsigned char *)buffer, count, written);
    }

    long result;
    do
    {
        result = chipsharp_linux_syscall(SYS_WRITE, descriptor_of(file), (long)buffer, (long)count, 0, 0, 0);
    } while (result == -EINTR);

    if (written != 0)
    {
        *written = result > 0 ? (DWORD)result : 0;
    }

    return result >= 0;
}

BOOL ReadFile(HANDLE file, void *buffer, DWORD count, DWORD *read, void *overlapped)
{
    (void)overlapped;
    long result;
    do
    {
        result = chipsharp_linux_syscall(SYS_READ, descriptor_of(file), (long)buffer, (long)count, 0, 0, 0);
    } while (result == -EINTR);

    if (read != 0)
    {
        *read = result > 0 ? (DWORD)result : 0;
    }

    return result >= 0;
}

BOOL CloseHandle(HANDLE handle)
{
    return chipsharp_linux_syscall(SYS_CLOSE, descriptor_of(handle), 0, 0, 0, 0, 0) == 0;
}

// A code point as UTF-8 into text at *at (room for 4 bytes checked by the caller); a surrogate or one past U+10FFFF as
// U+FFFD.
static void put_utf8(char *text, int *at, unsigned int point)
{
    if (point >= 0xD800u && point <= 0xDFFFu || point > 0x10FFFFu)
    {
        point = 0xFFFDu;
    }

    if (point < 0x80u)
    {
        text[(*at)++] = (char)point;
    }
    else if (point < 0x800u)
    {
        text[(*at)++] = (char)(0xC0u | point >> 6);
        text[(*at)++] = (char)(0x80u | (point & 0x3Fu));
    }
    else if (point < 0x10000u)
    {
        text[(*at)++] = (char)(0xE0u | point >> 12);
        text[(*at)++] = (char)(0x80u | (point >> 6 & 0x3Fu));
        text[(*at)++] = (char)(0x80u | (point & 0x3Fu));
    }
    else
    {
        text[(*at)++] = (char)(0xF0u | point >> 18);
        text[(*at)++] = (char)(0x80u | (point >> 12 & 0x3Fu));
        text[(*at)++] = (char)(0x80u | (point >> 6 & 0x3Fu));
        text[(*at)++] = (char)(0x80u | (point & 0x3Fu));
    }
}

HANDLE CreateFileW(const WCHAR *name, DWORD access, DWORD share, void *security, DWORD creation, DWORD flags,
                   HANDLE template_file)
{
    (void)share;
    (void)security;
    (void)flags;
    (void)template_file;
    char path[PATH_BYTES];
    int at = 0;
    for (const WCHAR *c = name; *c != 0; c++)
    {
        if (at > PATH_BYTES - 5)
        {
            return INVALID_HANDLE_VALUE;
        }

        put_utf8(path, &at, (unsigned int)*c);
    }

    path[at] = 0;
    long mode = (access & GENERIC_WRITE) != 0 ? O_WRONLY : O_RDONLY;
    if (creation == CREATE_ALWAYS)
    {
        mode |= O_CREAT | O_TRUNC;
    }

    long descriptor = chipsharp_linux_syscall(SYS_OPENAT, AT_FDCWD, (long)path, mode | O_CLOEXEC, 0666, 0, 0);
    return descriptor < 0 ? INVALID_HANDLE_VALUE : handle_of(descriptor);
}

// The next code point of UTF-8 text at *text, moving it on; a byte that does not start a whole one gives U+FFFD.
static unsigned int next_point(const unsigned char **text)
{
    const unsigned char *c = *text;
    unsigned int first = *c++;
    unsigned int point = first;
    int more = first >= 0xF0u && first <= 0xF4u ? 3 : first >= 0xE0u ? 2 : first >= 0xC2u ? 1 : 0;
    if (first >= 0x80u && more == 0)
    {
        point = 0xFFFDu;
    }
    else if (more > 0)
    {
        point = first & (0x3Fu >> more);
        for (int i = 0; i < more; i++)
        {
            if ((*c & 0xC0u) != 0x80u)
            {
                *text = c;
                return 0xFFFDu;
            }

            point = point << 6 | (*c++ & 0x3Fu);
        }
    }

    *text = c;
    return point;
}

DWORD GetEnvironmentVariableW(const WCHAR *name, WCHAR *buffer, DWORD size)
{
    for (char **entry = chipsharp_linux_environment; entry != 0 && *entry != 0; entry++)
    {
        const unsigned char *text = (const unsigned char *)*entry;
        const WCHAR *n = name;
        while (*n != 0 && (unsigned int)*n < 0x80u && *text == (unsigned char)*n)
        {
            text++;
            n++;
        }

        if (*n != 0 || *text != '=')
        {
            continue;
        }

        text++;
        DWORD needed = 0;
        for (const unsigned char *t = text; *t != 0; needed++)
        {
            next_point(&t);
        }

        if (needed + 1 > size)
        {
            return needed + 1; // the WCHARs the value needs, with its ending 0
        }

        DWORD count = 0;
        while (*text != 0)
        {
            buffer[count++] = (WCHAR)next_point(&text);
        }

        buffer[count] = 0;
        return count;
    }

    return 0;
}

__attribute__((noreturn)) void ExitProcess(unsigned int code)
{
    if (code == DOTNET_UNHANDLED || code == STATUS_STACK_OVERFLOW)
    {
        chipsharp_linux_abort();
    }

    for (;;)
    {
        chipsharp_linux_syscall(SYS_EXIT_GROUP, (long)code, 0, 0, 0, 0, 0);
    }
}
