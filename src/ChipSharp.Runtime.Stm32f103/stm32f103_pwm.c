// ChipSharp runtime for the STM32F103C8: ChipSharp.Hardware.Pwm, on the four channels of TIM1 (the advanced timer),
// TIM2 and TIM3 (general-purpose ones) at the pins of their default mapping (AFIO_MAPR's TIM1_REMAP, TIM2_REMAP and
// TIM3_REMAP 00: DS5319 Table 5): TIM1's channels 1-4 on PA8-PA11 (pins 8-11), TIM2's on PA0-PA3 (0-3), TIM3's on PA6,
// PA7, PB0 and PB1 (6, 7, 16, 17). PA9 and PA10 are USART1's (the console) too, PA11 the USB port's D-, PA6 and PA7
// SPI1's MISO and MOSI: a PWM output there takes the pin from them. TIM4 is the runtime's alarm (stm32f103_runtime.c),
// so its pins (PB6-PB9) have no PWM. Each timer runs at one frequency, its channels' (a second pin at another frequency
// is a mistake while the first runs), and once nothing uses it, it stops and is free again.
//
// A timer counts 72 MHz (TIM1's PCLK2; TIM2's and TIM3's PCLK1 * 2: RM0008 7.2) divided by PSC + 1 up to its ARR, a
// period of up to 65536 counts: the smallest divider whose period holds the frequency's, so the most counts a period,
// the nearest frequency there is from 1 Hz to 36 MHz (1 kHz is 72000 counts of 1/72 us, divider 2: 36000 counts; a
// servo's 50 Hz 1440000 counts, divider 22: 65455 counts of 22/72 us). Each channel is PWM mode 1 (OCxM 110: RM0008
// 15.3.9), high from the period's start while the count is below its compare value (CCRx): the pulse, in counts; the
// compare values and ARR are preloaded (OCxPE, ARPE), so a new duty or pulse takes effect at the next period. TIM1 drives
// its outputs only with BDTR's MOE set, which the runtime sets with the first channel (RM0008 14.4.18); its
// complementary outputs stay off. The pin is an alternate-function push-pull output while it is a PWM output, a floating
// input again after Pwm.Stop, as after start-up. The CH32V003's runtime (ch32v003_pwm.c) does the same on the same
// timers, ST's under WCH's names.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: the channel at the frequency, low (duty 0)
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1 (a double, which it takes
//                                  apart in whole numbers)
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel (and, when it was the last, the timer) free
//   chipsharp_outputs_off          the program has failed (only in the build of a program that uses Pwm, whose failure
//                                  stop and fault handlers call it with interrupts off): every PWM pin a push-pull output
//                                  driven low, its channel off, every timer stopped

#include "stm32f103_chip.h"

#define COUNTS_PER_MICROSECOND 72u
#define FREQUENCY_MAX 36000000
#define TIMERS 3u
#define CHANNELS 12u

// A timer's registers from its base (TIM1's, TIM2's and TIM3's are at the same offsets: RM0008 14.4, 15.4)
#define REG(base, offset) (*(volatile u32 *)((base) + (offset)))
#define CR1 0u
#define EGR (TIM2_EGR_ADDRESS - TIM2_CR1_ADDRESS)
#define CCMR1 (TIM2_CCMR1_Output_ADDRESS - TIM2_CR1_ADDRESS)
#define CCER (TIM2_CCER_ADDRESS - TIM2_CR1_ADDRESS)
#define PSC (TIM2_PSC_ADDRESS - TIM2_CR1_ADDRESS)
#define ARR (TIM2_ARR_ADDRESS - TIM2_CR1_ADDRESS)
#define CCR1 (TIM2_CCR1_ADDRESS - TIM2_CR1_ADDRESS)

// A channel's 8 bits of CCMR1 or CCMR2: OCxM 110 (PWM mode 1) and OCxPE
#define PWM_MODE_1 (6u << TIM2_CCMR1_Output_OC1M_POS | TIM2_CCMR1_Output_OC1PE_MASK)

// The pins of the channels: TIM1's 1 to 4, TIM2's, TIM3's.
static const u8 channel_pins[CHANNELS] = {
    STM32F103C8_TIM1_CH1_PIN, STM32F103C8_TIM1_CH2_PIN, STM32F103C8_TIM1_CH3_PIN, STM32F103C8_TIM1_CH4_PIN,
    STM32F103C8_TIM2_CH1_ETR_PIN, STM32F103C8_TIM2_CH2_PIN, STM32F103C8_TIM2_CH3_PIN, STM32F103C8_TIM2_CH4_PIN,
    STM32F103C8_TIM3_CH1_PIN, STM32F103C8_TIM3_CH2_PIN, STM32F103C8_TIM3_CH3_PIN, STM32F103C8_TIM3_CH4_PIN,
};

// The frequency each timer runs at for its channels in in_use (bit n for the table's channel n), 0 when it runs for
// none; its divider, PSC + 1.
static chipsharp_i32 frequency[TIMERS];
static u32 divider[TIMERS];
static u32 in_use;

// The table's channel (0-11) of a PWM pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
#if defined(STM32F103_USB_CONSOLE)
    // the console on the USB port (stm32f103_usb.c): PA11 is its D-, which TIM1's channel 4 would take from it
    if (pin == STM32F103C8_USBDM_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} (PA11) is not a PWM pin on a board whose console is "
            "the USB port: it is the port's D-. The PWM pins are 8-10 (PA8-PA10), TIM1's channels 1 to 3; 0-3 (PA0-PA3), "
            "TIM2's; and 6 (PA6), 7 (PA7), 16 (PB0) and 17 (PB1), TIM3's. (Parameter 'pin')", pin, 0, 0, 0);
    }
