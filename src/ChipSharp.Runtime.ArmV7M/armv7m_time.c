// ChipSharp runtime for ARMv7-M chips: the hardware contract's time on the base's clock (armv7m_systick.c, the
// microseconds since start-up) and the chip's alarm (chipsharp_alarm_set, a compare of one of the chip's timers, whose
// interrupt calls armv7m_alarm): the delays, the clock, the timer event; and Interrupts.Off and the registers, which every
// chip of the architecture does alike.
//
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: the core sleeps (WFI) until the alarm's interrupt at
//                                      the delay's end; with the runtime's interrupts masked (Interrupts.Off, or in a
//                                      handler), it polls the clock instead
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount64): the microseconds since start-up
//   ChipSharp_Runtime_Timer...         the timer event: Timing.Every..., After... and Stop, which run the program's
//                                      [Interrupt(Event.Timer)] method (the target's "interrupts.timer": its entry
//                                      CHIPSHARP_ARMV7M_TIMER_EVENT, armv7m_config.h), from the alarm's interrupt
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: BASEPRI raised to the runtime's interrupts'
//                                      priority, and back as it was (armv7m.h)
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: 32-bit reads and writes of any address
//   armv7m_alarm                       the alarm's interrupt, from the chip's handler: the timer event when its time has
//                                      come, a wait woken, the alarm armed for the next deadline
//
// The deadlines are microseconds since start-up: a delay's end and the timer event's next time. The alarm is armed for
// the nearest of them still to come (the chip arms it as far ahead as it can count, and its interrupt then comes early:
// armv7m_alarm arms it again), so that a delay ends, and the timer event comes, within a few microseconds of its time.

#include "armv7m.h"

#define DELAY 0
#define TIMER 1

static u64 deadlines[2] = {ARMV7M_NEVER, ARMV7M_NEVER};
void (*volatile armv7m_timer_hook)(void);
volatile u32 armv7m_woken;

// The alarm for the nearest deadline still to come, or none; the runtime's interrupts are masked. A delay's end that has
// passed is its wait's to see (the interrupt that came for it woke the wait); the timer event's time that has passed
// is the alarm's to run, at once.
static void arm(void)
{
    u64 now = armv7m_microseconds();
    u64 at = deadlines[TIMER];
    u64 delay = deadlines[DELAY];
    if (delay > now && delay < at)
    {
        at = delay;
    }

    chipsharp_alarm_set(at);
}

// The alarm's interrupt (the chip's handler calls this, its flag cleared): the timer event when its time has come (its
// module put its hook in when the program started it), a wait woken (a delay looks at the clock again), the alarm armed
// for the next deadline.
void armv7m_alarm(void)
{
    void (*hook)(void) = armv7m_timer_hook;
    if (hook != 0 && armv7m_microseconds() >= deadlines[TIMER])
    {
        hook();
    }

    armv7m_wake();
    u32 mask = armv7m_mask();
    arm();
    armv7m_unmask(mask);
}

// ---- Delays ------------------------------------------------------------------------------------------------------

// Waits until the clock reaches end: asleep (WFI) until the alarm's interrupt, armed for it. With the runtime's
// interrupts masked (Interrupts.Off, a handler) the clock is polled.
static void wait_until(u64 end)
{
    if (armv7m_masked())
    {
        while (armv7m_microseconds() < end)
        {
        }

        return;
    }

    u32 mask = armv7m_mask();
    deadlines[DELAY] = end;
    arm();
    armv7m_unmask(mask);
    for (;;)
    {
        armv7m_woken = 0;
        if (armv7m_microseconds() >= end)
        {
            break;
        }

        armv7m_sleep(&armv7m_woken);
    }

    mask = armv7m_mask();
    deadlines[DELAY] = ARMV7M_NEVER;
    arm();
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds)
{
    if (microseconds > 0)
    {
        wait_until(armv7m_microseconds() + (u32)microseconds);
    }
}

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds > 0)
    {
        wait_until(armv7m_microseconds() + (u64)(u32)milliseconds * 1000u);
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// DateTime's ticks (100 ns) of 1 January 2000, the clock's date until Clock.Start gives it one
#define CLOCK_START 630822816000000000LL

// What Clock.Start moved the clock by, in ticks from CLOCK_START; read and written with the runtime's interrupts masked,
// so that a handler that starts the clock never leaves half of it for Main to read
static long long clock_offset;

// DateTime.UtcNow, DateTime.Now: the chip has no time zones, so both are the clock's date and the time since.
chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    u32 mask = armv7m_mask();
    long long offset = clock_offset;
    u64 microseconds = armv7m_microseconds();
    armv7m_unmask(mask);
    return CLOCK_START + offset + (long long)(microseconds * 10u);
}

chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

// Clock.Start(date): the clock counts from date's ticks from now on.
void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    u32 mask = armv7m_mask();
    clock_offset = ticks - CLOCK_START - (long long)(armv7m_microseconds() * 10u);
    armv7m_unmask(mask);
}

// Stopwatch.GetTimestamp, in microseconds since start-up; Stopwatch.Frequency is 1,000,000.
chipsharp_i64 ChipSharp_Runtime_ClockTimestamp(void)
{
    return (chipsharp_i64)armv7m_microseconds();
}

chipsharp_i64 ChipSharp_Runtime_ClockFrequency(void)
{
    return 1000000;
}

// Stopwatch.GetElapsedTime: 10 ticks of 100 ns a microsecond, exactly what .NET's double arithmetic gives.
chipsharp_i64 ChipSharp_Runtime_ClockElapsedTicks(chipsharp_i64 start, chipsharp_i64 end)
{
    return (chipsharp_i64)(((u64)end - (u64)start) * 10u);
}

