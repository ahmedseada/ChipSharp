// ChipSharp runtime for the ATtiny85: the events a program's [Interrupt] methods handle.
//
// Freestanding, like attiny85_runtime.c. The chip's interrupts come through attiny85_interrupts.S to the handlers here,
// which this file puts in chipsharp_interrupt_hooks when the program starts the event; each finds out whether the event
// happened and then calls the program's method: its entry, chipsharp_isr_irq<n>, n from the target's "interrupts"
// table (attiny85.json), an ordinary function. No "clear" function: the handlers here clear what needs it first.
//
//   ChipSharp_Runtime_Pin...           Pin.Watch, WatchRising, WatchFalling and Unwatch: the pin event, chipsharp_isr_irq15.
//                                      PB2 on INT0, whose edges the chip itself picks and keeps until the handler runs
//                                      (MCUCR's ISC01:ISC00, DS 9.3.1); every other pin (PB0, PB1, PB3, PB4) on the pin
//                                      change interrupt (PCINT0, PCMSK), which comes for any change of a watched pin:
//                                      the handler compares the levels with the ones it saw last and runs the method for
//                                      the edges watched. A pulse shorter than the time the interrupt takes to come (a
//                                      few microseconds) can pass unseen on these
//   ChipSharp_Runtime_Timer...         Timing.Every..., After... and Stop: the timer event, chipsharp_isr_irq16, on Timer0's
//                                      compare A: the clock's Timer0 (attiny85_runtime.c), so that the event keeps time
//                                      with the clock and the delays. The compare is set at most half a round of Timer0
//                                      ahead (1 ms at 8 MHz); the handler runs the method when the time has come, and sets
//                                      the next match
//
// Times are microseconds, the clock's low 32 bits (chipsharp_clock_microseconds), compared by the sign of their
// difference: the longest time of the timer event is 2147483 ms, about 35 minutes, as on the Uno. The event comes at
// most a count of Timer0 late (8 us at 8 MHz, 3.9 us at 16.5 MHz), plus the time the handler takes to start.

#include "chipsharp_hardware.h"
#include "attiny85_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;
typedef unsigned long long u64;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f

#define MCUCR 0x55  // ISC01:ISC00 (bits 1:0) for INT0: 1 any change, 2 falling, 3 rising
#define ISC_MASK 0x03u
#define GIMSK 0x5b  // INT0 (bit 6), PCIE (bit 5): on
#define GIFR 0x5a   // INTF0, PCIF: an edge came (a 1 written clears it)
#define INT0_BIT 0x40u
#define PCIE_BIT 0x20u
#define PCMSK 0x35  // the pins of port B whose changes make PCINT0 come
#define PINB 0x36

#define TIFR 0x58
#define TIFR_OCF0A 0x10u
#define TIMSK 0x59
#define TIMSK_OCIE0A 0x10u
#define OCR0A 0x49
#define TCNT0 0x52

#define INT0_PIN 2

#define EDGE_RISING 1u
#define EDGE_FALLING 2u

#define HOOK_PINS 0
#define HOOK_TIMER 1

#define MAX_MILLISECONDS 2147483u

// Half a round of Timer0, in microseconds: a time further than this is set as a match half a round ahead, and again.
#define HALF_ROUND_US ((128ul << ATTINY85_COUNT_SHIFT) / ATTINY85_COUNT_DIVIDER)

// In attiny85_runtime.c.
extern void (*volatile chipsharp_interrupt_hooks[2])(u8 source);
u8 chipsharp_pin_mask(i32 pin);
u64 chipsharp_clock_microseconds(void);
u32 chipsharp_times_1000(u32 x);

// The entries of the program's [Interrupt(Event.Pin)] and [Interrupt(Event.Timer)] methods; these empty ones when it
// has none (ChipSharp does not let a program start an event it has no method for).
__attribute__((weak)) void chipsharp_isr_irq15(void)
{
}

__attribute__((weak)) void chipsharp_isr_irq16(void)
{
}

static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// ---- The pin event -----------------------------------------------------------------------------------------------

// The pins watched on PCINT0 for rising and for falling edges (not PB2: INT0's), and port B's levels when it last came.
static u8 rising;
static u8 falling;
static u8 levels;

// INT0 comes for the edges it was set to; the pin change interrupt for any change of a watched pin.
static void pin_event(u8 source)
{
    if (source == 1)
    {
        u8 now = REG(PINB);
        u8 changed = now ^ levels;
        levels = now;
        if ((changed & ((now & rising) | ((u8)~now & falling))) == 0)
        {
            return;
        }
    }

    chipsharp_isr_irq15();
}

