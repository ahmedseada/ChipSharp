// ChipSharp runtime for ARMv7-M chips (Cortex-M3, M4, M7; and ARMv8-M Mainline's M33): what the base's C files and a
// chip runtime's share. The core's own registers are the architecture's, the same on every chip of it, so they are
// here and not in a chip's SVD (which mostly leaves them out): the System Control Block, SysTick and the NVIC, from
// the ARMv7-M Architecture Reference Manual (ARM DDI 0403E.e, "ARMv7-M ARM"), named where each is used. What differs
// from one chip to another, the base reads from armv7m_config.h, which the runtime writes from the target's files:
// the chip's interrupts ("vectors") and its NVIC's bits of priority ("nvicPriorityBits").
//
// Interrupts. Every interrupt ChipSharp turns on, the chip's peripherals' and SysTick, has one priority, the lowest the
// chip's NVIC has (ARMV7M_EVENT_PRIORITY), so that no handler preempts another: as on every chip of ChipSharp, a handler
// runs to its end. The runtime's critical sections and Interrupts.Off mask that priority with BASEPRI (B1.4.3:
// armv7m_mask raises it, armv7m_unmask puts it back), which leaves the faults, NMI and any interrupt a chip runtime gives
// a higher priority alone. A wait for an interrupt (armv7m_sleep) uses PRIMASK, as WFI wakes for an interrupt PRIMASK
// holds back but not for one BASEPRI masks (B1.5.19).
//
// Time. armv7m_systick.c counts the microseconds since start-up on SysTick (B3.3); the chip runtime gives it the core's
// clock and the alarm: a compare that comes at a given microsecond (chipsharp_alarm_set, a timer of the chip's), whose
// interrupt calls armv7m_alarm. armv7m_time.c has the rest on top of those two: the delays, the clock (DateTime.Now,
// Stopwatch), the timer event and Interrupts.Off.

#ifndef ARMV7M_H
#define ARMV7M_H

#include "chipsharp_hardware.h"
#include "armv7m_config.h"

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;
typedef unsigned long long u64;

#define ARMV7M_REG(address) (*(volatile u32 *)(address))

// ---- The System Control Block (B3.2.2, Table B3-4) ---------------------------------------------------------------

#define ARMV7M_ICSR ARMV7M_REG(0xE000ED04u)         // Interrupt Control and State (B3.2.4)
#define ARMV7M_ICSR_PENDSTSET (1u << 26)            //   SysTick is pending (read), make it pending (write)
#define ARMV7M_ICSR_PENDSTCLR (1u << 25)            //   SysTick no longer pending (write)
#define ARMV7M_VTOR ARMV7M_REG(0xE000ED08u)         // Vector Table Offset (B3.2.5)
#define ARMV7M_SHPR ((volatile u8 *)0xE000ED18u)    // System Handler Priority 1-3, a byte for exceptions 4-15 (B3.2.10)
#define ARMV7M_CPACR ARMV7M_REG(0xE000ED88u)        // Coprocessor Access Control (B3.2.20): CP10 and CP11, the FPU
#define ARMV7M_CPACR_FPU (0xfu << 20)               //   CP10 (bits 21-20) and CP11 (23-22) 11: full access

// ---- SysTick (B3.3.2, Table B3-6) ----------------------------------------------------------------------------------

#define ARMV7M_SYST_CSR ARMV7M_REG(0xE000E010u)     // Control and Status (B3.3.3)
#define ARMV7M_SYST_CSR_ENABLE (1u << 0)
#define ARMV7M_SYST_CSR_TICKINT (1u << 1)           //   its exception (15) when the count reaches 0
#define ARMV7M_SYST_CSR_CLKSOURCE (1u << 2)         //   1: the processor's clock; 0: the chip's reference clock
#define ARMV7M_SYST_RVR ARMV7M_REG(0xE000E014u)     // Reload Value, 24 bits (B3.3.4)
#define ARMV7M_SYST_CVR ARMV7M_REG(0xE000E018u)     // Current Value: counts down; a write clears it (B3.3.5)

// ---- The NVIC (B3.4.2, Table B3-8) ---------------------------------------------------------------------------------

#define ARMV7M_NVIC_ISER ((volatile u32 *)0xE000E100u) // Interrupt Set-Enable, a bit per interrupt (B3.4.4)
#define ARMV7M_NVIC_ICER ((volatile u32 *)0xE000E180u) // Interrupt Clear-Enable (B3.4.5)
#define ARMV7M_NVIC_ISPR ((volatile u32 *)0xE000E200u) // Interrupt Set-Pending (B3.4.6)
#define ARMV7M_NVIC_ICPR ((volatile u32 *)0xE000E280u) // Interrupt Clear-Pending (B3.4.7)
#define ARMV7M_NVIC_IPR ((volatile u8 *)0xE000E400u)   // Interrupt Priority, a byte per interrupt (B3.4.9)

