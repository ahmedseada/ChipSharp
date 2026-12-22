// ChipSharp runtime for Linux x86-64 programs (target "host" on Linux, runtime "linux-x64"): the twin of the windows-x64
// runtime's chipsharp_runtime.c.
//
// Freestanding: no headers and no C library. The program talks to Linux through its system calls (the syscall
// instruction, below), and is linked static, with no dynamic loader.
//
//   chipsharp_start                      the program's entry point (the target's "link.entry"): keeps where the
//                                        environment and the top of the stack are, makes a stack overflow end the
//                                        program as .NET ends it, runs chipsharp_entry, exits with its result
//   chipsharp_console_write              where Console.Write and Console.WriteLine write: standard output (the text
//                                        they write comes from chipsharp_console.c, with lines that end with "\r\n" as
//                                        on Windows: the same program prints the same bytes on both)
//   ChipSharp_Runtime_Interrupts...      nothing to do, as a PC program has no interrupts of its own
//   chipsharp_linux_syscall              a system call, for this runtime's other files
//   chipsharp_linux_environment          the environment's "NAME=value" texts, for chipsharp_win32_linux.c and the clock
//   chipsharp_linux_stack_top            the top of the stack, where the heap's collector stops scanning
//
// A stack overflow: Linux keeps a gap below the stack that no mapping may take (a megabyte at least), and a function
// that reaches it gets the signal SIGSEGV there. Its handler runs on a stack of its own (sigaltstack), sees that the
// address is the stack's, writes what .NET writes on standard error, "Stack overflow.", and ends the program as .NET does
// on Linux: by the signal SIGABRT (a shell shows exit code 134). A SIGSEGV elsewhere ends the program as it would with
// no handler. SIGPIPE is ignored, as .NET ignores it: output to a pipe that is closed is dropped, as on Windows.

typedef __UINTPTR_TYPE__ uintptr_t;

#define SYS_READ 0
#define SYS_WRITE 1
#define SYS_FSTAT 5
#define SYS_POLL 7
#define SYS_RT_SIGACTION 13
#define SYS_RT_SIGPROCMASK 14
#define SYS_IOCTL 16
#define SYS_GETPID 39
#define SYS_KILL 62
#define SYS_GETRLIMIT 97
#define SYS_SIGALTSTACK 131
#define SYS_EXIT_GROUP 231

#define EINTR 4
#define SIGABRT 6
#define SIGSEGV 11
#define SIGPIPE 13
#define SA_SIGINFO 0x4ul
#define SA_RESTORER 0x04000000ul
#define SA_ONSTACK 0x08000000ul
#define SIG_UNBLOCK 1
#define RLIMIT_STACK 3

// The stack the handler of a stack overflow runs on: enough to write the message and end the program.
#define SIGNAL_STACK_SIZE 65536u

// How far below the stack's limit an address is still the stack's: Linux's gap below it (256 pages) and some more.
#define STACK_GAP (2ul << 20)

// The kernel's sigaction (not the C library's): the handler, its flags, what returns from it, the signals it blocks.
typedef struct
{
    void *handler;
    unsigned long flags;
    void (*restorer)(void);
    unsigned long mask;
} kernel_sigaction;

typedef struct
{
    void *sp;
    int flags;
    unsigned long size;
} signal_stack;

// Written by the code generator: calls the program's Main and returns its result (0 for a void Main).
int chipsharp_entry(void);

char **chipsharp_linux_environment;
uintptr_t chipsharp_linux_stack_top;

static char signal_stack_memory[SIGNAL_STACK_SIZE] __attribute__((aligned(16)));
static unsigned long stack_reach; // the stack's limit, from its top: RLIMIT_STACK and the gap below it

long chipsharp_linux_syscall(long number, long a, long b, long c, long d, long e, long f)
{
    long result;
    register long r10 __asm__("r10") = d;
    register long r8 __asm__("r8") = e;
    register long r9 __asm__("r9") = f;
    __asm__ volatile("syscall"
                     : "=a"(result)
                     : "a"(number), "D"(a), "S"(b), "d"(c), "r"(r10), "r"(r8), "r"(r9)
                     : "rcx", "r11", "memory");
    return result;
}

