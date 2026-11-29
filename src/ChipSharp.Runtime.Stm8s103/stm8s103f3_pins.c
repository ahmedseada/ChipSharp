// ChipSharp runtime for the STM8S103F3: ChipSharp.Hardware.Pin, each function a module of its own (the STM8 runtime cuts
// the file at its "//@module" lines): a program has only those it calls.
//
// Pins by number, port * 8 + bit, as chipsharp_hardware.h numbers an STM8's: PA1-PA3 are 1-3, PB4 and PB5 12 and 13 (the
// board's LED, on when PB5 is low), PC3-PC7 19-23, PD1-PD6 25-30 (PD1 is SWIM, the ST-LINK's); a number no pin of the
// chip has (stm8s103f3_pins.h's STM8S103F3_PINS) is ignored, and reads as low. Each port has five registers from its
// address on: ODR (the level driven), IDR (the pins' levels), DDR (1: an output), CR1 (an input's pull-up, an output
// push-pull) and CR2 (an input's interrupt, an output's fast mode).
//
//   ChipSharp_Runtime_PinOutput   the pin drives the level ODR holds, push-pull: an output's as it is, the last written
//                                 otherwise (low from start-up) (PB4 and PB5 are true open-drain: they only pull low, and
//                                 a high is the pull-up of whatever is wired to them)
//   ChipSharp_Runtime_PinInput    the pin stops driving, with no pull-up (CR1 clear)
//   ChipSharp_Runtime_PinInputPull  the same, then pull 1 (Pull.Up) sets CR1's bit: a button to GND needs it; the chip has
//                                 no pull-down
//   ChipSharp_Runtime_PinWrite, PinToggle
//   ChipSharp_Runtime_PinRead     the pin's IDR bit, its mask from the table Low and Release take it from (below)
//   ChipSharp_Runtime_PinLow      Pin.Low: ODR's bit clear, then DDR's set: the pin drives low (push-pull or open-drain,
//                                 as CR1 has it: low either way), never high on its way
//   ChipSharp_Runtime_PinRelease  Pin.Release: DDR's bit clear (the pin lets go), then CR1's set (the pull-up)
//   ChipSharp_Runtime_PinPulseIn  Pin.PulseIn: the pin's IDR and TIM1's count of microseconds, polled
// The last three take the pin's mask from a table (the module "line"), not from chipsharp_pin_port's shift (a loop on
// the STM8), so that a 1-Wire slot's fall, release and sample fit in its 15 microseconds.

#include "chipsharp_hardware.h"
#include "stm8s103f3_runtime.h"

// In the module "port": sets (high) or clears the bits of mask in a port's register, with interrupts off: a handler may
// change the same port.
void chipsharp_pin_change(volatile u8 *address, u8 mask, u8 high) CHIPSHARP_REENTRANT;

// In the module "line": the mask of each pin number below 8 * STM8S103F3_PORT_COUNT, 0 for a number no pin has; and
// the offset from 0x5000 of each port's registers, 5 a port.
extern const u8 chipsharp_line_masks[8u * STM8S103F3_PORT_COUNT];
extern const u8 chipsharp_line_ports[STM8S103F3_PORT_COUNT];

// The registers of the port of pin number (below 8 * STM8S103F3_PORT_COUNT).
#define LINE_PORT(number) ((volatile u8 *)(0x5000u + chipsharp_line_ports[(u8)(number) >> 3]))

//@module port
// The pins of each port, from the pins' mask (bit n for pin n): one byte each, worked out when this is compiled.
static const u8 pins[STM8S103F3_PORT_COUNT] = {
    (u8)STM8S103F3_PINS, (u8)(STM8S103F3_PINS >> 8), (u8)(STM8S103F3_PINS >> 16), (u8)(STM8S103F3_PINS >> 24),
};

volatile u8 *chipsharp_pin_port(i32 pin, u8 *mask)
{
    if ((u32)pin >= 8u * STM8S103F3_PORT_COUNT)
    {
        return 0;
    }

    u8 port = (u8)pin >> 3;
    u8 bit = (u8)(1u << ((u8)pin & 7u));
    if ((pins[port] & bit) == 0)
    {
        return 0;
    }

    *mask = bit;
    return (volatile u8 *)(0x5000u + (u8)((u8)(port << 2) + port)); // 5 registers a port, with no multiplication
}

void chipsharp_pin_change(volatile u8 *address, u8 mask, u8 high)
{
    u8 cc = chipsharp_interrupts_off();
    *address = high ? *address | mask : *address & (u8)~mask;
    chipsharp_interrupts_back(cc);
}

//@module output
// ODR left as it is, so the pin drives what it holds: an output keeps its level (the same bits written again), and a pin
// made one drives the level last written (low from start-up), so a Write before Output sets the level it starts at.
// Slow (CR2), as after reset, then DDR: an input without its pull-up (CR1 clear) is an open-drain output first, which
// only ever pulls low (to an ODR low) or lets go, then push-pull (CR1).
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    u8 mask;
    volatile u8 *port = chipsharp_pin_port(pin, &mask);
    if (port != 0)
    {
        chipsharp_pin_change(port + PORT_CR2, mask, 0);
        chipsharp_pin_change(port + PORT_DDR, mask, 1);
        chipsharp_pin_change(port + PORT_CR1, mask, 1);
    }
}

