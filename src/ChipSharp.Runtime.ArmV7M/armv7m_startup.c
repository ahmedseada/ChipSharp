// ChipSharp runtime for ARMv7-M chips (Cortex-M3, M4, M7; ARMv8-M Mainline's M33): start-up and the stops.
//
// Freestanding: no C library, and no header but ChipSharp's hardware contract and the base's armv7m.h. Any chip of the
// architecture can use this file; what one chip needs on top (its clock, its peripherals taken out of reset) goes in
// chipsharp_chip_init, which the chip's runtime defines. The facts are the ARMv7-M Architecture Reference Manual's (ARM
// DDI 0403E.e, "ARMv7-M ARM").
//
//   chipsharp_reset       the reset handler (vector 1): on a chip with an FPU (the code is built for one: __ARM_FP), turns
//                         it on first, CPACR's CP10 and CP11 (B3.2.20), with DSB and ISB, before any instruction of it
//                         can run; then chipsharp_start. In assembly: nothing compiled may come before
//   chipsharp_start       copies .data from flash to RAM, zeroes .bss, points VTOR at the vector table (B3.2.5: the core
//                         found it through the chip's boot alias, which a chip that boots from elsewhere has not),
//                         gives every interrupt and SysTick, PendSV and SVCall the lowest priority (armv7m.h), runs
//                         chipsharp_chip_init and the program (chipsharp_entry), then chipsharp_halt. Under a resident
//                         supervisor that forwards the interrupts and answers the SVCs (Nordic's MBR and SoftDevice: the
//                         nRF52840's build for a program that uses Ble), armv7m_config.h says so: VTOR stays where the
//                         reset left it, the supervisor's table (CHIPSHARP_ARMV7M_VECTORS_FORWARDED), and SVCall gets the
//                         supervisor's priority level (CHIPSHARP_ARMV7M_SVCALL_PRIORITY)
//   chipsharp_exit_code   what chipsharp_entry returned, for a debugger to read
//   chipsharp_halt        the contract's stop of a program that has ended: chipsharp_before_halt (weak, empty unless the
//                         chip's runtime has one), then every interrupt off (PRIMASK, the NVIC's enables and pending
//                         bits, SysTick), and WFI forever: the chip sleeps with nothing left to wake it, as the contract's
//                         end is on every chip (the program's events end with it)
//   ChipSharp_Runtime_LocalUtcOffset  the offset of local time from UTC that a date's z and K formats write: 0, a chip
//                         has no time zones (ChipSharp.Library's Runtime.LocalUtcOffset)
//
// The linker script the toolchain writes defines the __chipsharp_* symbols this file uses.

#include "armv7m.h"

int chipsharp_entry(void);

extern unsigned int __chipsharp_data_start[];
extern unsigned int __chipsharp_data_end[];
extern unsigned int __chipsharp_data_load[];
extern unsigned int __chipsharp_bss_start[];
extern unsigned int __chipsharp_bss_end[];

// The vector table (armv7m_vectors.c, written for the target by the runtime)
extern void (*const chipsharp_vectors[])(void);

volatile int chipsharp_exit_code;

// A chip keeps no time zone: its local time is UTC, an offset of 0 ticks.
__attribute__((weak)) long long ChipSharp_Runtime_LocalUtcOffset(void)
{
    return 0;
}

// The chip's own set-up, before the program runs. A chip runtime replaces this empty one.
__attribute__((weak)) void chipsharp_chip_init(void)
{
}

// What the chip's runtime does before the program stops. A chip runtime replaces this empty one.
__attribute__((weak)) void chipsharp_before_halt(void)
{
}

// SysTick, PendSV and SVCall are exceptions 15, 14 and 11, their priorities SHPR's bytes 11, 10 and 7 (B3.2.10-12).
#define SHPR_SVCALL 7u
#define SHPR_PENDSV 10u
#define SHPR_SYSTICK 11u

// The NVIC's registers of a bit an interrupt: one word for each 32
#define NVIC_WORDS ((CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u)

__attribute__((noreturn)) void chipsharp_halt(void)
{
    chipsharp_before_halt();
    __asm__ volatile("cpsid i" : : : "memory");
    ARMV7M_SYST_CSR = 0;
    for (u32 word = 0; word < NVIC_WORDS; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
        ARMV7M_NVIC_ICPR[word] = 0xffffffffu;
    }

    ARMV7M_ICSR = ARMV7M_ICSR_PENDSTCLR;
    for (;;)
    {
        __asm__ volatile("dsb\n\twfi" : : : "memory");
    }
}

__attribute__((noreturn, used)) void chipsharp_start(void)
{
    // word by word: the linker script aligns both sections to 4 bytes
    unsigned int *source = __chipsharp_data_load;
    for (unsigned int *target = __chipsharp_data_start; target < __chipsharp_data_end; target++)
    {
        *target = *source++;
    }

    for (unsigned int *target = __chipsharp_bss_start; target < __chipsharp_bss_end; target++)
    {
        *target = 0;
    }

#if !defined(CHIPSHARP_ARMV7M_VECTORS_FORWARDED)
    ARMV7M_VTOR = (u32)(__UINTPTR_TYPE__)chipsharp_vectors;
#endif
    for (u32 irq = 0; irq < CHIPSHARP_ARMV7M_VECTORS; irq++)
    {
        ARMV7M_NVIC_IPR[irq] = (u8)ARMV7M_EVENT_PRIORITY;
    }

#if defined(CHIPSHARP_ARMV7M_SVCALL_PRIORITY)
    ARMV7M_SHPR[SHPR_SVCALL] = (u8)((CHIPSHARP_ARMV7M_SVCALL_PRIORITY << (8u - CHIPSHARP_ARMV7M_PRIORITY_BITS)) & 0xffu);
#else
    ARMV7M_SHPR[SHPR_SVCALL] = (u8)ARMV7M_EVENT_PRIORITY;
#endif
    ARMV7M_SHPR[SHPR_PENDSV] = (u8)ARMV7M_EVENT_PRIORITY;
    ARMV7M_SHPR[SHPR_SYSTICK] = (u8)ARMV7M_EVENT_PRIORITY;
    __asm__ volatile("dsb\n\tisb" : : : "memory");

    chipsharp_chip_init();
    chipsharp_exit_code = chipsharp_entry();
    chipsharp_halt();
}

// The reset handler: the FPU on (when the code is built for one) before anything else, then the start in C. CPACR is
// 0xE000ED88: movw and movt make the address, so that no literal pool is needed.
__attribute__((naked, noreturn)) void chipsharp_reset(void)
{
    __asm__ volatile(
#if defined(__ARM_FP)
        "movw r0, #0xed88\n\t"
        "movt r0, #0xe000\n\t"
        "ldr r1, [r0]\n\t"
        "orr r1, r1, #0xf00000\n\t"
        "str r1, [r0]\n\t"
        "dsb\n\t"
        "isb\n\t"
#endif
        "b chipsharp_start");
}
