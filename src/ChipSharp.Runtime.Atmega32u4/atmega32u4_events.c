// ChipSharp runtime for the ATmega32U4: the events a program's [Interrupt] methods handle, but the uart's
// (atmega32u4_uart.c). Not yet tried on a real board.
//
// Freestanding, like atmega32u4_runtime.c; the Uno's atmega328p_events.c on this chip's interrupts. The chip's
// interrupts come through atmega32u4_interrupts.S to the handlers here, which this file puts in chipsharp_interrupt_hooks
// when the program starts the event; each finds out whether the event happened and then calls the program's method:
// its entry, chipsharp_isr_irq<n>, n from the target's "interrupts" table (atmega32u4.json), an ordinary function.
//
//   ChipSharp_Runtime_Pin...           Pin.Watch, WatchRising, WatchFalling and Unwatch: the pin event, chipsharp_isr_irq43.
//                                      D3, D2, D0, D1 and D7 on INT0-INT3 and INT6 (PD0-PD3, PE6: DS 11), whose edges the
//                                      chip itself picks (EICRA, EICRB: 1 any edge, 2 falling, 3 rising; DS 11.1.1,
//                                      11.1.2) and keeps until the handler runs; port B's pins (D8-D11, D14-D17) on the
//                                      pin change interrupt PCINT0, which comes for any change of the port's watched
//                                      pins: the handler compares the levels with the ones it saw last and runs the
//                                      method for the edges watched. Ports C, E (but PE6) and F, and the rest of port D,
//                                      have no pin interrupt: such a pin is never watched (chipsharp check refuses it)
//   ChipSharp_Runtime_Timer...         Timing.Every..., After... and Stop: the timer event, chipsharp_isr_irq44, on Timer1's
//                                      compare B, as on the Uno
//
// Times are microseconds, the clock's low 32 bits (chipsharp_clock_microseconds), compared by the sign of their
// difference: the longest time of the timer event is 2147483 ms, about 35 minutes.

#include "chipsharp_hardware.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f

#define EIFR 0x3c   // INTF0-INTF3, INTF6: an edge came (a 1 written clears it)
#define EIMSK 0x3d  // INT0-INT3, INT6: on
#define EICRA 0x69  // ISCn1:ISCn0 for INT0-INT3, two bits each from bit 0
#define EICRB 0x6a  // ISC61:ISC60, bits 5 and 4, for INT6
#define PCICR 0x68  // PCIE0: port B's pin change interrupt on
#define PCICR_PCIE0 0x01u
#define PCMSK0 0x6b // the pins of port B whose changes make PCINT0 come

#define TIFR1 0x36
#define TIFR1_OCF1B 0x04u
#define TIMSK1 0x6f
#define TIMSK1_OCIE1B 0x04u
#define OCR1BL 0x8a
#define OCR1BH 0x8b

#define PORT_B 0x23u

#define EDGE_RISING 1u
#define EDGE_FALLING 2u

#define HOOK_PINS 0
#define HOOK_TIMER 1
#define SOURCE_PCINT0 5

#define MAX_MILLISECONDS 2147483u

// Sooner than this, in microseconds, the timer event's time is now: compare B is set to match a little later.
#define SOON 4
#define SOON_COUNTS 8u

// In atmega32u4_runtime.c.
extern void (*volatile chipsharp_interrupt_hooks[4])(u8 source);
u8 chipsharp_pin_port(i32 pin, u8 *mask);
void chipsharp_clock_read(u32 *rounds, u16 *count);
u32 chipsharp_clock_microseconds(void);

// The entries of the program's [Interrupt(Event.Pin)] and [Interrupt(Event.Timer)] methods; these empty ones when it
// has none.
__attribute__((weak)) void chipsharp_isr_irq43(void)
{
}

__attribute__((weak)) void chipsharp_isr_irq44(void)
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

// Port B's pins watched for rising and for falling edges, and its levels when PCINT0 last came.
static u8 rising;
static u8 falling;
static u8 levels;

