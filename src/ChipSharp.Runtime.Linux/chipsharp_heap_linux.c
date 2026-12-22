// ChipSharp runtime for Linux x86-64 programs (target "host" on Linux): what the heap (chipsharp_heap.c) needs from Linux,
// the twin of the windows-x64 runtime's chipsharp_heap_windows.c.
//
//   chipsharp_heap_memory         the heap: the target's "heap" bytes (chipsharp_heap_size, which chipsharp_heap_size.c
//                                 holds), taken from Linux once, at the start, with mmap (private, anonymous, with no
//                                 swap reserved for it): Linux gives the pages zeroed, and only when the program first
//                                 touches them, as Windows does
//   chipsharp_scan_stack          stores the registers a function keeps for its caller (rbx, rbp, r12-r15, and rdi and
//                                 rsi as on Windows) on the stack, then scans from there to the top of the stack, where
//                                 the program started (chipsharp_linux_stack_top, from chipsharp_runtime_linux.c)
//   chipsharp_heap_lock, _unlock  nothing to do: a PC program has no interrupt handlers
//   chipsharp_heap_check_thread   nothing to check, for the same reason

typedef __UINTPTR_TYPE__ uintptr_t;

#define SYS_MMAP 9
#define PROT_READ 0x1
#define PROT_WRITE 0x2
#define MAP_PRIVATE 0x02
#define MAP_ANONYMOUS 0x20
#define MAP_NORESERVE 0x4000

long chipsharp_linux_syscall(long number, long a, long b, long c, long d, long e, long f);
__attribute__((noreturn)) void ChipSharp_Runtime_OutOfMemory(void);
extern uintptr_t chipsharp_linux_stack_top;

// In chipsharp_heap_size.c, which the runtime writes for the target.
extern const unsigned long long chipsharp_heap_size;

void chipsharp_heap_memory(char **start, char **end)
{
    long memory = chipsharp_linux_syscall(SYS_MMAP, 0, (long)chipsharp_heap_size, PROT_READ | PROT_WRITE,
                                          MAP_PRIVATE | MAP_ANONYMOUS | MAP_NORESERVE, -1, 0);
    if (memory < 0 && memory > -4096)
    {
        ChipSharp_Runtime_OutOfMemory(); // Linux has not that much memory to give
    }

    *start = (char *)memory;
    *end = (char *)memory + chipsharp_heap_size;
}

void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    uintptr_t registers[8];
    __asm__ volatile(
        "movq %%rbx, 0(%0)\n\t"
        "movq %%rbp, 8(%0)\n\t"
        "movq %%rdi, 16(%0)\n\t"
        "movq %%rsi, 24(%0)\n\t"
        "movq %%r12, 32(%0)\n\t"
        "movq %%r13, 40(%0)\n\t"
        "movq %%r14, 48(%0)\n\t"
        "movq %%r15, 56(%0)"
        :
        : "r"(registers)
        : "memory");
    scan(registers, (uintptr_t *)chipsharp_linux_stack_top);

    // the registers stay in this frame until scan is done: no tail call may pop it first
    __asm__ volatile("" : : "r"(registers) : "memory");
}

unsigned int chipsharp_heap_lock(void)
{
    return 0;
}

void chipsharp_heap_unlock(unsigned int state)
{
    (void)state;
}

void chipsharp_heap_check_thread(void)
{
}