#define SYSCALL3(n, a, b, c) chipsharp_linux_syscall((n), (long)(a), (long)(b), (long)(c), 0, 0, 0)

// The entry point: the kernel starts the program here with the stack holding argc, argv, 0, the environment, 0, ...
__asm__(".text\n"
        ".globl chipsharp_start\n"
        ".type chipsharp_start, @function\n"
        "chipsharp_start:\n"
        "    xorl %ebp, %ebp\n"
        "    movq %rsp, %rdi\n"
        "    andq $-16, %rsp\n"
        "    callq chipsharp_linux_main\n"
        "    hlt\n"
        // what a signal handler returns through: the system call rt_sigreturn
        ".type chipsharp_linux_restorer, @function\n"
        "chipsharp_linux_restorer:\n"
        "    movq $15, %rax\n"
        "    syscall\n"
        "    hlt\n");

void chipsharp_linux_restorer(void);

// The program ends as .NET's ends on Linux after a stack overflow or an unhandled exception: by the signal SIGABRT.
__attribute__((noreturn)) void chipsharp_linux_abort(void)
{
    kernel_sigaction plain = {0, SA_RESTORER, chipsharp_linux_restorer, 0};
    unsigned long abort_signal = 1ul << (SIGABRT - 1);
    chipsharp_linux_syscall(SYS_RT_SIGACTION, SIGABRT, (long)&plain, 0, 8, 0, 0);
    chipsharp_linux_syscall(SYS_RT_SIGPROCMASK, SIG_UNBLOCK, (long)&abort_signal, 0, 8, 0, 0);
    chipsharp_linux_syscall(SYS_KILL, chipsharp_linux_syscall(SYS_GETPID, 0, 0, 0, 0, 0, 0), SIGABRT, 0, 0, 0, 0);
    for (;;)
    {
        chipsharp_linux_syscall(SYS_EXIT_GROUP, 128 + SIGABRT, 0, 0, 0, 0, 0);
    }
}

// Writes bytes to a file descriptor, as many as can be written: a write that fails (a closed pipe) drops the rest.
void chipsharp_linux_write(int descriptor, const char *bytes, unsigned long count)
{
    while (count > 0)
    {
        long written = SYSCALL3(SYS_WRITE, descriptor, bytes, count);
        if (written == -EINTR)
        {
            continue;
        }

        if (written <= 0)
        {
            return;
        }

        bytes += written;
        count -= (unsigned long)written;
    }
}

// A stack overflow ends the program as .NET ends it: "Stack overflow." on standard error, and SIGABRT. The handler below
// calls it, and so does the VM (src/ChipSharp.Runtime.Vm) when its own stack is full.
__attribute__((noreturn)) void chipsharp_stack_overflow(void)
{
    static const char message[] = "Stack overflow.\r\n";
    chipsharp_linux_write(2, message, sizeof message - 1);
    chipsharp_linux_abort();
}

// SIGSEGV: at an address of the stack's (its limit's gap), a stack overflow; anywhere else, the end it would have had.
static void on_fault(int signal, void *info, void *context)
{
    (void)context;
    uintptr_t address = *(uintptr_t *)((char *)info + 16); // siginfo_t's si_addr
    if (address < chipsharp_linux_stack_top && chipsharp_linux_stack_top - address <= stack_reach)
    {
        chipsharp_stack_overflow();
    }

    kernel_sigaction plain = {0, SA_RESTORER, chipsharp_linux_restorer, 0};
    chipsharp_linux_syscall(SYS_RT_SIGACTION, signal, (long)&plain, 0, 8, 0, 0); // the instruction runs again, and ends it
}