// The priority of every interrupt the runtime turns on: the lowest of the chip's (the highest number), its bits at the
// top of the byte (B1.5.4: the bits a chip does not implement are the low ones, and read 0). Or the level the target's
// copy says, when something of the program's own runs below them (OpenThread's loop on the nRF52840, whose lowest level is
// its own): BASEPRI then holds both back
#ifdef CHIPSHARP_ARMV7M_EVENT_LEVEL
#define ARMV7M_EVENT_PRIORITY ((CHIPSHARP_ARMV7M_EVENT_LEVEL << (8u - CHIPSHARP_ARMV7M_PRIORITY_BITS)) & 0xffu)
#else
#define ARMV7M_EVENT_PRIORITY ((0xffu << (8u - CHIPSHARP_ARMV7M_PRIORITY_BITS)) & 0xffu)
#endif

static inline void armv7m_enable_irq(u32 irq)
{
    ARMV7M_NVIC_ISER[irq >> 5] = 1u << (irq & 31u);
}

static inline void armv7m_disable_irq(u32 irq)
{
    ARMV7M_NVIC_ICER[irq >> 5] = 1u << (irq & 31u);
}

// The interrupt pending, as if its peripheral had asked: its handler runs as soon as nothing masks it.
static inline void armv7m_pend_irq(u32 irq)
{
    ARMV7M_NVIC_ISPR[irq >> 5] = 1u << (irq & 31u);
}

// ---- Masking -------------------------------------------------------------------------------------------------------

// The runtime's interrupts masked (BASEPRI raised to their priority, never lowered: BASEPRI_MAX, B5.2.3), returning
// BASEPRI as it was, for armv7m_unmask.
static inline u32 armv7m_mask(void)
{
    u32 before;
    __asm__ volatile("mrs %0, basepri" : "=r"(before) : : "memory");
    __asm__ volatile("msr basepri_max, %0" : : "r"(ARMV7M_EVENT_PRIORITY) : "memory");
    return before;
}

static inline void armv7m_unmask(u32 before)
{
    __asm__ volatile("msr basepri, %0" : : "r"(before) : "memory");
}

// True when the runtime's interrupts cannot run now: masked (BASEPRI, PRIMASK), or a handler runs (IPSR is not 0: they
// all have one priority, so none preempts another). A wait then polls instead of sleeping.
static inline u32 armv7m_masked(void)
{
    u32 basepri;
    u32 primask;
    u32 ipsr;
    __asm__ volatile("mrs %0, basepri" : "=r"(basepri));
    __asm__ volatile("mrs %0, primask" : "=r"(primask));
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    return basepri != 0 || (primask & 1u) != 0 || (ipsr & 0x1ffu) != 0;
}

// ---- Waiting for an interrupt ----------------------------------------------------------------------------------------

// Waiting for an interrupt without the race of "check, then wfi" (the interrupt comes in between, and the core sleeps for
// one that may never come): armv7m_sleep returns at once when *woken is not 0, else sleeps (WFI) until an interrupt.
// The check is made with PRIMASK set: an interrupt that comes then stays pending, and WFI returns at once for it
// (B1.5.19); the handler runs when PRIMASK is cleared again. A handler that may end a wait calls armv7m_wake, which sets
// the flag. Only where nothing masks the runtime's interrupts (armv7m_masked() is 0).
extern volatile u32 armv7m_woken;

static inline void armv7m_sleep(volatile u32 *woken)
{
    __asm__ volatile("cpsid i" : : : "memory");
    if (*woken == 0)
    {
        __asm__ volatile("dsb\n\twfi" : : : "memory");
    }

    __asm__ volatile("cpsie i" : : : "memory");
}

static inline void armv7m_wake(void)
{
    armv7m_woken = 1;
}

// ---- Time (armv7m_systick.c, armv7m_time.c) --------------------------------------------------------------------------

// SysTick counting the core's clock from now on (core_hz, whole megahertz), its interrupt on: the chip runtime's
// chipsharp_chip_init calls it once the clock runs at its speed.
void armv7m_systick_start(u32 core_hz);

// The microseconds since armv7m_systick_start, all 64 bits (a round of SysTick's is counted whenever the count is read,
// which its own interrupt does at least once a round).
u64 armv7m_microseconds(void) CHIPSHARP_REENTRANT;

// The chip's alarm (the chip runtime's): its interrupt to come at the microsecond at, or at once when that has passed;
// ARMV7M_NEVER for none. The base calls it with the runtime's interrupts masked. A chip arms it as far ahead as its timer
// can count, and its interrupt then comes early: armv7m_alarm arms it again. The alarm's interrupt handler (the chip's)
// clears its flag, then calls armv7m_alarm.
void chipsharp_alarm_set(u64 at) CHIPSHARP_REENTRANT;
void armv7m_alarm(void) CHIPSHARP_REENTRANT;

// The time that never comes: a deadline nobody waits for
#define ARMV7M_NEVER 0xffffffffffffffffull

// What the alarm's interrupt calls once the timer event's module has put it in, when the event's time has come
// (armv7m_time.c's own): a program that never starts the timer event links none of it
extern void (*volatile armv7m_timer_hook)(void);

#endif