// From now on the edges (EDGE_RISING, EDGE_FALLING, both or none) of pin run the method; changes from before are
// forgotten.
static void watch(i32 pin, u8 edges)
{
    u8 mask = chipsharp_pin_mask(pin);
    if (mask == 0)
    {
        return;
    }

    u8 sreg = interrupts_off();
    chipsharp_interrupt_hooks[HOOK_PINS] = pin_event;
    if (pin == INT0_PIN)
    {
        REG(GIMSK) &= (u8)~INT0_BIT;
        if (edges != 0)
        {
            u8 sense = edges == EDGE_RISING ? 3u : edges == EDGE_FALLING ? 2u : 1u;
            REG(MCUCR) = (REG(MCUCR) & (u8)~ISC_MASK) | sense;
            REG(GIFR) = INT0_BIT; // an edge from before, or one the change of sense made
            REG(GIMSK) |= INT0_BIT;
        }
    }
    else
    {
        rising = edges & EDGE_RISING ? rising | mask : rising & (u8)~mask;
        falling = edges & EDGE_FALLING ? falling | mask : falling & (u8)~mask;
        levels = (levels & (u8)~mask) | (REG(PINB) & mask);
        u8 watched = rising | falling;
        REG(PCMSK) = watched;
        if (watched != 0)
        {
            if ((REG(GIMSK) & PCIE_BIT) == 0)
            {
                REG(GIFR) = PCIE_BIT; // a change from before the first pin was watched
            }

            REG(GIMSK) |= PCIE_BIT;
        }
        else
        {
            REG(GIMSK) &= (u8)~PCIE_BIT;
        }
    }

    interrupts_back(sreg);
}

void ChipSharp_Runtime_PinWatch(i32 pin)
{
    watch(pin, EDGE_RISING | EDGE_FALLING);
}

void ChipSharp_Runtime_PinWatchRising(i32 pin)
{
    watch(pin, EDGE_RISING);
}

void ChipSharp_Runtime_PinWatchFalling(i32 pin)
{
    watch(pin, EDGE_FALLING);
}

void ChipSharp_Runtime_PinUnwatch(i32 pin)
{
    watch(pin, 0);
}

// ---- The timer event ---------------------------------------------------------------------------------------------

static u8 timer_on;
static u32 timer_next;   // the time the event comes next, in microseconds
static u32 timer_period; // microseconds from one time to the next; 0 for once (After)

// Sets compare A to match at timer_next, or half a round of Timer0 ahead when it is further, and at least two counts
// ahead (the count goes on while this runs: a match set to a count Timer0 has passed would come only a round later).
static void arm(void)
{
    i32 left = (i32)(timer_next - (u32)chipsharp_clock_microseconds());
    u8 ahead = 128;
    if (left < (i32)HALF_ROUND_US)
    {
        u32 counts = left <= 0 ? 0u
            : (attiny85_times_divider((u32)left) + (1ul << ATTINY85_COUNT_SHIFT) - 1u) >> ATTINY85_COUNT_SHIFT;
        ahead = counts < 2u ? 2u : (u8)counts;
    }

    u8 sreg = interrupts_off();
    REG(OCR0A) = (u8)(REG(TCNT0) + ahead);
    REG(TIFR) = TIFR_OCF0A; // a match from before (write 1 to clear)
    interrupts_back(sreg);
}

static void stop_timer(void)
{
    timer_on = 0;
    REG(TIMSK) &= (u8)~TIMSK_OCIE0A;
    REG(TIFR) = TIFR_OCF0A;
}

// Compare A matched. When the time has come, the next one is set (Every: a time missed while a handler ran too long
// comes at once, so that the method runs as many times as the time says) or the timer stops (After), then the method
// runs; else the next match is set.
static void timer_event(u8 source)
{
    (void)source;
    if (!timer_on)
    {
        return;
    }

    if ((i32)((u32)chipsharp_clock_microseconds() - timer_next) < 0)
    {
        arm();
        return;
    }

    if (timer_period != 0)
    {
        timer_next += timer_period;
        arm();
    }
    else
    {
        stop_timer();
    }

    chipsharp_isr_irq16();
}

// The event comes first after microseconds, then every period microseconds (0: only once).
static void start_timer(u32 microseconds, u32 period)
{
    u8 sreg = interrupts_off();
    chipsharp_interrupt_hooks[HOOK_TIMER] = timer_event;
    timer_on = 1;
    timer_period = period;
    timer_next = (u32)chipsharp_clock_microseconds() + microseconds;
    arm();
    REG(TIMSK) |= TIMSK_OCIE0A;
    interrupts_back(sreg);
}

static u32 milliseconds_as_microseconds(i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    u32 capped = (u32)milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : (u32)milliseconds;
    return chipsharp_times_1000(capped);
}

static void every(u32 microseconds)
{
    if (microseconds == 0)
    {
        u8 sreg = interrupts_off();
        stop_timer();
        interrupts_back(sreg);
    }
    else
    {
        start_timer(microseconds, microseconds);
    }
}

void ChipSharp_Runtime_TimerEveryMilliseconds(i32 milliseconds)
{
    every(milliseconds_as_microseconds(milliseconds));
}

void ChipSharp_Runtime_TimerEveryMicroseconds(i32 microseconds)
{
    every(microseconds > 0 ? (u32)microseconds : 0u);
}

void ChipSharp_Runtime_TimerAfterMilliseconds(i32 milliseconds)
{
    start_timer(milliseconds_as_microseconds(milliseconds), 0);
}

void ChipSharp_Runtime_TimerAfterMicroseconds(i32 microseconds)
{
    start_timer(microseconds > 0 ? (u32)microseconds : 0u, 0);
}

void ChipSharp_Runtime_TimerStop(void)
{
    every(0);
}
