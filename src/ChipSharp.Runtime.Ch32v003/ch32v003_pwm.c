// ChipSharp runtime for the WCH CH32V003: ChipSharp.Hardware.Pwm, on the channels of TIM1 (the advanced timer) and TIM2
// (the general-purpose one) at the pins of their default mapping (AFIO_PCFR1's TIM1_RM and TIM2_RM 00: DS Table 2-2):
// TIM1's channel 1 on PD2 (pin 26), 2 on PA1 (1, the evaluation board's crystal), 3 on PC3 (19), 4 on PC4 (20); TIM2's
// channel 1 on PD4 (28), 2 on PD3 (27), 3 on PC0 (16) (its channel 4 is PD7, NRST). SysTick keeps the runtime's time, so
// both timers are PWM's: each runs at one frequency, its channels' (a second pin at another frequency is a mistake while
// the first runs), and once nothing uses it, it stops and is free again.
//
// A timer counts HCLK (48 MHz: PCLK1 and PCLK2 are HCLK) divided by PSC + 1 up to its ATRLR, a period of up to 65536
// counts: the smallest divider whose period holds the frequency's, so the most counts a period, the nearest frequency
// there is from 1 Hz to 24 MHz (1 kHz is 48000 counts of 1/48 us; a servo's 50 Hz 64000 counts of 15/48 us). Each
// channel is PWM mode 1 (OCxM 110), high from the period's start while the count is below its compare value (CHxCVR):
// the pulse, in counts; the compare values and ATRLR are preloaded (OCxPE, ARPE), so a new duty or pulse takes effect at
// the next period. TIM1 drives its outputs only with BDTR's MOE set, which the runtime sets with the first channel
// (RM 10: the advanced timer's outputs are off until then); its complementary outputs stay off. The pin is an
// alternate-function push-pull output while it is a PWM output, a floating input again after Pwm.Stop, as after start-up.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: the channel at the frequency, low (duty 0)
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1 (a double, which it
//                                  takes apart in whole numbers: RV32EC has no float)
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel (and, when it was the last, the timer) free
//   chipsharp_outputs_off          the program has failed (only in the build of a program that uses Pwm, whose failure
//                                  stop calls it with interrupts off): every PWM pin a push-pull output driven low, its
//                                  channel off, both timers stopped

#include "chipsharp_hardware.h"
#include "ch32v003_chip.h"

#define TIMER_HZ 48000000u
#define COUNTS_PER_MICROSECOND 48u
#define FREQUENCY_MAX 24000000
#define CHANNELS 7u
#define TIM1_CHANNELS 4u

// A timer's registers from its base (TIM1's and TIM2's are at the same offsets: RM 10.4, 11.4)
#define REG(base, offset) (*(volatile u32 *)((base) + (offset)))
#define CTLR1 0u
#define SWEVGR (TIM1_SWEVGR_ADDRESS - TIM1_CTLR1_ADDRESS)
#define CHCTLR1 (TIM1_CHCTLR1_Output_ADDRESS - TIM1_CTLR1_ADDRESS)
#define CCER (TIM1_CCER_ADDRESS - TIM1_CTLR1_ADDRESS)
#define PSC (TIM1_PSC_ADDRESS - TIM1_CTLR1_ADDRESS)
#define ATRLR (TIM1_ATRLR_ADDRESS - TIM1_CTLR1_ADDRESS)
#define CH1CVR (TIM1_CH1CVR_ADDRESS - TIM1_CTLR1_ADDRESS)

// A channel's 8 bits of CHCTLR1 or CHCTLR2: OCxM 110 (PWM mode 1) and OCxPE
#define PWM_MODE_1 (6u << TIM1_CHCTLR1_Output_OC1M_POS | TIM1_CHCTLR1_Output_OC1PE_MASK)

// The pins of the channels: TIM1's 1 to 4, then TIM2's 1 to 3.
static const u8 channel_pins[CHANNELS] = {
    CH32V003_TIM1_CH1_PIN, CH32V003_TIM1_CH2_PIN, CH32V003_TIM1_CH3_PIN, CH32V003_TIM1_CH4_PIN,
    CH32V003_TIM2_CH1ETR_PIN, CH32V003_TIM2_CH2_PIN, CH32V003_TIM2_CH3_PIN,
};

// The frequency each timer runs at for its channels in in_use (bit n for the table's channel n), 0 when it runs for
// none; its divider, PSC + 1.
static chipsharp_i32 frequency[2];
static u32 divider[2];
static u8 in_use;

// The table's channel (0-6) of a PWM pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (pin == channel_pins[channel])
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not a PWM pin: on the CH32V003 they are 26 (PD2), "
        "1 (PA1), 19 (PC3) and 20 (PC4), TIM1's channels 1 to 4, and 28 (PD4), 27 (PD3) and 16 (PC0), TIM2's 1 to 3. "
        "(Parameter 'pin')", pin, 0, 0, 0);
}