__attribute__((noreturn, used)) void chipsharp_linux_main(long *stack)
{
    long count = stack[0];
    chipsharp_linux_environment = (char **)(stack + 1 + count + 1);
    chipsharp_linux_stack_top = (uintptr_t)stack;

    unsigned long limit[2] = {0, 0};
    unsigned long allowed = SYSCALL3(SYS_GETRLIMIT, RLIMIT_STACK, limit, 0) == 0 && limit[0] < (1ul << 40)
        ? limit[0]
        : 8ul << 20;
    stack_reach = allowed + STACK_GAP;

    signal_stack alternate = {signal_stack_memory, 0, SIGNAL_STACK_SIZE};
    chipsharp_linux_syscall(SYS_SIGALTSTACK, (long)&alternate, 0, 0, 0, 0, 0);
    kernel_sigaction fault = {(void *)on_fault, SA_SIGINFO | SA_ONSTACK | SA_RESTORER, chipsharp_linux_restorer, 0};
    chipsharp_linux_syscall(SYS_RT_SIGACTION, SIGSEGV, (long)&fault, 0, 8, 0, 0);
    kernel_sigaction ignore = {(void *)1, SA_RESTORER, chipsharp_linux_restorer, 0}; // SIG_IGN
    chipsharp_linux_syscall(SYS_RT_SIGACTION, SIGPIPE, (long)&ignore, 0, 8, 0, 0);

    int result = chipsharp_entry();
    for (;;)
    {
        chipsharp_linux_syscall(SYS_EXIT_GROUP, result, 0, 0, 0, 0, 0);
    }
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal.
void chipsharp_console_write(const char *bytes, unsigned int count)
{
    chipsharp_linux_write(1, bytes, count);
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
// As on Windows (chipsharp_runtime.c): only the build of a program that uses it has this part; the port is standard
// output and standard input, byte for byte.
//
//   ChipSharp_Runtime_ConsolePortRead       what standard input has, at most count bytes; never waits: from a pipe (or a
//                                           socket), what FIONREAD says is there; from a file, the next bytes (none at
//                                           its end); a terminal's keys are not read (nothing arrives), as a console
//                                           window's are not on Windows
//   the others                              as on Windows

#if __has_include("chipsharp_console_port.h")
#define FIONREAD 0x541B
#define POLLIN 0x1
#define POLLERR 0x8
#define POLLHUP 0x10
#define S_IFMT 0170000u
#define S_IFIFO 0010000u
#define S_IFREG 0100000u
#define S_IFSOCK 0140000u

#define RECEIVE_SIZE 4096u

typedef struct
{
    int fd;
    short events;
    short revents;
} poll_entry;

static unsigned char received[RECEIVE_SIZE];
static unsigned int received_at;    // the next byte to read
static unsigned int received_count; // bytes from received_at on that wait
static int input_ended;             // standard input is at its end (or broken): nothing more comes

// When nothing waits: what standard input has now, without waiting for more.
static void take_in(void)
{
    if (received_count != 0 || input_ended)
    {
        return;
    }

    unsigned char status[144] __attribute__((aligned(8))); // struct stat; st_mode at 24
    if (SYSCALL3(SYS_FSTAT, 0, status, 0) != 0)
    {
        return; // no input
    }

    unsigned int kind = *(unsigned int *)(status + 24) & S_IFMT;
    unsigned long wanted = RECEIVE_SIZE;
    if (kind == S_IFIFO || kind == S_IFSOCK)
    {
        int available = 0;
        if (SYSCALL3(SYS_IOCTL, 0, FIONREAD, &available) != 0)
        {
            input_ended = 1;
            return;
        }

        if (available <= 0)
        {
            // nothing there: and none to come, when the writer has closed its end
            poll_entry entry = {0, POLLIN, 0};
            if (SYSCALL3(SYS_POLL, &entry, 1, 0) > 0 && (entry.revents & (POLLHUP | POLLERR)) != 0)
            {
                input_ended = 1;
            }

            return;
        }

        wanted = (unsigned long)available < wanted ? (unsigned long)available : wanted;
    }
    else if (kind != S_IFREG)
    {
        return; // a terminal, or no input: nothing is read
    }

    long got = SYSCALL3(SYS_READ, 0, received, wanted);
    if (got == -EINTR)
    {
        return;
    }

    if (got <= 0)
    {
        input_ended = kind == S_IFREG || got < 0;
        return;
    }

    received_at = 0;
    received_count = (unsigned int)got;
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