//@module input
// CR1 first: an output that drove high only lets go (open-drain), and the input it becomes has no pull-up on its way.
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    u8 mask;
    volatile u8 *port = chipsharp_pin_port(pin, &mask);
    if (port != 0)
    {
        chipsharp_pin_change(port + PORT_CR1, mask, 0);
        chipsharp_pin_change(port + PORT_DDR, mask, 0);
    }
}

//@module inputpull
// 0 none, 1 the pull-up (CR1's bit of an input). The chip has no pull-down: any other pull leaves the pin with none, as
// Pin ignores a pin the chip does not have (chipsharp check refuses a constant Pull.Down).
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    u8 mask;
    volatile u8 *port = chipsharp_pin_port(pin, &mask);
    if (port != 0)
    {
        chipsharp_pin_change(port + PORT_CR1, mask, 0);
        chipsharp_pin_change(port + PORT_DDR, mask, 0);
        chipsharp_pin_change(port + PORT_CR1, mask, (u8)(pull == 1));
    }
}

//@module write
// A bool arrives as an int; anything but 0 is high. ODR's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    u8 mask;
    volatile u8 *port = chipsharp_pin_port(pin, &mask);
    if (port != 0)
    {
        chipsharp_pin_change(port + PORT_ODR, mask, high != 0);
    }
}

//@module toggle
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    u8 mask;
    volatile u8 *port = chipsharp_pin_port(pin, &mask);
    if (port != 0)
    {
        u8 cc = chipsharp_interrupts_off();
        port[PORT_ODR] ^= mask;
        chipsharp_interrupts_back(cc);
    }
}

//@module read
// Returns a bool as 0 or 1. The pin's mask from the module "line", as Low and Release take it: the sample of a 1-Wire
// read slot is a Read.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if ((u32)pin >= 8u * STM8S103F3_PORT_COUNT)
    {
        return 0;
    }

    u8 number = (u8)pin;
    return (LINE_PORT(number)[PORT_IDR] & chipsharp_line_masks[number]) != 0;
}

//@module line
#define LINE_MASK(n) ((u8)(((STM8S103F3_PINS >> (n)) & 1ul) << ((n) & 7u)))
const u8 chipsharp_line_masks[8u * STM8S103F3_PORT_COUNT] = {
    LINE_MASK(0), LINE_MASK(1), LINE_MASK(2), LINE_MASK(3), LINE_MASK(4), LINE_MASK(5), LINE_MASK(6), LINE_MASK(7),
    LINE_MASK(8), LINE_MASK(9), LINE_MASK(10), LINE_MASK(11), LINE_MASK(12), LINE_MASK(13), LINE_MASK(14), LINE_MASK(15),
    LINE_MASK(16), LINE_MASK(17), LINE_MASK(18), LINE_MASK(19), LINE_MASK(20), LINE_MASK(21), LINE_MASK(22), LINE_MASK(23),
    LINE_MASK(24), LINE_MASK(25), LINE_MASK(26), LINE_MASK(27), LINE_MASK(28), LINE_MASK(29), LINE_MASK(30), LINE_MASK(31),
};

const u8 chipsharp_line_ports[STM8S103F3_PORT_COUNT] = { 0, 5, 10, 15 };

//@module low
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if ((u32)pin < 8u * STM8S103F3_PORT_COUNT)
    {
        u8 number = (u8)pin;
        u8 mask = chipsharp_line_masks[number];
        if (mask != 0)
        {
            volatile u8 *port = LINE_PORT(number);
            u8 cc = chipsharp_interrupts_off();
            port[PORT_ODR] &= (u8)~mask;
            port[PORT_DDR] |= mask;
            chipsharp_interrupts_back(cc);
        }
    }
}

//@module release
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if ((u32)pin < 8u * STM8S103F3_PORT_COUNT)
    {
        u8 number = (u8)pin;
        u8 mask = chipsharp_line_masks[number];
        if (mask != 0)
        {
            volatile u8 *port = LINE_PORT(number);
            u8 cc = chipsharp_interrupts_off();
            port[PORT_DDR] &= (u8)~mask;
            port[PORT_CR1] |= mask;
            chipsharp_interrupts_back(cc);
        }
    }
}

//@module pulsein
// Three waits on IDR's bit (the pin leaves the level, reaches it, leaves it again), each turn reading TIM1's count just
// before the pin, so both edges are timed alike; the microseconds since the call add up from count to count in 32 bits
// (TIM1 goes round every 65.536 ms, far more than a turn, a handler's included).
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if ((u32)pin >= 8u * STM8S103F3_PORT_COUNT || timeout <= 0)
    {
        return 0;
    }

    u8 number = (u8)pin;
    u8 mask = chipsharp_line_masks[number];
    if (mask == 0)
    {
        return 0;
    }

    volatile u8 *in = LINE_PORT(number) + PORT_IDR;
    u8 level = high != 0 ? mask : 0;
    u32 waited = 0;
    u32 start = 0;
    u16 last = chipsharp_clock_count();
    for (u8 phase = 0; phase < 3; phase++)
    {
        u8 wanted = phase == 1 ? level : (u8)(level ^ mask);
        for (;;)
        {
            u16 now = chipsharp_clock_count();
            u8 seen = *in & mask;
            waited += (u16)(now - last);
            last = now;
            if (seen == wanted)
            {
                break;
            }

            if (waited >= (u32)timeout)
            {
                return 0;
            }
        }

        if (phase == 1)
        {
            start = waited;
        }
    }

    return (chipsharp_i32)(waited - start);
}