static u32 timer_of(u32 channel)
{
    return channel < TIM1_CHANNELS ? 0u : 1u;
}

static u32 base_of(u32 timer)
{
    return timer == 0 ? TIM1_CTLR1_ADDRESS : TIM2_CTLR1_ADDRESS;
}

// The channel's number on its timer, 0 to 3.
static u32 number_of(u32 channel)
{
    return channel < TIM1_CHANNELS ? channel : channel - TIM1_CHANNELS;
}

// The channel's 8 bits of CHCTLR1 (channels 1 and 2) or CHCTLR2 (3 and 4) set to mode; its output (CCxE) on or off.
static void set_channel(u32 channel, u32 mode, u32 on)
{
    u32 base = base_of(timer_of(channel));
    u32 number = number_of(channel);
    u32 shift = 8u * (number & 1u);
    volatile u32 *control = &REG(base, CHCTLR1 + 4u * (number >> 1));
    *control = (*control & ~(0xffu << shift)) | (mode << shift);
    u32 enable = TIM1_CCER_CC1E_MASK << (4u * number);
    REG(base, CCER) = on != 0 ? REG(base, CCER) | enable : REG(base, CCER) & ~enable;
}

static void set_compare(u32 channel, u32 counts)
{
    REG(base_of(timer_of(channel)), CH1CVR + 4u * number_of(channel)) = counts;
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 hertz)
{
    u32 channel = channel_of(pin);
    if (hertz < 1 || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The CH32V003 cannot make a PWM frequency of {0} "
            "Hz: its timers make 1 Hz to 24 MHz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 timer = timer_of(channel);
    u32 first = timer == 0 ? 0u : TIM1_CHANNELS;
    u32 mine = timer == 0 ? 0x0fu : 0x70u;
    u32 others = in_use & mine & ~(1u << channel);
    if (others != 0 && hertz != frequency[timer])
    {
        u32 other = first;
        while ((others & (1u << other)) == 0)
        {
            other++;
        }

        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} shares TIM{3} with pin {1}, which runs at "
            "{2} Hz: a timer's pins have one frequency. Give both the same, or stop pin {1} first.", pin,
            channel_pins[other], frequency[timer], (chipsharp_i32)timer + 1);
    }

    u32 base = base_of(timer);
    u32 enabled = ch32_interrupts_off();
    if (others == 0)
    {
        if (timer == 0)
        {
            RCC_APB2PCENR |= RCC_APB2PCENR_TIM1EN_MASK;
        }
        else
        {
            RCC_APB1PCENR |= RCC_APB1PCENR_TIM2EN_MASK;
        }

        // counts of 48 MHz / d a period, the fewest d that fit in 65536
        u32 f = (u32)hertz;
        u32 d = (TIMER_HZ / f + 65535u) / 65536u;
        if (d == 0)
        {
            d = 1;
        }

        u32 counts = (TIMER_HZ / d + f / 2u) / f;
        if (counts > 65536u)
        {
            counts = 65536u;
        }

        if (counts < 2u)
        {
            counts = 2u;
        }

        REG(base, CTLR1) = TIM1_CTLR1_ARPE_MASK;
        REG(base, PSC) = d - 1u;
        REG(base, ATRLR) = counts - 1u;
        REG(base, SWEVGR) = TIM1_SWEVGR_UG_MASK; // loads the divider and ATRLR, the count from 0
        if (timer == 0)
        {
            TIM1_BDTR = TIM1_BDTR_MOE_MASK;
        }

        REG(base, CTLR1) = TIM1_CTLR1_ARPE_MASK | TIM1_CTLR1_CEN_MASK;
        frequency[timer] = hertz;
        divider[timer] = d;
    }

    set_compare(channel, 0);
    set_channel(channel, PWM_MODE_1, 1);
    ch32_configure(pin, CH32_CFG_ALTERNATE_FAST); // TIM drives the pin from now on
    in_use |= (u8)(1u << channel);
    ch32_interrupts_back(enabled);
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

