// ChipSharp runtime for the Raspberry Pi RP2350: ChipSharp.Hardware.Pin, and the pin event (Pin.Watch, WatchRising,
// WatchFalling and Unwatch), which runs the program's [Interrupt(Event.Pin)] method, chipsharp_isr_irq53 (rp2350.json's
// "interrupts.pin"), from the runtime's handler of IO_IRQ_BANK0. The RP2040's (rp2040_runtime.c's pins,
// rp2040_interrupts.c's pin event), at the RP2350's addresses and with its pads' isolation (rp2350_chip.h).
//
// Pins by GPIO number, 0-29 (the RP2350A's); any other number is ignored, as a pin the chip does not have. A pin is SIO's
// (function 5) to drive and read; its pad (PADS_BANK0) has the pulls, the input buffer (IE) and the isolation (ISO), which
// every function here clears once the pin is set up (rp2350_select_function: datasheet 9.7).
//
//   ChipSharp_Runtime_PinOutput      SIO drives the pin at the level of its GPIO_OUT bit (an output's as it is, the last
//                                    written otherwise: low from start-up), so a Write before Output sets the level it
//                                    starts at
//   ChipSharp_Runtime_PinInput       SIO stops driving the pin, with no pull (the pad's reset has a pull-down on)
//   ChipSharp_Runtime_PinInputPull   the same with pull 1 (Pull.Up) or 2 (Pull.Down): the pad's pull-up or pull-down. On an
//                                    RP2350 A2 a pull-down cannot pull a pin back down from about 2.2 V with its input
//                                    enabled (erratum RP2350-E9, fixed in A3): a button to 3.3 V wants an external
//                                    pull-down of 8.2 kOhm or less there, or Pull.Up and the button to GND
//   ChipSharp_Runtime_PinWrite, PinToggle, PinRead   SIO's GPIO_OUT_SET, _CLR and _XOR, and GPIO_IN
//   ChipSharp_Runtime_PinLow         Pin.Low, Release, PulseIn: SIO drives the pin low, or lets go and the pad pulls it up;
//   ChipSharp_Runtime_PinRelease     SIO's input and TIMER0's microseconds, polled
//   ChipSharp_Runtime_PinPulseIn
//   ChipSharp_Runtime_PinWatch, ...  the pin event: the edges of GPIO 0-29 for core 0 (IO_BANK0's PROC0_INTE and INTS,
//                                    IO_IRQ_BANK0: datasheet 9.5), each pin's own, so any number of pins are watched at once

#include "rp2350_chip.h"

// Pin.Output: SIO's output enable first, then the pin SIO's: a pin another function had (PWM, a UART) goes straight to
// its GPIO_OUT level.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(SIO_GPIO_OE_SET) = 1u << pin;
    rp2350_select_function(pin, FUNCTION_SIO);
}

// Pin.Input: SIO stops driving the pin, with no pull-up or pull-down; Read reads it.
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    REG(PADS_BANK0_GPIO(pin) + ALIAS_CLEAR) = PAD_PULL_UP | PAD_PULL_DOWN;
    rp2350_select_function(pin, FUNCTION_SIO);
}

// Pin.Input(pin, pull): 0 none, 1 the pad's pull-up, 2 its pull-down; any other number leaves the pin with none, as Pin
// ignores a pin the chip does not have. The pull is on before the isolation is off, so the pin never floats.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    u32 pad = REG(PADS_BANK0_GPIO(pin)) & ~(PAD_PULL_UP | PAD_PULL_DOWN);
    REG(PADS_BANK0_GPIO(pin)) = pad | (pull == 1 ? PAD_PULL_UP : pull == 2 ? PAD_PULL_DOWN : 0u);
    rp2350_select_function(pin, FUNCTION_SIO);
}

// A bool arrives as an int; anything but 0 is high. GPIO_OUT's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(high != 0 ? SIO_GPIO_OUT_SET : SIO_GPIO_OUT_CLR) = 1u << pin;
}

void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(SIO_GPIO_OUT_XOR) = 1u << pin;
}