// The external interrupt of a pin, as its bit in EIMSK and EIFR (INTn is bit n): D3 INT0, D2 INT1, D0 INT2, D1 INT3,
// D7 INT6; 0 for a pin with none.
static u8 external_of(i32 pin)
{
    switch (pin)
    {
    case 3: return 0x01u;
    case 2: return 0x02u;
    case 0: return 0x04u;
    case 1: return 0x08u;
    case 7: return 0x40u;
    default: return 0;
    }
}

// INTn comes for the edges it was set to; PCINT0 for any change of port B's watched pins.
static void pin_event(u8 source)
{
    if (source == SOURCE_PCINT0)
    {
        u8 now = REG(PORT_B);
        u8 changed = now ^ levels;
        levels = now;
        if ((changed & ((now & rising) | ((u8)~now & falling))) == 0)
        {
            return;
        }
    }

    chipsharp_isr_irq43();
}

// From now on the edges (EDGE_RISING, EDGE_FALLING, both or none) of pin run the method; changes from before are
// forgotten.
static void watch(i32 pin, u8 edges)
{
    u8 mask;
    u8 port = chipsharp_pin_port(pin, &mask);
    u8 external = external_of(pin);
    if (port == 0 || (external == 0 && port != PORT_B))
    {
        return;
    }

    u8 sreg = interrupts_off();
    chipsharp_interrupt_hooks[HOOK_PINS] = pin_event;
    if (external != 0)
    {
        // DS 11.1.1: INTn off while its sense changes, its flag cleared, then on again
        REG(EIMSK) &= (u8)~external;
        if (edges != 0)
        {
            u8 sense = edges == EDGE_RISING ? 3u : edges == EDGE_FALLING ? 2u : 1u;
            if (external == 0x40u)
            {
                REG(EICRB) = (REG(EICRB) & (u8)~0x30u) | (u8)(sense << 4);
            }
            else
            {
                u8 shift = external == 0x01u ? 0u : external == 0x02u ? 2u : external == 0x04u ? 4u : 6u;
                REG(EICRA) = (REG(EICRA) & (u8)~(3u << shift)) | (u8)(sense << shift);
            }

            REG(EIFR) = external; // an edge from before, or one the change of sense made
            REG(EIMSK) |= external;
        }
    }
    else
    {
        rising = edges & EDGE_RISING ? rising | mask : rising & (u8)~mask;
        falling = edges & EDGE_FALLING ? falling | mask : falling & (u8)~mask;
        levels = (levels & (u8)~mask) | (REG(PORT_B) & mask);
        u8 watched = rising | falling;
        REG(PCMSK0) = watched;
        REG(PCICR) = watched != 0 ? PCICR_PCIE0 : 0;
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

// Sets compare B to match at timer_next, as the Uno's (atmega328p_events.c).
static void arm(void)
{
    u32 rounds;
    u16 count;
    chipsharp_clock_read(&rounds, &count);
    u32 now = rounds << 15 | count >> 1;
    u16 match = (i32)(timer_next - now) < SOON ? count + SOON_COUNTS : (u16)(timer_next << 1);
    REG(OCR1BH) = (u8)(match >> 8); // the high byte first: it goes through Timer1's temporary register
    REG(OCR1BL) = (u8)match;
    REG(TIFR1) = TIFR1_OCF1B; // a match from before (write 1 to clear)
}

static void stop_timer(void)
{
    timer_on = 0;
    REG(TIMSK1) &= (u8)~TIMSK1_OCIE1B;
    REG(TIFR1) = TIFR1_OCF1B;
}

static void timer_event(u8 source)
{
    (void)source;
    if (!timer_on)
    {
        return;
    }

    if ((i32)(chipsharp_clock_microseconds() - timer_next) < 0)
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

    chipsharp_isr_irq44();
}

static void start_timer(u32 microseconds, u32 period)
{
    u8 sreg = interrupts_off();
    chipsharp_interrupt_hooks[HOOK_TIMER] = timer_event;
    timer_on = 1;
    timer_period = period;
    timer_next = chipsharp_clock_microseconds() + microseconds;
    arm();
    REG(TIMSK1) |= TIMSK1_OCIE1B;
    interrupts_back(sreg);
}

static u32 milliseconds_as_microseconds(i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    u32 capped = (u32)milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : (u32)milliseconds;
    return capped * 1000u;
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
