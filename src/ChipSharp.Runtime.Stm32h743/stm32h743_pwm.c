// ChipSharp runtime for the STM32H743VI: ChipSharp.Hardware.Pwm, on the four channels of TIM1 (the advanced timer),
// TIM2, TIM3 and TIM4 (general-purpose ones), at pins of this package (DS12110 Table 10): TIM1's channels 1-4 on PE9,
// PE11, PE13 and PE14 (pins 73, 75, 77, 78; AF1), TIM2's on PA0-PA3 (0-3; AF1), TIM3's on PA6, PA7, PB0 and PB1 (6, 7,
// 16, 17; AF2), TIM4's on PD12-PD15 (60-63; AF2). TIM1's channels are on PA8-PA11 too, but PA9 and PA10 are USART1's
// (the console) and PA11 the USB port's D-. PE13 and PE14 are SPI4's MISO and MOSI (bus 1) too, and on the WeAct board
// PE11, PE13 and PE14 its LCD's CS, D/C and MOSI; PA0-PA7, PB0 and PB1 are ADC1's inputs; PD12 and PD13 the WeAct
// board's QSPI flash's IO1 and IO3: a PWM output there takes the pin from them. TIM5 is the runtime's alarm
// (stm32h743_runtime.c); its pins, PA0-PA3 at AF2, are TIM2's here at AF1. Each timer runs at one frequency, its
// channels' (a second pin at another frequency is a mistake while the first runs), and once nothing uses it, it stops
// and is free again.
//
// A timer counts 200 MHz (TIM1's on APB2, TIM2-TIM4's on APB1: twice their 100 MHz, RCC_CFGR.TIMPRE 0 with the APB
// prescalers / 2; RM0433's rule for it NOT CONFIRMED, but TIMPRE 1 would give 200 MHz too) divided by PSC + 1 up to its
// ARR. TIM1, TIM3 and TIM4 count 16 bits, a period of up to 65536 counts: the smallest divider whose period holds the
// frequency's, so the most counts a period, the nearest frequency there is from 1 Hz to 100 MHz (1 kHz is 200000 counts
// of 5 ns, divider 4: 50000 counts; a servo's 50 Hz 4000000 counts, divider 62: 64516 counts of 310 ns). TIM2 counts 32
// bits (DS12110 Table 5), so its divider is always 1: 1 kHz is 200000 counts, 1 Hz 200000000. Each channel is PWM mode
// 1 (OCxM 0110, its fourth bit CCMR's bit 16 or 24: HAL's LL_TIM_OCMODE_PWM1), high from the period's start while the
// count is below its compare value (CCRx): the pulse, in counts; the compare values and ARR are preloaded (OCxPE,
// ARPE), so a new duty or pulse takes effect at the next period. TIM1 drives its outputs only with BDTR's MOE set
// (CMSIS's IS_TIM_BREAK_INSTANCE: TIM1, TIM8, TIM15-TIM17), which the runtime sets with the first channel; its break
// input stays off (BDTR.BKE 0) and its complementary outputs (CH1N-CH3N, PE10 among them, the WeAct board's
// backlight) off. ES0392 2.16.2 (a compare missed when CCR goes from ARR to 0) touches the toggle mode only, not PWM.
// The pin is an alternate-function push-pull output at its fastest (OSPEEDR 11: 100 MHz is a period of 10 ns) while
// it is a PWM output, an input with no pull after Pwm.Stop, as Pin.Input leaves one (the H743's reset leaves its pins
// analog, where IDR reads 0; the contract's Stop leaves an input, as the Blue Pill's does). The duty is worked out in
// doubles: the M7 has them in its FPU (fpv5-d16), where the Blue Pill's runtime takes the double apart in whole
// numbers. The Blue Pill's runtime (stm32f103_pwm.c) does the same on TIM1-TIM3, at 72 MHz.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: the channel at the frequency, low (duty 0)
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel (and, when it was the last, the timer)
//                                  free
//   stm32h743_pwm_off              the program has failed (stm32h743_adc.c's chipsharp_outputs_off, only in the build of
//                                  a program that uses Pwm or Dac, with interrupts off): every PWM pin a push-pull output
//                                  driven low, its channel off, every timer stopped

#include "stm32h743_chip.h"

#define COUNTS_PER_MICROSECOND (STM32_TIMER_HZ / 1000000u)
#define FREQUENCY_MAX 100000000
#define TIMERS 4u
#define CHANNELS 16u
#define TIM2_TIMER 1u // the table's timer that counts 32 bits

// The longest pulse worked out, microseconds: 20 s, longer than any period (1 s at 1 Hz); its 4000000000 counts, and
// half the largest divider (3052, 1 Hz on 16 bits) to round, fit in 32 bits
#define PULSE_MOST 20000000u