#endif
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (pin == channel_pins[channel])
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not a PWM pin: on the STM32F103C8 they are 8-11 "
        "(PA8-PA11), TIM1's channels 1 to 4; 0-3 (PA0-PA3), TIM2's; and 6 (PA6), 7 (PA7), 16 (PB0) and 17 (PB1), "
        "TIM3's. (Parameter 'pin')", pin, 0, 0, 0);
}

// The timer of a channel: 0 TIM1, 1 TIM2, 2 TIM3; its channels' bits in in_use.
static u32 timer_of(u32 channel)
{
    return channel / 4u;
}

static u32 channels_of(u32 timer)
{
    return 0xfu << (4u * timer);
}

static u32 base_of(u32 timer)
{
    return timer == 0 ? TIM1_CR1_ADDRESS : timer == 1 ? TIM2_CR1_ADDRESS : TIM3_CR1_ADDRESS;
}

// The channel's number on its timer, 0 to 3.
static u32 number_of(u32 channel)
{
    return channel & 3u;
}

// The channel's 8 bits of CCMR1 (channels 1 and 2) or CCMR2 (3 and 4) set to mode; its output (CCxE) on or off.
static void set_channel(u32 channel, u32 mode, u32 on)
{
    u32 base = base_of(timer_of(channel));
    u32 number = number_of(channel);
    u32 shift = 8u * (number & 1u);
    volatile u32 *control = &REG(base, CCMR1 + 4u * (number >> 1));
    *control = (*control & ~(0xffu << shift)) | (mode << shift);
    u32 enable = TIM2_CCER_CC1E_MASK << (4u * number);
    REG(base, CCER) = on != 0 ? REG(base, CCER) | enable : REG(base, CCER) & ~enable;
}

static void set_compare(u32 channel, u32 counts)
{
    REG(base_of(timer_of(channel)), CCR1 + 4u * number_of(channel)) = counts;
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 hertz)
{
    u32 channel = channel_of(pin);
    if (hertz < 1 || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32F103C8 cannot make a PWM frequency of {0} "
            "Hz: its timers make 1 Hz to 36 MHz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 timer = timer_of(channel);
    u32 others = in_use & channels_of(timer) & ~(1u << channel);
    if (others != 0 && hertz != frequency[timer])
    {
        u32 other = 4u * timer;
        while ((others & (1u << other)) == 0)
        {
            other++;
        }

        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} shares TIM{3} with pin {1}, which runs at "
            "{2} Hz: a timer's pins have one frequency. Give both the same, or stop pin {1} first.", pin,
            channel_pins[other], frequency[timer], (chipsharp_i32)timer + 1);
    }

    u32 base = base_of(timer);
    u32 mask = armv7m_mask();
    if (others == 0)
    {
        if (timer == 0)
        {
            RCC_APB2ENR |= RCC_APB2ENR_TIM1EN_MASK;
        }
        else
        {
            RCC_APB1ENR |= timer == 1 ? RCC_APB1ENR_TIM2EN_MASK : RCC_APB1ENR_TIM3EN_MASK;
        }

        // counts of 72 MHz / d a period, the fewest d that fit in 65536
        u32 f = (u32)hertz;
        u32 d = (STM32_TIMER_HZ / f + 65535u) / 65536u;
        if (d == 0)
        {
            d = 1;
        }

        u32 counts = (STM32_TIMER_HZ / d + f / 2u) / f;
        if (counts > 65536u)
        {
            counts = 65536u;
        }

        if (counts < 2u)
        {
            counts = 2u;
        }

        REG(base, CR1) = TIM2_CR1_ARPE_MASK;
        REG(base, PSC) = d - 1u;
        REG(base, ARR) = counts - 1u;
        REG(base, EGR) = TIM2_EGR_UG_MASK; // loads the divider and ARR, the count from 0
        if (timer == 0)
        {
            TIM1_BDTR = TIM1_BDTR_MOE_MASK;
        }

        REG(base, CR1) = TIM2_CR1_ARPE_MASK | TIM2_CR1_CEN_MASK;
        frequency[timer] = hertz;
        divider[timer] = d;
    }

    set_compare(channel, 0);
    set_channel(channel, PWM_MODE_1, 1);
    stm32_configure(pin, STM32_CFG_ALTERNATE_FAST); // the timer drives the pin from now on
    in_use |= 1u << channel;
    armv7m_unmask(mask);
}

