// ChipSharp runtime for the STM32F103C8: ChipSharp.Hardware.Pin, and the pin event (Pin.Watch, WatchRising,
// WatchFalling and Unwatch), which runs the program's [Interrupt(Event.Pin)] method, chipsharp_isr_irq44
// (stm32f103c8.json's "interrupts.pin"), from the runtime's handlers of the EXTI lines' interrupts.
//
// Pins by number, port * 16 + bit: PA0-PA15 are 0-15, PB0-PB15 16-31, PC13-PC15 45-47 (the C8T6's, DS5319 Table 5).
// PA13 and PA14 (13, 14) are SWDIO and SWCLK, the debug port an ST-LINK programs the chip through, and PD0 and PD1 (48,
// 49) the crystal's: the runtime leaves them alone, as a pin the chip does not have, so that no program cuts the chip
// off from its programmer or its clock (chipsharp check refuses them as constants: the target's "pinFunctions.pin").
// Each port has from its address on (stm32f103_chip.h): CRL and CRH (four bits a pin: input or output, floating,
// pulled or driven), IDR (the levels), ODR (the levels driven; an input's pull, 1 up and 0 down), BSRR (a 1 in bits 0-15
// sets a pin, in 16-31 resets it) and BRR (a 1 resets it). RM0008 9 (GPIO and AFIO).
//
//   ChipSharp_Runtime_PinOutput      the pin drives the level ODR's bit holds, push-pull: an output's as it is, the last
//                                    written otherwise (low from start-up; high after a pull-up); at up to 10 MHz, and
//                                    PC13-PC15 at 2 MHz, their most
//   ChipSharp_Runtime_PinInput       the pin stops driving, floating (no pull, whatever was on it)
//   ChipSharp_Runtime_PinInputPull   the same with pull 1 (Pull.Up) or 2 (Pull.Down): CRL/CRH's input with a pull, ODR's
//                                    bit choosing which; the chip has both (the target's "pullDown": true)
//   ChipSharp_Runtime_PinWrite, PinToggle, PinRead
//   ChipSharp_Runtime_PinLow         Pin.Low: as PinWrite low then PinOutput; Pin.Release: an input with the pull-up
//   ChipSharp_Runtime_PinRelease     (floating on the way, never pulled down nor driven high); Pin.PulseIn: IDR and the
//   ChipSharp_Runtime_PinPulseIn     base's microseconds, polled
//   ChipSharp_Runtime_PinWatch, ...  the pin event, on EXTI lines 0-15 (RM0008 10.2): line n watches pin n of one port,
//                                    the one AFIO_EXTICR names (RM0008 9.4.3), for the edges RTSR and FTSR say; its flag
//                                    (PR), with IMR, is one of the interrupts EXTI0-EXTI4 (IRQ 6-10, a line each),
//                                    EXTI9_5 (23) and EXTI15_10 (40). So the chip watches one pin of each number at a
//                                    time: PA3 or PB3, not both (a program that watches the second while the first is
//                                    watched stops, saying so)

#include "stm32f103_chip.h"

// The pin's four bits of CRL or CRH (stm32f103_chip.h)
#define configure stm32_configure

// The CR bits alone, so the pin drives what ODR's bit holds: an output keeps its level (the same bits written again), and
// a pin made one drives the level last written (low from start-up), so a Write before Output sets the level it starts
// at. ODR's bit is also an input's pull (RM0008 Table 20: 1 up, 0 down), so a pin with its pull-up on (Input with
// Pull.Up, Release) becomes an output driving high; Low drives low from there.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    configure(pin, STM32_CFG_OUTPUT_FOR(pin));
}

void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    configure(pin, STM32_CFG_FLOATING);
}

// ODR's bit first (1 pulls up, 0 down), then the input with a pull; any other number is no pull.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    if (pull == 1)
    {
        STM32_BSRR(pin) = STM32_MASK(pin);
    }
    else if (pull == 2)
    {
        STM32_BRR(pin) = STM32_MASK(pin);
    }

    configure(pin, pull == 1 || pull == 2 ? STM32_CFG_PULL : STM32_CFG_FLOATING);
}

// A bool arrives as an int; anything but 0 is high. BSRR and BRR change the pin's bit alone: an output's level at once,
// an input's for Output (and the way a pulled input pulls meanwhile).
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    if (high != 0)
    {
        STM32_BSRR(pin) = STM32_MASK(pin);
    }
    else
    {
        STM32_BRR(pin) = STM32_MASK(pin);
    }
}

// The level ODR drives, then the other, with the runtime's interrupts masked (a handler may toggle the same pin).
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    u32 bit = STM32_MASK(pin);
    u32 mask = armv7m_mask();
    if ((STM32_ODR(pin) & bit) != 0)
    {
        STM32_BRR(pin) = bit;
    }
    else
    {
        STM32_BSRR(pin) = bit;
    }

    armv7m_unmask(mask);
}