// The alternate functions of the timers' pins (DS12110 Table 10): TIM1's and TIM2's, TIM3's and TIM4's
#define AF_TIM1_TIM2 1u
#define AF_TIM3_TIM4 2u

// A timer's registers from its base (TIM1's to TIM4's are at the same offsets: CMSIS's TIM_TypeDef)
#define REG(base, offset) (*(volatile u32 *)((base) + (offset)))
#define CR1 0u
#define EGR (TIM2_EGR_ADDRESS - TIM2_CR1_ADDRESS)
#define CCMR1 (TIM2_CCMR1_Output_ADDRESS - TIM2_CR1_ADDRESS)
#define CCER (TIM2_CCER_ADDRESS - TIM2_CR1_ADDRESS)
#define PSC (TIM2_PSC_ADDRESS - TIM2_CR1_ADDRESS)
#define ARR (TIM2_ARR_ADDRESS - TIM2_CR1_ADDRESS)
#define CCR1 (TIM2_CCR1_ADDRESS - TIM2_CR1_ADDRESS)

// A channel's 8 bits of CCMR1 or CCMR2: OCxM's low three bits 110 (PWM mode 1, the fourth 0) and OCxPE; the fourth,
// channel 1's (bit 16; channel 2's 8 bits higher)
#define PWM_MODE_1 (6u << TIM2_CCMR1_Output_OC1M_POS | TIM2_CCMR1_Output_OC1PE_MASK)
#define MODE_BIT_3 TIM2_CCMR1_Output_OC1M_3_MASK

// The pins of the channels: TIM1's 1 to 4, TIM2's, TIM3's, TIM4's.
static const u8 channel_pins[CHANNELS] = {
    STM32H743VI_PIN_PE9, STM32H743VI_PIN_PE11, STM32H743VI_PIN_PE13, STM32H743VI_PIN_PE14,
    STM32H743VI_PIN_PA0, STM32H743VI_PIN_PA1, STM32H743VI_PIN_PA2, STM32H743VI_PIN_PA3,
    STM32H743VI_PIN_PA6, STM32H743VI_PIN_PA7, STM32H743VI_PIN_PB0, STM32H743VI_PIN_PB1,
    STM32H743VI_PIN_PD12, STM32H743VI_PIN_PD13, STM32H743VI_PIN_PD14, STM32H743VI_PIN_PD15,
};

static const u32 timer_bases[TIMERS] = { TIM1_CR1_ADDRESS, TIM2_CR1_ADDRESS, TIM3_CR1_ADDRESS, TIM4_CR1_ADDRESS };

// The frequency each timer runs at for its channels in in_use (bit n for the table's channel n), 0 when it runs for
// none; its divider, PSC + 1.
static chipsharp_i32 frequency[TIMERS];
static u32 divider[TIMERS];
static u32 in_use;

// The table's channel (0-15) of a PWM pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (pin == channel_pins[channel])
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not a PWM pin: on the STM32H743VI they are 73 "
        "(PE9), 75 (PE11), 77 (PE13) and 78 (PE14), TIM1's channels 1 to 4; 0-3 (PA0-PA3), TIM2's; 6 (PA6), 7 (PA7), "
        "16 (PB0) and 17 (PB1), TIM3's; and 60-63 (PD12-PD15), TIM4's. (Parameter 'pin')", pin, 0, 0, 0);
}

// The timer of a channel: 0 TIM1, 1 TIM2, 2 TIM3, 3 TIM4; its channels' bits in in_use.
static u32 timer_of(u32 channel)
{
    return channel / 4u;
}

static u32 channels_of(u32 timer)
{
    return 0xfu << (4u * timer);
}

// The channel's number on its timer, 0 to 3.
static u32 number_of(u32 channel)
{
    return channel & 3u;
}

// The timer's clock on (TIM1's on APB2, the others' on APB1), read back so that it is on before its registers are
// written.
static void clock_on(u32 timer)
{
    if (timer == 0)
    {
        RCC_APB2ENR |= RCC_APB2ENR_TIM1EN_MASK;
        (void)RCC_APB2ENR;
    }
    else
    {
        RCC_APB1LENR |= timer == 1 ? RCC_APB1LENR_TIM2EN_MASK
            : timer == 2 ? RCC_APB1LENR_TIM3EN_MASK : RCC_APB1LENR_TIM4EN_MASK;
        (void)RCC_APB1LENR;
    }
}

// The channel's 8 bits of CCMR1 (channels 1 and 2) or CCMR2 (3 and 4) and its OCxM's fourth bit set to mode; its
// output (CCxE) on or off.
static void set_channel(u32 channel, u32 mode, u32 on)
{
    u32 base = timer_bases[timer_of(channel)];
    u32 number = number_of(channel);
    u32 shift = 8u * (number & 1u);
    volatile u32 *control = &REG(base, CCMR1 + 4u * (number >> 1));
    *control = (*control & ~((0xffu | MODE_BIT_3) << shift)) | (mode << shift);
    u32 enable = TIM2_CCER_CC1E_MASK << (4u * number);
    REG(base, CCER) = on != 0 ? REG(base, CCER) | enable : REG(base, CCER) & ~enable;
}

