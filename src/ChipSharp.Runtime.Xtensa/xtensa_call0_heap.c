// ChipSharp runtime for Xtensa chips without the windowed register option (the call0 ABI): what the heap
// (chipsharp_heap.c) needs from the chip, for a target with a heap (its "heap" capability).
//
//   chipsharp_heap_memory         the heap region of the linker script (__chipsharp_heap_start to _end), the target's
//                                 "heap" bytes between the variables and the stack
//   chipsharp_scan_stack          stores a0 and a12-a15 in its own frame first, then scans from its stack pointer to the
//                                 top of the stack (__chipsharp_stack_top). With the call0 ABI a caller's values are on the
//                                 stack or in a12-a15, which a callee keeps (saving them on the stack only when it uses
//                                 them, "CALL0 Register Usage" in the Xtensa ISA Reference Manual): so a pointer that only
//                                 a caller's a12-a15 hold is in this frame's copy, and every other is on the stack. a0 is
//                                 an address of code, stored with them for a debugger's sake. The program runs on that
//                                 one stack, its interrupts' handlers too
//   chipsharp_heap_lock, _unlock  the level-1 interrupts masked (PS.INTLEVEL raised to XCHAL_EXCM_LEVEL, 1 on the LX106:
//                                 every interrupt the runtime uses), and back as they were: around the compare and store
//                                 of an event's add and remove (Interlocked.CompareExchange, see DelegateFunctions), so
//                                 that no handler stores the field in between. The collector itself runs with interrupts
//                                 on (see chipsharp_heap.c)
//   chipsharp_heap_check_thread   stops the program when it runs in an interrupt's handler (chipsharp_in_interrupt, which
//                                 the level-1 interrupt dispatch counts, xtensa_dispatch.c): a handler may come in the
//                                 middle of an allocation or a collection, so it never uses the heap
//
// The failures (ChipSharp_Runtime_OutOfMemory, _Overflow and _HeapInInterrupt) stop at the failure stop
// (xtensa_call0_failures.c), after the chip runtime says what happened on its console.

typedef __UINTPTR_TYPE__ uintptr_t;

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];
extern uintptr_t __chipsharp_stack_top[];

// xtensa_dispatch.c: how many interrupt handlers are running (0 or 1: they do not nest)
extern volatile unsigned int chipsharp_in_interrupt;

__attribute__((noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void);

void chipsharp_heap_memory(char **start, char **end)
{
    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}

__attribute__((noinline)) void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    volatile uintptr_t registers[5];
    __asm__ volatile(
        "s32i a0, %0, 0\n\t"
        "s32i a12, %0, 4\n\t"
        "s32i a13, %0, 8\n\t"
        "s32i a14, %0, 12\n\t"
        "s32i a15, %0, 16"
        : : "r"(registers) : "memory");
    uintptr_t *sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp) : : "memory");
    scan(sp, __chipsharp_stack_top);
    (void)registers[0];
}

unsigned int chipsharp_heap_lock(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 1" : "=r"(ps) : : "memory");
    return ps;
}

void chipsharp_heap_unlock(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}

void chipsharp_heap_check_thread(void)
{
    if (chipsharp_in_interrupt != 0)
    {
        ChipSharp_Runtime_HeapInInterrupt();
    }
}
