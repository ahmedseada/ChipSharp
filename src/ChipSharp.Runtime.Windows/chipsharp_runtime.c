// ChipSharp runtime for Windows x64 programs (target "host").
//
// Freestanding: no headers and no C runtime. The program talks to Windows through a few kernel32 functions; the
// toolchain makes their import library from the target's "link.imports".
//
//   chipsharp_start                      the program's entry point: makes a stack overflow end the program as .NET
//                                        ends it, runs chipsharp_entry, exits with its result
//   chipsharp_console_write              where Console.Write and Console.WriteLine write: standard output (the
//                                        text they write, with lines that end with "\r\n" like .NET's on Windows,
//                                        comes from chipsharp_console.c)
//   ChipSharp_Runtime_Interrupts...      ChipSharp.Hardware.Interrupts.Off and Restore: nothing to do, as a PC program
//                                        has no interrupts of its own (Off returns 0), so a driver that turns them off
//                                        around a slot builds here too; the PC has no pins (Pin is a chip's)
// memcpy, memmove and memset (which LLVM calls to copy and clear large structs and arrays) are in chipsharp_memory.c.
//
// A stack overflow: the program's stack ends in Windows' guard page, which Windows turns into the exception
// STATUS_STACK_OVERFLOW when a function reaches it (LLVM probes a frame larger than a page page by page, with
// __chkstk). A vectored exception handler sees it first, on the stack Windows keeps for it (SetThreadStackGuarantee),
// writes what .NET writes on standard error, "Stack overflow.", and ends the program with that exception's code as its
// exit code, as .NET does (0xC00000FD; .NET also lists the methods that were running).

typedef void *HANDLE;
typedef unsigned long DWORD;
typedef int BOOL;
typedef long LONG;

#define STD_OUTPUT_HANDLE ((DWORD)-11)
#define STD_ERROR_HANDLE ((DWORD)-12)
#define STATUS_STACK_OVERFLOW 0xC00000FDu
#define EXCEPTION_CONTINUE_SEARCH 0

// The stack Windows keeps for the handler of a stack overflow: enough to write the message and exit.
#define STACK_GUARANTEE 16384u

typedef struct
{
    DWORD ExceptionCode;
    DWORD ExceptionFlags;
    void *ExceptionRecord;
    void *ExceptionAddress;
    DWORD NumberParameters;
    unsigned long long ExceptionInformation[15];
} EXCEPTION_RECORD;

typedef struct
{
    EXCEPTION_RECORD *ExceptionRecord;
    void *ContextRecord;
} EXCEPTION_POINTERS;

__declspec(dllimport) HANDLE __stdcall GetStdHandle(DWORD nStdHandle);
__declspec(dllimport) BOOL __stdcall WriteFile(HANDLE hFile, const void *lpBuffer, DWORD nNumberOfBytesToWrite,
                                               DWORD *lpNumberOfBytesWritten, void *lpOverlapped);
__declspec(dllimport) __declspec(noreturn) void __stdcall ExitProcess(unsigned int uExitCode);
__declspec(dllimport) void *__stdcall AddVectoredExceptionHandler(DWORD First,
                                                                  LONG(__stdcall *Handler)(EXCEPTION_POINTERS *));
__declspec(dllimport) BOOL __stdcall SetThreadStackGuarantee(DWORD *StackSizeInBytes);

// Written by the code generator: calls the program's Main and returns its result (0 for a void Main).
int chipsharp_entry(void);

// The linker looks for this symbol when a program uses floating point; nothing reads it.
int _fltused = 0;

// A stack overflow ends the program as .NET ends it: "Stack overflow." on standard error, and that exception's code.
// The guard page's handler below calls it, and so does the VM (src/ChipSharp.Runtime.Vm) when its own stack is full.
__declspec(noreturn) void chipsharp_stack_overflow(void)
{
    static const char message[] = "Stack overflow.\r\n";
    DWORD written = 0;
    WriteFile(GetStdHandle(STD_ERROR_HANDLE), message, (DWORD)(sizeof message - 1), &written, 0);
    ExitProcess(STATUS_STACK_OVERFLOW);
}

// The first to see every exception: a stack overflow ends the program as .NET ends it; any other goes on as before.
static LONG __stdcall on_exception(EXCEPTION_POINTERS *exception)
{
    if (exception->ExceptionRecord->ExceptionCode == STATUS_STACK_OVERFLOW)
    {
        chipsharp_stack_overflow();
    }

    return EXCEPTION_CONTINUE_SEARCH;
}