// Environment.TickCount64: milliseconds since start-up.
chipsharp_i64 ChipSharp_Runtime_ClockTickCount64(void)
{
    return (chipsharp_i64)(armv7m_microseconds() / 1000u);
}

// ---- The timer event ---------------------------------------------------------------------------------------------

#if defined(CHIPSHARP_ARMV7M_TIMER_EVENT)

// The longest time of the timer event: 2147483 ms, about 35 minutes (2^31 - 1 microseconds), as on the other chips.
#define MAX_MILLISECONDS 2147483u

// Microseconds from one time to the next; 0 for once (After)
static u64 period;

void CHIPSHARP_ARMV7M_TIMER_EVENT(void);

// The entry of the program's [Interrupt(Event.Timer)] method; this empty one when it has none (ChipSharp does not let a
// program start an event it has no method for).
__attribute__((weak)) void CHIPSHARP_ARMV7M_TIMER_EVENT(void)
{
}

// The alarm's hook: the event's time has come. The next time is a period later, so that the events never drift; one
// that has passed already, as when a method ran longer than its period, comes at once, so Every runs the method as many
// times as the time says.
static void due(void)
{
    if (period == 0)
    {
        deadlines[TIMER] = ARMV7M_NEVER;
    }
    else
    {
        deadlines[TIMER] += period;
    }

    CHIPSHARP_ARMV7M_TIMER_EVENT();
}

// The event comes first after microseconds, then every period (0: only once).
static void start(u64 microseconds, u64 every)
{
    u32 mask = armv7m_mask();
    armv7m_timer_hook = due;
    period = every;
    deadlines[TIMER] = armv7m_microseconds() + microseconds;
    arm();
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_TimerStop(void)
{
    u32 mask = armv7m_mask();
    deadlines[TIMER] = ARMV7M_NEVER;
    arm();
    armv7m_unmask(mask);
}

static u64 from_milliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    u32 capped = (u32)milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : (u32)milliseconds;
    return (u64)capped * 1000u;
}

static u64 from_microseconds(chipsharp_i32 microseconds)
{
    return microseconds > 0 ? (u64)(u32)microseconds : 0;
}

// Every: 0 or less stops the timer.
static void every(u64 microseconds)
{
    if (microseconds == 0)
    {
        ChipSharp_Runtime_TimerStop();
    }
    else
    {
        start(microseconds, microseconds);
    }
}

void ChipSharp_Runtime_TimerEveryMilliseconds(chipsharp_i32 milliseconds)
{
    every(from_milliseconds(milliseconds));
}

void ChipSharp_Runtime_TimerEveryMicroseconds(chipsharp_i32 microseconds)
{
    every(from_microseconds(microseconds));
}

// After: 0 or less runs the method at once (in the alarm's interrupt, as soon as nothing masks it).
void ChipSharp_Runtime_TimerAfterMilliseconds(chipsharp_i32 milliseconds)
{
    start(from_milliseconds(milliseconds), 0);
}

void ChipSharp_Runtime_TimerAfterMicroseconds(chipsharp_i32 microseconds)
{
    start(from_microseconds(microseconds), 0);
}

#endif

// ---- Interrupts off ----------------------------------------------------------------------------------------------

// Interrupts.Off: BASEPRI as it was (0: nothing masked), then raised to the runtime's interrupts' priority; Restore puts
// it back. The delays poll the clock meanwhile (above), and the console polls its port.
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)armv7m_mask();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    armv7m_unmask((u32)state);
}

// ---- Registers ---------------------------------------------------------------------------------------------------

// The memory written before a register's write is written when the register is, and what is read from memory after a
// register's read is read after it: a program fills a buffer and then starts a DMA, or sees that the DMA is done and then
// reads the buffer. The architecture does not order Normal memory with Device memory (ARMv7-M ARM A3.7.2, Figure A3-8;
// PM0253 Table 15), and a Cortex-M7 does not either: a store to memory waits in the store buffer, for up to a line of
// others to go with it, and one to a register on the AHBP bus does not go through that buffer (Cortex-M7 TRM, ARM DDI
// 0489D, 5.8.2 and 5.5; on the STM32H743 AHBP has DMA1's and DMA2's registers, RM0433 2.1.5). A DMB before the write and
// one after the read order them: it empties the store buffer (TRM 5.8.2), and a DMA needs no more than a DMB before its
// start (Arm's AN321, 4.18; a DSB is for what is not a memory access: WFI, SEV, the system control space).
//
// Only on a Cortex-M7 (armv7m_config.h): the M0, M0+, M3 and M4 do not reorder memory transfers (AN321 4.18,
// "Implementation requirements"), so their code has no barrier.
#if defined(CHIPSHARP_ARMV7M_REORDERS_MEMORY)
#define REGISTER_BARRIER() __asm__ volatile("dmb 0xf" ::: "memory")
#else
#define REGISTER_BARRIER() ((void)0)
#endif

chipsharp_u32 ChipSharp_Runtime_RegisterRead(chipsharp_u32 address)
{
    chipsharp_u32 value = *(volatile chipsharp_u32 *)(__UINTPTR_TYPE__)address;
    REGISTER_BARRIER();
    return value;
}

void ChipSharp_Runtime_RegisterWrite(chipsharp_u32 address, chipsharp_u32 value)
{
    REGISTER_BARRIER();
    *(volatile chipsharp_u32 *)(__UINTPTR_TYPE__)address = value;
}
