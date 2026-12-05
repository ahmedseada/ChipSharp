// ChipSharp runtime for the nRF52840: ChipSharp.Hardware.Pin, and the pin event (Pin.Watch, WatchRising, WatchFalling
// and Unwatch), which runs the program's [Interrupt(Event.Pin)] method, chipsharp_isr_irq49 (nrf52840.json's
// "interrupts.pin"), from the runtime's handler of GPIOTE's interrupt.
//
// Pins by number, port * 32 + bit, as Nordic numbers them: P0.00-P0.31 are 0-31, P1.00-P1.15 32-47 (the aQFN73's). The
// runtime leaves alone a pin UICR gives to something else (nrf52840_runtime.c: P0.18 as the reset pin, P0.09 and P0.10
// as the NFC antenna's), as a pin the chip does not have. Each port has (PS "GPIO", nrf52840_chip.h): OUT (the levels
// driven), OUTSET and OUTCLR (a 1 sets or clears a pin's bit, the others left), IN (the levels on the pins) and a
// PIN_CNF register for each pin: DIR (0 input, 1 output), INPUT (0: the input buffer connected, IN reads the pin), PULL
// (0 none, 1 down, 3 up) and DRIVE (0 S0S1: push-pull; 6 S0D1: open drain). A pin's PIN_CNF is its own, so it is
// written whole, with nothing to mask.
//
//   ChipSharp_Runtime_PinOutput      the pin drives the level OUT's bit holds, push-pull (S0S1), its input buffer
//                                    connected so that Read sees it: an output's as it is, the last written otherwise
//                                    (low from start-up)
//   ChipSharp_Runtime_PinInput       the pin stops driving: an input, no pull
//   ChipSharp_Runtime_PinInputPull   the same with pull 1 (Pull.Up) or 2 (Pull.Down): PIN_CNF's PULL; the chip has
//                                    both (the target's "pullDown": true)
//   ChipSharp_Runtime_PinWrite, PinToggle, PinRead
//   ChipSharp_Runtime_PinLow         Pin.Low: OUT's bit cleared, then the pin a push-pull output: low. Pin.Release: an
//   ChipSharp_Runtime_PinRelease     input with the pull-up, in one write of PIN_CNF (never pulled down nor driven high
//   ChipSharp_Runtime_PinPulseIn     on the way); Pin.PulseIn: IN and the microseconds, polled
//   ChipSharp_Runtime_PinWatch, ...  the pin event, on GPIOTE's eight channels (PS "GPIOTE"): a channel in its event
//                                    mode (CONFIG's MODE 1) watches one pin (PSEL, PORT) for the edges POLARITY says
//                                    (LoToHi, HiToLo, Toggle), and its IN event, with INTENSET's bit, is GPIOTE's
//                                    interrupt (IRQ 6). So the chip watches eight pins at a time, any eight (a program
//                                    that watches a ninth stops, saying so); a channel in its event mode makes its pin
//                                    an input, its pull as PIN_CNF has it

#include "nrf52840_chip.h"

#define CHANNELS 8u

// The channel watching each pin, from the pin's number: 0 for none, else the channel + 1
static u8 channel_of[48];

// ---- Pins
// ------------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    nrf_configure(pin, NRF_CNF_OUTPUT);
}

void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    nrf_configure(pin, NRF_CNF_INPUT);
}

// Pull 1 is up, 2 down; any other number is no pull.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    nrf_configure(pin, NRF_CNF_INPUT | (pull == 1 ? NRF_CNF_PULL_UP : pull == 2 ? NRF_CNF_PULL_DOWN : 0u));
}

// A bool arrives as an int; anything but 0 is high. OUTSET and OUTCLR change the pin's bit alone: an output's level at
// once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    if (high != 0)
    {
        NRF_OUTSET(pin) = NRF_MASK(pin);
    }
    else
    {
        NRF_OUTCLR(pin) = NRF_MASK(pin);
    }
}

// The level OUT drives, then the other, with the runtime's interrupts masked (a handler may toggle the same pin).
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    u32 bit = NRF_MASK(pin);
    u32 mask = armv7m_mask();
    if ((NRF_OUT(pin) & bit) != 0)
    {
        NRF_OUTCLR(pin) = bit;
    }
    else
    {
        NRF_OUTSET(pin) = bit;
    }

    armv7m_unmask(mask);
}

// Returns a bool as 0 or 1.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return 0;
    }

    return (chipsharp_i32)((NRF_IN(pin) >> ((u32)pin & 31u)) & 1u);
}

// ---- Open drain and pulses -----------------------------------------------------------------------------------------

void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    NRF_OUTCLR(pin) = NRF_MASK(pin);
    nrf_configure(pin, NRF_CNF_OUTPUT);
}

