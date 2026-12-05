// ChipSharp runtime for the STM32H743VI: ChipSharp.Hardware.Pin, and the pin event (Pin.Watch, WatchRising,
// WatchFalling and Unwatch), which runs the program's [Interrupt(Event.Pin)] method, chipsharp_isr_irq151
// (stm32h743vi.json's "interrupts.pin"), from the runtime's handlers of the EXTI lines' interrupts.
//
// Pins by number, port * 16 + bit: PA0-PA15 are 0-15, PB0-PB15 16-31, PC0-PC15 32-47, PD0-PD15 48-63, PE0-PE15 64-79
// (the LQFP100's ports, DS12110 Table 9). PA13 and PA14 (13, 14) are SWDIO and SWCLK, the debug port an ST-LINK
// programs the chip through, and PH0 and PH1 (112, 113) the HSE crystal's: the runtime leaves them alone, as a pin the
// chip does not have, so that no program cuts the chip off from its programmer or its clock (chipsharp check refuses
// them as constants: the target's "pinFunctions.pin"). PC2 and PC3 (34, 35) are the package's pins 17 and 18, the pads
// PC2_C and PC3_C, joined to PC2's and PC3's digital functions by the analog switches the start-up closes (SYSCFG_PMCR's
// PC2SO and PC3SO 0, stm32h743_runtime.c; DS12110 Table 9, notes 3 and 4): pins like the others here, but 1 mA at most
// (ES0392 2.2.26) and not 5 V tolerant (TT_a).
//
// Each port has from its address on (stm32h743_chip.h; RM0433 11, GPIO; CMSIS's GPIO_TypeDef): MODER (two bits a pin:
// 00 input, 01 output, 10 a peripheral's, 11 analog, which every pin but the debug port's is after reset: its input
// off, IDR's bit 0; DS12110 3.8), OTYPER (push-pull or open-drain), OSPEEDR (the edges' speed), PUPDR (00 no pull, 01
// up, 10 down: a pull of its own, apart from the level ODR holds), IDR (the levels), ODR (the levels driven) and BSRR (a
// 1 in bits 0-15 sets a pin, in 16-31 resets it).
//
//   ChipSharp_Runtime_PinOutput      the pin drives the level ODR's bit holds, push-pull, no pull, low speed: an
//                                    output's as it is, the last written otherwise (low from start-up)
//   ChipSharp_Runtime_PinInput       the pin stops driving, floating (no pull, whatever was on it); a pin still analog
//                                    from reset (which reads 0) reads its level from then on
//   ChipSharp_Runtime_PinInputPull   the same with pull 1 (Pull.Up) or 2 (Pull.Down), PUPDR's own codes; the chip has
//                                    both (the target's "pullDown": true)
//   ChipSharp_Runtime_PinWrite, PinToggle, PinRead
//   ChipSharp_Runtime_PinLow         Pin.Low: as PinWrite low then PinOutput; Pin.Release: an input with the pull-up (on
//   ChipSharp_Runtime_PinRelease     before the pin lets go: never floating, pulled down nor driven high); Pin.PulseIn:
//   ChipSharp_Runtime_PinPulseIn     IDR and the base's microseconds (SysTick), polled
//   ChipSharp_Runtime_PinWatch, ...  the pin event, on EXTI lines 0-15 (RM0433 20, EXTI): line n watches pin n of one
//                                    port, the one SYSCFG_EXTICR names (RM0433 12, SYSCFG), for the edges RTSR1 and FTSR1
//                                    say; its flag (CPUPR1), with CPUIMR1, is one of the interrupts EXTI0-EXTI4 (IRQ
//                                    6-10, a line each), EXTI9_5 (23) and EXTI15_10 (40). So the chip watches one pin of
//                                    each number at a time: PA3 or PB3, not both (a program that watches the second
//                                    while the first is watched stops, saying so)

#include "stm32h743_chip.h"

// The pin push-pull (OTYPER's bit 0: I2C may have left it open-drain) at low speed (OSPEEDR 00, the gentlest edges: the
// reset value of every pin a program may use but PB3), then MODER 01, so it drives what ODR's bit holds and no other
// level on the way; then no pull (PUPDR 00: an output needs none), taken off only once the pin drives, so that it never
// floats on the way.
static void drive(chipsharp_i32 pin)
{
    u32 mask = armv7m_mask();
    STM32_OTYPER(pin) &= ~STM32_MASK(pin);
    armv7m_unmask(mask);
    stm32_speed(pin, STM32_SPEED_LOW);
    stm32_mode(pin, STM32_MODE_OUTPUT);
    stm32_pull(pin, STM32_PULL_NONE);
}

// The pin drives what ODR's bit holds: an output keeps its level (the same bits written again), and a pin made one
// drives the level last written (low from start-up), so a Write before Output sets the level it starts at. ODR is not a
// pull on this chip (PUPDR is), so a pin with its pull-up on (Input with Pull.Up, Release) drives ODR's level too, not
// high as on the F103.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    drive(pin);
}

// The pull first, then MODER 00: an input (its Schmitt trigger on, which analog mode turns off).
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    stm32_pull(pin, STM32_PULL_NONE);
    stm32_mode(pin, STM32_MODE_INPUT);
}

// PUPDR's codes are the contract's numbers (01 up, 10 down); any other number is no pull. The pull before the input, so
// a pin that was driving is pulled the way asked from the moment it lets go.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    stm32_pull(pin, pull == 1 ? STM32_PULL_UP : pull == 2 ? STM32_PULL_DOWN : STM32_PULL_NONE);
    stm32_mode(pin, STM32_MODE_INPUT);
}

