// ChipSharp runtime for Xtensa chips with the windowed register option: what the heap (chipsharp_heap.c) needs from
// the chip, for a target with a heap (its "heap" capability).
//
//   chipsharp_heap_memory         the heap region of the linker script (__chipsharp_heap_start to _end), the
//                                 target's "heap" bytes between the variables and the stack (or, with "link.heap", a
//                                 RAM of its own). Left out of a build that has xtensa_heap_memory.h, which a chip
//                                 runtime adds when it gives the function itself: the ESP32's for a heap in the board's
//                                 PSRAM (esp32_psram.c), which brings the PSRAM up first and then gives the same region.
//                                 No other build has the header, so their objects are what they were
//   chipsharp_scan_stack          spills the register windows to the stack first (chipsharp_spill_registers,
//                                 xtensa_startup.S: a caller's values live in its window of the register file until
//                                 something spills them, so the stack alone does not have them), then scans from this
//                                 function's stack pointer less 16 (its caller's a0-a3 are there) to the top of the stack
//                                 (__chipsharp_stack_top): the program runs on that one stack, its interrupts' handlers
//                                 too
//   chipsharp_heap_lock, _unlock  the level-1 interrupts masked (PS.INTLEVEL raised to XCHAL_EXCM_LEVEL, 3), and back as
//                                 they were: around the compare and store of an event's add and remove
//                                 (Interlocked.CompareExchange, see DelegateFunctions), so that no handler stores the
//                                 field in between. The collector itself runs with interrupts on (see chipsharp_heap.c)
//   chipsharp_heap_check_thread   stops the program when it runs in an interrupt's handler (chipsharp_in_interrupt, which
//                                 the level-1 interrupt dispatch counts, xtensa_dispatch.c): a handler may come in the
//                                 middle of an allocation or a collection, so it never uses the heap
//
// The failures (ChipSharp_Runtime_OutOfMemory, _Overflow and _HeapInInterrupt) stop at the failure stop
// (xtensa_failures.c), after the chip runtime says what happened on its console.

typedef __UINTPTR_TYPE__ uintptr_t;

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];
extern uintptr_t __chipsharp_stack_top[];

// xtensa_dispatch.c: how many interrupt handlers are running (0 or 1: they do not nest)
extern volatile unsigned int chipsharp_in_interrupt;

// xtensa_startup.S
void chipsharp_spill_registers(void);

__attribute__((noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void);

#if !__has_include("xtensa_heap_memory.h")
void chipsharp_heap_memory(char **start, char **end)
{
    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}
#endif

__attribute__((noinline)) void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    chipsharp_spill_registers();
    uintptr_t *sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp) : : "memory");
    scan(sp - 4, __chipsharp_stack_top);
}

unsigned int chipsharp_heap_lock(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 3" : "=r"(ps) : : "memory");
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