// The counts of the channel's period, ATRLR + 1.
static u32 period_of(u32 channel)
{
    return REG(base_of(timer_of(channel)), ATRLR) + 1u;
}

// counts of the period high: as long as the period or longer keeps the pin high (a compare value above ATRLR); 0, low.
static void set_high(u32 channel, u32 counts)
{
    u32 period = period_of(channel);
    set_compare(channel, counts >= period ? (period > 0xffffu ? 0xffffu : period) : counts);
}

// duty * counts, rounded, from the double's bits: duty is 0 to 1, its 53-bit mantissa m (with the leading 1) times
// 2^(exponent - 1075). Done in whole numbers, as RV32EC has no float: the compiler's soft __muldf3 and __adddf3 alone
// would take 3 KB of the 16. m's top 32 bits are enough (a part in 2^32), and times a period's 65536 counts at most they
// fit in 64 bits.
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

    // 48 counts of 48 MHz a microsecond, over the divider, rounded; no period is longer than 89 s (2^32 counts of HCLK)
    u32 d = divider[timer_of(channel)];
    u32 us = (u32)microseconds > 0x5555555u ? 0x5555555u : (u32)microseconds;
    set_high(channel, (us * COUNTS_PER_MICROSECOND + d / 2u) / d);
}

// The pin lets go first (an input, as after start-up), then the timer lets go of it; the last channel stops the timer.
void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    u32 channel = output_of(pin);
    u32 timer = timer_of(channel);
    u32 enabled = ch32_interrupts_off();
    ch32_configure(pin, CH32_CFG_FLOATING);
    set_channel(channel, 0, 0);
    in_use &= (u8)~(1u << channel);
    if ((in_use & (timer == 0 ? 0x0fu : 0x70u)) == 0)
    {
        REG(base_of(timer), CTLR1) = 0;
        if (timer == 0)
        {
            TIM1_BDTR = 0;
        }

        frequency[timer] = 0;
    }

    ch32_interrupts_back(enabled);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop calls this, with interrupts off, in the build of a program that uses Pwm:
// only it has chipsharp_outputs_off.h). Each PWM pin is driven low by its port from now on: OUTDR's bit cleared first
// (BCR), then the pin a push-pull output, which takes it from the timer at once, mid-pulse too; then the channel off and
// both timers stopped. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if ((in_use & (1u << channel)) != 0)
        {
            chipsharp_i32 pin = channel_pins[channel];
            CH32_BCR(pin) = 1u << ((u32)pin & 7u);
            ch32_configure(pin, CH32_CFG_OUTPUT);
            set_channel(channel, 0, 0);
        }
    }

    for (u32 timer = 0; timer < 2u; timer++)
    {
        if (frequency[timer] != 0)
        {
            REG(base_of(timer), CTLR1) = 0;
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