static void set_compare(u32 channel, u32 counts)
{
    REG(timer_bases[timer_of(channel)], CCR1 + 4u * number_of(channel)) = counts;
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 hertz)
{
    u32 channel = channel_of(pin);
    if (hertz < 1 || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32H743VI cannot make a PWM frequency of "
            "{0} Hz: its timers make 1 Hz to 100 MHz. (Parameter 'frequency')", hertz, 0, 0, 0);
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

    u32 base = timer_bases[timer];
    u32 mask = armv7m_mask();
    if (others == 0)
    {
        clock_on(timer);

        // counts of 200 MHz / d a period: TIM2's 32 bits hold every period with d 1, the others' 16 bits with the fewest
        // d that fit in 65536
        u32 f = (u32)hertz;
        u32 d = timer == TIM2_TIMER ? 1u : (STM32_TIMER_HZ / f + 65535u) / 65536u;
        if (d == 0)
        {
            d = 1;
        }

        u32 counts = (STM32_TIMER_HZ / d + f / 2u) / f;
        if (timer != TIM2_TIMER && counts > 65536u)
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
    // the timer drives the pin from now on
    stm32_alternate(pin, timer < 2u ? AF_TIM1_TIM2 : AF_TIM3_TIM4, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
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
    return REG(timer_bases[timer_of(channel)], ARR) + 1u;
}

// counts of the period high: as long as the period or longer keeps the pin high (a compare value above ARR, which
// TIM1's, TIM3's and TIM4's 16-bit CCRx hold up to 0xFFFF); 0, low.
static void set_high(u32 channel, u32 counts)
{
    u32 period = period_of(channel);
    u32 most = timer_of(channel) == TIM2_TIMER ? 0xffffffffu : 0xffffu;
    set_compare(channel, counts >= period ? (period > most ? most : period) : counts);
}

void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    u32 channel = output_of(pin);
    // 0 to 1 (-0 too); not NaN, which no comparison holds for
    if (!(duty >= 0.0 && duty <= 1.0))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A duty cycle is from 0 (always low) to 1 "
            "(always high). (Parameter 'duty')", 0, 0, 0, 0);
    }

    // duty * counts, rounded: 200000000 counts at most, exact in a double
    u32 period = period_of(channel);
    set_high(channel, (u32)(duty * period + 0.5));
}

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    u32 channel = output_of(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than none: "
            "it is 0 (always low) or more. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // 200 counts of 200 MHz a microsecond, over the divider, rounded
    u32 d = divider[timer_of(channel)];
    u32 us = (u32)microseconds > PULSE_MOST ? PULSE_MOST : (u32)microseconds;
    set_high(channel, (us * COUNTS_PER_MICROSECOND + d / 2u) / d);
}

// The pin lets go first (an input with no pull), then the timer lets go of it; the last channel stops the timer.
void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    u32 channel = output_of(pin);
    u32 timer = timer_of(channel);
    u32 mask = armv7m_mask();
    stm32_mode(pin, STM32_MODE_INPUT);
    stm32_pull(pin, STM32_PULL_NONE);
    set_channel(channel, 0, 0);
    in_use &= ~(1u << channel);
    if ((in_use & channels_of(timer)) == 0)
    {
        REG(timer_bases[timer], CR1) = 0;
        if (timer == 0)
        {
            TIM1_BDTR = 0;
        }

        frequency[timer] = 0;
    }

    armv7m_unmask(mask);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (stm32h743_adc.c's chipsharp_outputs_off calls this, with interrupts off, in the build of a
// program that uses Pwm or Dac: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by its port from now on:
// ODR's bit cleared first (BSRR's reset bit), then the pin a push-pull output, which takes it from the timer at once,
// mid-pulse too; then the channel off and every timer stopped. A second call finds nothing left on.
void stm32h743_pwm_off(void)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if ((in_use & (1u << channel)) != 0)
        {
            chipsharp_i32 pin = channel_pins[channel];
            STM32_BSRR(pin) = 1u << (16u + STM32_BIT(pin));
            STM32_OTYPER(pin) &= ~STM32_MASK(pin);
            stm32_mode(pin, STM32_MODE_OUTPUT);
            set_channel(channel, 0, 0);
        }
    }

    for (u32 timer = 0; timer < TIMERS; timer++)
    {
        if (frequency[timer] != 0)
        {
            REG(timer_bases[timer], CR1) = 0;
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