void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (!NRF_IS_USABLE(pin))
    {
        return;
    }

    nrf_configure(pin, NRF_CNF_INPUT | NRF_CNF_PULL_UP);
}

// Pin.PulseIn: three waits on IN's bit (the pin leaves the level, reaches it, leaves it again), each turn reading the
// microseconds just before the pin, so both edges are timed alike; the time since the call is in 64 bits, so any
// timeout fits.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (!NRF_IS_USABLE(pin) || timeout <= 0)
    {
        return 0;
    }

    volatile u32 *in = &NRF_IN(pin);
    u32 bit = NRF_MASK(pin);
    u32 level = high != 0 ? bit : 0u;
    u64 begun = armv7m_microseconds();
    u64 limit = begun + (u32)timeout;
    u64 start = begun;
    for (u32 phase = 0; phase < 3u; phase++)
    {
        u32 wanted = phase == 1u ? level : level ^ bit;
        u64 now;
        for (;;)
        {
            now = armv7m_microseconds();
            if ((*in & bit) == wanted)
            {
                break;
            }

            if (now >= limit)
            {
                return 0;
            }
        }

        if (phase == 1u)
        {
            start = now;
        }
        else if (phase == 2u)
        {
            return (chipsharp_i32)(u32)(now - start);
        }
    }

    return 0;
}

// ---- The pin event -------------------------------------------------------------------------------------------------

// GPIOTE's registers of channel n: CONFIG[n] and EVENTS_IN[n], a word apart each
#define CONFIG(channel) ((&GPIOTE_CONFIG0)[channel])
#define EVENTS_IN(channel) ((&GPIOTE_EVENTS_IN0)[channel])

// The entry of the program's [Interrupt(Event.Pin)] method; this empty one when it has none.
__attribute__((weak)) void PIN_EVENT(void)
{
}

// GPIOTE's interrupt (IRQ 6): the events of the channels that watch a pin cleared (one call of the method for the pins
// that changed together), then the method.
void chipsharp_isr_irq6(void)
{
    u32 changed = 0;
    u32 watched = GPIOTE_INTENSET;
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (EVENTS_IN(channel) != 0)
        {
            NRF_CLEAR(EVENTS_IN(channel));
            changed |= watched & (1u << channel);
        }
    }

    if (changed != 0)
    {
        PIN_EVENT();
    }
}

// The pin watched for the edges given (POLARITY: 1 rising, 2 falling, 3 both; 0: Unwatch), from now on, by the channel
// that watches it already or a free one: its event from before is cleared.
static void watch(chipsharp_i32 pin, u32 polarity)
{
    if (!NRF_IS_USABLE(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The nRF52840 has no pin {0} to watch: its pins "
            "are P0.00-P0.31 (0-31) and P1.00-P1.15 (32-47), but P0.18 when it is the reset pin and P0.09 and P0.10 "
            "while they are the NFC antenna's. (Parameter 'pin')", pin, 0, 0, 0);
    }

    u32 mask = armv7m_mask();
    u32 channel = channel_of[pin];
    if (channel == 0)
    {
        if (polarity == 0)
        {
            armv7m_unmask(mask);
            return;
        }

        u32 used = 0;
        for (u32 n = 0; n < 48u; n++)
        {
            used |= channel_of[n] != 0 ? 1u << (channel_of[n] - 1u) : 0u;
        }

        while (channel < CHANNELS && (used & (1u << channel)) != 0)
        {
            channel++;
        }

        if (channel == CHANNELS)
        {
            armv7m_unmask(mask);
            chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} cannot be watched: the nRF52840 "
                "watches eight pins at a time (GPIOTE's eight channels), and eight are watched. Unwatch one first.",
                pin, 0, 0, 0);
        }

        channel++;
    }

    u32 n = channel - 1u;
    u32 bit = 1u << n;
    GPIOTE_INTENCLR = bit;
    if (polarity == 0)
    {
        CONFIG(n) = 0; // MODE Disabled: the pin is GPIO's again, as PIN_CNF has it
        channel_of[pin] = 0;
    }
    else
    {
        CONFIG(n) = GPIOTE_CONFIG0_MODE_Event | ((u32)pin << GPIOTE_CONFIG0_PSEL_POS)
            | (polarity << GPIOTE_CONFIG0_POLARITY_POS);
        channel_of[pin] = (u8)channel;
    }

    NRF_CLEAR(EVENTS_IN(n));
    if (polarity != 0)
    {
        GPIOTE_INTENSET = bit;
        armv7m_enable_irq(NRF52840_IRQ_GPIOTE);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, 3u);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, 1u);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, 2u);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    if (NRF_IS_USABLE(pin))
    {
        watch(pin, 0u);
    }
}