__declspec(noreturn) void chipsharp_start(void)
{
    DWORD guarantee = STACK_GUARANTEE;
    SetThreadStackGuarantee(&guarantee);
    AddVectoredExceptionHandler(1, on_exception);
    ExitProcess((unsigned int)chipsharp_entry());
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal,
// whatever the console's code page.
void chipsharp_console_write(const char *bytes, unsigned int count)
{
    HANDLE output = GetStdHandle(STD_OUTPUT_HANDLE);
    while (count > 0)
    {
        DWORD written = 0;
        if (!WriteFile(output, bytes, count, &written, 0) || written == 0)
        {
            return; // nowhere to write (no console, closed pipe): the rest of the line is dropped
        }

        bytes += written;
        count -= written;
    }
}

// Interrupts.Off and Restore: a PC program has no interrupts of its own to turn off.
int ChipSharp_Runtime_InterruptsOff(void)
{
    return 0;
}

void ChipSharp_Runtime_InterruptsRestore(int state)
{
    (void)state;
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// standard output and standard input, byte for byte, as another program on the PC talks to it through a pipe (or a file
// of input).
//
// The runtime's own text never goes to standard output on the PC: a failure's message goes to standard error
// (chipsharp_failures.c), so a program that owns the port gets only its own bytes there as it is.
//
//   ChipSharp_Runtime_ConsolePortOpen       nothing to set up
//   ChipSharp_Runtime_ConsolePortWrite      the bytes to standard output (this file's chipsharp_console_write,
//                                           which WriteFile's them as they are: no C runtime turns "\n" into "\r\n")
//   ChipSharp_Runtime_ConsolePortRead       what standard input has, at most count bytes; never waits: from a pipe, what
//                                           PeekNamedPipe says is there; from a file, the next bytes (none at its end);
//                                           a console window's keys are not read (nothing arrives)
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes have been taken from standard input and wait (up to
//                                           RECEIVE_SIZE)
//   ChipSharp_Runtime_ConsolePortFlush      nothing to wait for: Windows has the bytes when WriteFile returns
//   ChipSharp_Runtime_ConsolePortConnected  1

#if __has_include("chipsharp_console_port.h")
#define STD_INPUT_HANDLE ((DWORD)-10)
#define FILE_TYPE_DISK 1u
#define FILE_TYPE_PIPE 3u

#define RECEIVE_SIZE 4096u

__declspec(dllimport) DWORD __stdcall GetFileType(HANDLE hFile);
__declspec(dllimport) BOOL __stdcall PeekNamedPipe(HANDLE hNamedPipe, void *lpBuffer, DWORD nBufferSize,
                                                   DWORD *lpBytesRead, DWORD *lpTotalBytesAvail,
                                                   DWORD *lpBytesLeftThisMessage);
__declspec(dllimport) BOOL __stdcall ReadFile(HANDLE hFile, void *lpBuffer, DWORD nNumberOfBytesToRead,
                                              DWORD *lpNumberOfBytesRead, void *lpOverlapped);

static unsigned char received[RECEIVE_SIZE];
static DWORD received_at;    // the next byte to read
static DWORD received_count; // bytes from received_at on that wait
static int input_ended;      // standard input is at its end (or broken): nothing more comes

// When nothing waits: what standard input has now, without waiting for more.
static void take_in(void)
{
    if (received_count != 0 || input_ended)
    {
        return;
    }

    HANDLE input = GetStdHandle(STD_INPUT_HANDLE);
    DWORD type = GetFileType(input);
    DWORD wanted = RECEIVE_SIZE;
    if (type == FILE_TYPE_PIPE)
    {
        DWORD available = 0;
        if (!PeekNamedPipe(input, 0, 0, 0, &available, 0))
        {
            input_ended = 1; // the writer has closed its end
            return;
        }

        if (available == 0)
        {
            return;
        }

        wanted = available < wanted ? available : wanted;
    }
    else if (type != FILE_TYPE_DISK)
    {
        return; // a console window, or no input: nothing is read
    }

    DWORD got = 0;
    if (!ReadFile(input, received, wanted, &got, 0) || got == 0)
    {
        input_ended = type == FILE_TYPE_DISK;
        return;
    }

    received_at = 0;
    received_count = got;
}

void ChipSharp_Runtime_ConsolePortOpen(void)
{
}

void ChipSharp_Runtime_ConsolePortWrite(const unsigned char *data, int count)
{
    if (count > 0)
    {
        chipsharp_console_write((const char *)data, (unsigned int)count);
    }
}

int ChipSharp_Runtime_ConsolePortRead(unsigned char *data, int count)
{
    int moved = 0;
    while (moved < count)
    {
        take_in();
        if (received_count == 0)
        {
            break;
        }

        data[moved++] = received[received_at++];
        received_count--;
    }

    return moved;
}

int ChipSharp_Runtime_ConsolePortAvailable(void)
{
    take_in();
    return (int)received_count;
}

void ChipSharp_Runtime_ConsolePortFlush(void)
{
}

int ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