// Returns a bool as 0 or 1.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return 0;
    }

    return (chipsharp_i32)((REG(SIO_GPIO_IN) >> pin) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// The pad as Pin.Release leaves it: its input on, its output not disabled, the pull-up on, the reset's drive (4 mA) and
// Schmitt trigger, not isolated: one write, whatever was there before.
#define PAD_RELEASED (PAD_INPUT_ENABLE | PAD_PULL_UP | PAD_DRIVE_4MA | PAD_SCHMITT)

// Pin.Low: SIO's latch low, the pin SIO's (its pad as Release has it: the pull-up costs nothing while it drives low),
// then SIO drives it.
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    u32 mask = 1u << pin;
    REG(SIO_GPIO_OUT_CLR) = mask;
    REG(PADS_BANK0_GPIO(pin)) = PAD_RELEASED;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_SIO;
    REG(SIO_GPIO_OE_SET) = mask;
}

// Pin.Release: SIO lets go of the pin first, then its pad has the pull-up.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    REG(PADS_BANK0_GPIO(pin)) = PAD_RELEASED;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_SIO;
}

// Pin.PulseIn: three waits on SIO's input (the pin leaves the level, reaches it, leaves it again), each turn reading
// TIMER0's microseconds just before the pin, so both edges are timed alike.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (!RP2350_IS_PIN(pin) || timeout <= 0)
    {
        return 0;
    }

    u32 mask = 1u << pin;
    u32 level = high != 0 ? mask : 0u;
    u32 from = rp2350_timer_low();
    u32 start = from;
    for (u32 phase = 0; phase < 3u; phase++)
    {
        u32 wanted = phase == 1u ? level : level ^ mask;
        for (;;)
        {
            u32 now = rp2350_timer_low();
            if ((REG(SIO_GPIO_IN) & mask) == wanted)
            {
                if (phase == 2u)
                {
                    return (chipsharp_i32)(now - start);
                }

                start = now;
                break;
            }

            if (now - from >= (u32)timeout)
            {
                return 0;
            }
        }
    }

    return 0;
}

// ---- The pin event -----------------------------------------------------------------------------------------------

// Four bits a pin, 8 pins a register (INTR0-3 for GPIO 0-29, of the six for 0-47): level low, level high, edge low (bit 2),
// edge high (bit 3), as on the RP2040 (datasheet 9.11.1, INTR0)
#define EDGE_LOW 0x4u
#define EDGE_HIGH 0x8u
#define EVERY_EDGE 0xccccccccu
#define PIN_REGISTERS 4u

// The entry of the program's [Interrupt(Event.Pin)] method; this empty one when it has none.
__attribute__((weak)) void PIN_EVENT(void)
{
}

// IO_IRQ_BANK0: the edges the interrupt came for cleared (write 1 to clear; the levels clear themselves), then the
// method, once for the pins that changed together. An edge that comes after this runs it again.
void chipsharp_isr_irq21(void)
{
    u32 edges = 0;
    for (u32 bank = 0; bank < PIN_REGISTERS; bank++)
    {
        u32 status = REG(IO_BANK0_PROC0_INTS0 + 4u * bank) & EVERY_EDGE;
        REG(IO_BANK0_INTR0 + 4u * bank) = status;
        edges |= status;
    }

    if (edges != 0)
    {
        PIN_EVENT();
    }
}

// From now on the changes in edges (EDGE_HIGH: low to high, EDGE_LOW: high to low, both or none) of pin run the method;
// changes from before are forgotten. Another number is ignored, as Pin ignores a pin the chip does not have.
static void watch(chipsharp_i32 pin, u32 edges)
{
    if (!RP2350_IS_PIN(pin))
    {
        return;
    }

    u32 bank = (u32)pin / 8u;
    u32 shift = 4u * ((u32)pin % 8u);
    u32 mask = armv7m_mask();
    REG(IO_BANK0_PROC0_INTE0 + 4u * bank + ALIAS_CLEAR) = 0xfu << shift;
    REG(IO_BANK0_INTR0 + 4u * bank) = (EDGE_LOW | EDGE_HIGH) << shift; // write 1 to clear
    if (edges != 0)
    {
        REG(IO_BANK0_PROC0_INTE0 + 4u * bank + ALIAS_SET) = edges << shift;
        armv7m_enable_irq(RP2350_IRQ_IO_IRQ_BANK0);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, EDGE_LOW | EDGE_HIGH);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, EDGE_HIGH);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, EDGE_LOW);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    watch(pin, 0);
}