// Returns a bool as 0 or 1.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return 0;
    }

    return (chipsharp_i32)((STM32_IDR(pin) >> ((u32)pin & 15u)) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: as PinWrite low then PinOutput (ODR's bit cleared first, then the pin a push-pull output: low).
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    STM32_BRR(pin) = STM32_MASK(pin);
    configure(pin, STM32_CFG_OUTPUT_FOR(pin));
}

// Pin.Release: the pin a floating input first (it lets go), then ODR's bit set and the input pulled (up, as ODR says),
// with the runtime's interrupts masked: an input with a pull and ODR's bit still clear would pull down for a moment, and
// an output with the bit set would drive high.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    u32 shift = STM32_SHIFT(pin);
    u32 mask = armv7m_mask();
    u32 others = STM32_CR(pin) & ~(0xfu << shift);
    STM32_CR(pin) = others | (STM32_CFG_FLOATING << shift);
    STM32_BSRR(pin) = STM32_MASK(pin);
    STM32_CR(pin) = others | (STM32_CFG_PULL << shift);
    armv7m_unmask(mask);
}

// Pin.PulseIn: three waits on IDR's bit (the pin leaves the level, reaches it, leaves it again), each turn reading the
// microseconds just before the pin, so both edges are timed alike; the time since the call is in 64 bits, so any
// timeout fits.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (!STM32_IS_USABLE(pin) || timeout <= 0)
    {
        return 0;
    }

    volatile u32 *in = &STM32_IDR(pin);
    u32 bit = STM32_MASK(pin);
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

// ---- The pin event -----------------------------------------------------------------------------------------------

// The EXTI lines' interrupts: line n's is IRQ 6 + n for 0-4, EXTI9_5's for 5-9, EXTI15_10's for 10-15 (RM0008 Table 63).
static u32 irq_of(u32 line)
{
    return line <= 4u ? STM32F103C8_IRQ_EXTI0 + line : line <= 9u ? STM32F103C8_IRQ_EXTI9_5 : STM32F103C8_IRQ_EXTI15_10;
}

// The entry of the program's [Interrupt(Event.Pin)] method; this empty one when it has none.
__attribute__((weak)) void PIN_EVENT(void)
{
}

// An EXTI interrupt: the flags of its lines that are watched cleared (a 1 clears one: one call of the method for the
// pins that changed together), then the method.
static void changed(u32 lines)
{
    u32 pending = EXTI_PR & EXTI_IMR & lines;
    EXTI_PR = pending;
    if (pending != 0)
    {
        PIN_EVENT();
    }
}

void chipsharp_isr_irq6(void)
{
    changed(1u << 0);
}

void chipsharp_isr_irq7(void)
{
    changed(1u << 1);
}

void chipsharp_isr_irq8(void)
{
    changed(1u << 2);
}

void chipsharp_isr_irq9(void)
{
    changed(1u << 3);
}

#if __has_include("stm32f103_device.h")
// The program is an SPI peripheral, or an I2C target (ChipSharp.Hardware's SpiPeripheral and I2cTarget): line 4 is the
// select pin's while an SPI peripheral is open (chipsharp_stm32_spi_peripheral.c), 1 when the interrupt was for that
__attribute__((weak)) u32 stm32_select_rose(void)
{
    return 0;
}

void chipsharp_isr_irq10(void)
{
    if (!stm32_select_rose())
    {
        changed(1u << 4);
    }
}
#else
void chipsharp_isr_irq10(void)
{
    changed(1u << 4);
}
#endif

void chipsharp_isr_irq23(void)
{
    changed(0x3e0u); // lines 5-9
}

void chipsharp_isr_irq40(void)
{
    changed(0xfc00u); // lines 10-15
}

// Line pin & 15 watches pin for the edges given (none: Unwatch), from now on: its flag from before is cleared. The line
// watching another pin (of another port) is a mistake, unless this is Unwatch, which then has nothing to do.
static void watch(chipsharp_i32 pin, u32 rising, u32 falling)
{
    if (!STM32_IS_USABLE(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32F103C8 has no pin {0} to watch: its pins "
            "are PA0-PA15 (0-15) but PA13 and PA14, its debug port, PB0-PB15 (16-31) and PC13-PC15 (45-47). "
            "(Parameter 'pin')", pin, 0, 0, 0);
    }

    u32 line = (u32)pin & 15u;
    u32 bit = 1u << line;
    u32 port = (u32)pin >> 4;
    volatile u32 *exticr = (volatile u32 *)&AFIO_EXTICR1 + (line >> 2); // EXTICR1-4, four lines each (RM0008 9.4.3-6)
    u32 shift = 4u * (line & 3u);
    u32 mask = armv7m_mask();
    u32 mapped = (*exticr >> shift) & 0xfu;
    if ((EXTI_IMR & bit) != 0 && mapped != port)
    {
        armv7m_unmask(mask);
        if (rising == 0 && falling == 0)
        {
            return;
        }

        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} cannot be watched while pin {1} is: the "
            "STM32F103C8 watches one pin of each number at a time (EXTI line {2}). Unwatch pin {1} first.", pin,
            (chipsharp_i32)(16u * mapped + line), (chipsharp_i32)line, 0);
    }

    EXTI_IMR &= ~bit;
    *exticr = (*exticr & ~(0xfu << shift)) | (port << shift);
    EXTI_RTSR = rising != 0 ? EXTI_RTSR | bit : EXTI_RTSR & ~bit;
    EXTI_FTSR = falling != 0 ? EXTI_FTSR | bit : EXTI_FTSR & ~bit;
    EXTI_PR = bit;
    if (rising != 0 || falling != 0)
    {
        EXTI_IMR |= bit;
        armv7m_enable_irq(irq_of(line));
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, 1, 1);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, 1, 0);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, 0, 1);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    watch(pin, 0, 0);
}
