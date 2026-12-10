// ChipSharp runtime for ARMv7-M chips: what the heap (chipsharp_heap.c) needs from the chip.
//
//   chipsharp_heap_memory         the heap region of the linker script (__chipsharp_heap_start to _end), the
//                                 target's "heap" bytes between the variables and the stack (or, with "link.heap", in
//                                 a RAM of its own). Left out of a build that has armv7m_heap_memory.h, which a chip
//                                 runtime adds when it gives the function itself: the RP2350's for a heap in the board's
//                                 PSRAM (rp2350_psram.c), which brings the PSRAM up first and then gives the same region.
//                                 No other build has the header, so their objects are what they were
//   chipsharp_scan_stack          stores the callee-saved registers (r4-r11) on the stack, then scans from there to the
//                                 top of the stack (__chipsharp_stack_top): the program runs on the main stack. An FPU's
//                                 s16-s31 hold floats, never a reference
//   chipsharp_heap_lock, _unlock  the runtime's interrupts masked (BASEPRI, armv7m.h), and back as they were: around the
//                                 compare and store of an event's add and remove (Interlocked.CompareExchange, see
//                                 DelegateFunctions), so that no handler stores the field in between. The collector
//                                 itself runs with interrupts on (see chipsharp_heap.c)
//   chipsharp_heap_check_thread   stops the program when it runs in an interrupt handler (IPSR is not 0): a handler
//                                 may come in the middle of an allocation or a collection, so it never uses the heap
//
// The failures (ChipSharp_Runtime_OutOfMemory, _Overflow and _HeapInInterrupt) stop at a breakpoint
// (armv6m_failures.c), after the chip runtime says what happened on its console.

#include "armv7m.h"

typedef __UINTPTR_TYPE__ uintptr_t;

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];
extern uintptr_t __chipsharp_stack_top[];

__attribute__((noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void);

#if !__has_include("armv7m_heap_memory.h")
void chipsharp_heap_memory(char **start, char **end)
{
    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}
#endif

void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    uintptr_t registers[8];
    // through r12, which is none of the registers stored
    __asm__ volatile("mov r12, %0\n\tstmia r12, {r4-r11}" : : "r"(registers) : "r12", "memory");
    scan(registers, __chipsharp_stack_top);

    // the registers stay in this frame until scan is done: no tail call may pop it first
    __asm__ volatile("" : : "r"(registers) : "memory");
}

unsigned int chipsharp_heap_lock(void)
{
    return armv7m_mask();
}

void chipsharp_heap_unlock(unsigned int state)
{
    armv7m_unmask(state);
}

void chipsharp_heap_check_thread(void)
{
    unsigned int ipsr;
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    if ((ipsr & 0x1ffu) != 0)
    {
        ChipSharp_Runtime_HeapInInterrupt();
    }
}