// The table's channel of a PWM output, else a failure.
static u32 output_of(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    if ((in_use & (1u << channel)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} is not a PWM output: call Pwm.Output({0}, "
            "frequency) first.", pin, 0, 0, 0);
    }

    return channel;
}

// The counts of the channel's period, ARR + 1.
static u32 period_of(u32 channel)
{
    return REG(base_of(timer_of(channel)), ARR) + 1u;
}

// counts of the period high: as long as the period or longer keeps the pin high (a compare value above ARR); 0, low.
static void set_high(u32 channel, u32 counts)
{
    u32 period = period_of(channel);
    set_compare(channel, counts >= period ? (period > 0xffffu ? 0xffffu : period) : counts);
}

// duty * counts, rounded, from the double's bits: duty is 0 to 1, its 53-bit mantissa m (with the leading 1) times
// 2^(exponent - 1075). Done in whole numbers, as the CH32V003's runtime does: the Cortex-M3 has no FPU, and compiler-rt's
// __aeabi_dmul and __aeabi_dadd would take 3 KB of flash for it. m's top 32 bits are enough (a part in 2^32), and times a
// period's 65536 counts at most they fit in 64 bits.
static u32 part_of(u64 bits, u32 counts)
{
    u32 exponent = (u32)(bits >> 52) & 0x7ffu;
    if (exponent < 1023u - 32u)
    {
        return 0; // 0, -0, or below 2^-32 of the period
    }

    u32 top = (u32)(((bits & 0xfffffffffffffull) | (1ull << 52)) >> 21);
    u32 shift = 1075u - 21u - exponent; // 31 (duty 1) to 63
    return (u32)(((u64)top * counts + (1ull << (shift - 1u))) >> shift);
}

void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    u32 channel = output_of(pin);
    union
    {
        chipsharp_f64 value;
        u64 bits;
    } number = {duty};
    // 0 to 1, as bits: up to 1.0's (0x3ff0...), or -0; not NaN, not below 0
    if (number.bits > 0x3ff0000000000000ull && number.bits != 0x8000000000000000ull)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A duty cycle is from 0 (always low) to 1 "
            "(always high). (Parameter 'duty')", 0, 0, 0, 0);
    }

    set_high(channel, part_of(number.bits, period_of(channel)));
}

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    u32 channel = output_of(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than none: "
            "it is 0 (always low) or more. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // 72 counts of 72 MHz a microsecond, over the divider, rounded; no period is longer than 59 s (2^32 counts)
    u32 d = divider[timer_of(channel)];
    u32 us = (u32)microseconds > 0x38e38e3u ? 0x38e38e3u : (u32)microseconds;
    set_high(channel, (us * COUNTS_PER_MICROSECOND + d / 2u) / d);
}

// The pin lets go first (an input, as after start-up), then the timer lets go of it; the last channel stops the timer.
void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    u32 channel = output_of(pin);
    u32 timer = timer_of(channel);
    u32 mask = armv7m_mask();
    stm32_configure(pin, STM32_CFG_FLOATING);
    set_channel(channel, 0, 0);
    in_use &= ~(1u << channel);
    if ((in_use & channels_of(timer)) == 0)
    {
        REG(base_of(timer), CR1) = 0;
        if (timer == 0)
        {
            TIM1_BDTR = 0;
        }

        frequency[timer] = 0;
    }

    armv7m_unmask(mask);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop and the fault handlers call this, with interrupts off, in the build of a
// program that uses Pwm: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by its port from now on: ODR's
// bit cleared first (BRR), then the pin a push-pull output, which takes it from the timer at once, mid-pulse too; then
// the channel off and every timer stopped. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if ((in_use & (1u << channel)) != 0)
        {
            chipsharp_i32 pin = channel_pins[channel];
            STM32_BRR(pin) = 1u << ((u32)pin & 15u);
            stm32_configure(pin, STM32_CFG_OUTPUT_FOR(pin));
            set_channel(channel, 0, 0);
        }
    }

    for (u32 timer = 0; timer < TIMERS; timer++)
    {
        if (frequency[timer] != 0)
        {
            REG(base_of(timer), CR1) = 0;
            if (timer == 0)
            {
                TIM1_BDTR = 0;
            }

            frequency[timer] = 0;
        }
    }

    in_use = 0;
}
#endif