// A bool arrives as an int; anything but 0 is high. BSRR changes the pin's bit alone (bits 0-15 set it, 16-31 reset it):
// an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    STM32_BSRR(pin) = high != 0 ? STM32_MASK(pin) : STM32_MASK(pin) << 16;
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
    STM32_BSRR(pin) = (STM32_ODR(pin) & bit) != 0 ? bit << 16 : bit;
    armv7m_unmask(mask);
}

// Returns a bool as 0 or 1: IDR's bit, the pin's level as an input or an output reads it (0 while the pin is analog).
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return 0;
    }

    return (chipsharp_i32)((STM32_IDR(pin) >> STM32_BIT(pin)) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: as PinWrite low then PinOutput (ODR's bit cleared first, then the pin a push-pull output: low).
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    STM32_BSRR(pin) = STM32_MASK(pin) << 16;
    drive(pin);
}

// Pin.Release: the pull-up on first, then the pin an input (it lets go): pulled up from the moment it stops driving,
// never floating nor pulled down, and never driven high (ODR's bit is left as it is; MODER alone decides whether the pin
// drives it).
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (!STM32_IS_USABLE(pin))
    {
        return;
    }

    stm32_pull(pin, STM32_PULL_UP);
    stm32_mode(pin, STM32_MODE_INPUT);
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

// The EXTI lines' interrupts: line n's is IRQ 6 + n for 0-4, EXTI9_5's for 5-9, EXTI15_10's for 10-15 (CMSIS's
// IRQn_Type, RM0433's vector table).
static u32 irq_of(u32 line)
{
    return line <= 4u ? STM32H743VI_IRQ_EXTI0 + line : line <= 9u ? STM32H743VI_IRQ_EXTI9_5 : STM32H743VI_IRQ_EXTI15_10;
}

// The entry of the program's [Interrupt(Event.Pin)] method; this empty one when it has none.
__attribute__((weak)) void PIN_EVENT(void)
{
}

// An EXTI interrupt: the flags of its lines that are watched cleared (CPUPR1: a 1 clears one; one call of the method for
// the pins that changed together), then the method. The flags are the CPU's (CPUPR1, CPUIMR1: the SVD's names, CMSIS's
// EXTI_D1 PR1 and IMR1; RM0433's own names for them NOT CONFIRMED). The Cortex-M7 may still be writing CPUPR1 when the
// handler returns, so the interrupt may come once more: that one finds no flag and calls nothing.
static void changed(u32 lines)
{
    u32 pending = EXTI_CPUPR1 & EXTI_CPUIMR1 & lines;
    EXTI_CPUPR1 = pending;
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

void chipsharp_isr_irq10(void)
{
    changed(1u << 4);
}

void chipsharp_isr_irq23(void)
{
    changed(0x3e0u); // lines 5-9
}

void chipsharp_isr_irq40(void)
{
    changed(0xfc00u); // lines 10-15
}

// Line pin & 15 watches pin for the edges given (none: Unwatch), from now on: its flag from before is cleared. The line
// watching another pin (of another port) is a mistake, unless this is Unwatch, which then has nothing to do. SYSCFG's
// clock is on from start-up (stm32h743_runtime.c), and CPUIMR1 masks lines 0-15 after reset (0xFFC00000: the SVD's).
// A pin still analog (MODER 11, its reset) has its input off, so EXTI would never see it change: watching it makes it a
// floating input, as the F103's pins are after reset; an input or an output (EXTI sees what it drives) stays as it is.
static void watch(chipsharp_i32 pin, u32 rising, u32 falling)
{
    if (!STM32_IS_USABLE(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32H743VI has no pin {0} to watch: its pins "
            "are PA0-PA15 (0-15) but PA13 and PA14, its debug port, PB0-PB15 (16-31), PC0-PC15 (32-47), PD0-PD15 (48-63) "
            "and PE0-PE15 (64-79). (Parameter 'pin')", pin, 0, 0, 0);
    }

    u32 line = (u32)pin & 15u;
    u32 bit = 1u << line;
    u32 port = (u32)pin >> 4; // SYSCFG_EXTICR's port codes: A 0000 to E 0100
    volatile u32 *exticr = (volatile u32 *)&SYSCFG_EXTICR1 + (line >> 2); // EXTICR1-4, four lines each
    u32 shift = 4u * (line & 3u);
    u32 mask = armv7m_mask();
    u32 mapped = (*exticr >> shift) & 0xfu;
    if ((EXTI_CPUIMR1 & bit) != 0 && mapped != port)
    {
        armv7m_unmask(mask);
        if (rising == 0 && falling == 0)
        {
            return;
        }

        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} cannot be watched while pin {1} is: the "
            "STM32H743VI watches one pin of each number at a time (EXTI line {2}). Unwatch pin {1} first.", pin,
            (chipsharp_i32)(16u * mapped + line), (chipsharp_i32)line, 0);
    }

    EXTI_CPUIMR1 &= ~bit;
    *exticr = (*exticr & ~(0xfu << shift)) | (port << shift);
    EXTI_RTSR1 = rising != 0 ? EXTI_RTSR1 | bit : EXTI_RTSR1 & ~bit;
    EXTI_FTSR1 = falling != 0 ? EXTI_FTSR1 | bit : EXTI_FTSR1 & ~bit;
    EXTI_CPUPR1 = bit;
    if (rising != 0 || falling != 0)
    {
        u32 field = 3u << (2u * line);
        if ((STM32_MODER(pin) & field) == field)
        {
            STM32_MODER(pin) &= ~field;
        }

        EXTI_CPUIMR1 |= bit;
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
