// ChipSharp runtime for the nRF52840: ChipSharp.Hardware.Pwm, on the four channels of each of PWM0-PWM3 (PS "PWM"),
// sixteen outputs on any pins (PSEL.OUT[n] routes a channel to any GPIO). Each instance runs at one frequency, its
// channels': a pin at a frequency takes a free channel of an instance already at that frequency, else an instance of
// its own, so that four frequencies run at a time; once nothing uses an instance, it stops and is free again.
//
// An instance counts PWM_CLK, 16 MHz / 2^PRESCALER (PRESCALER 0 to 7: 16 MHz to 125 kHz), up from 0 to COUNTERTOP (3
// to 32767, 15 bits), a period of COUNTERTOP counts (MODE Up): the smallest prescaler whose period holds the
// frequency's, so the most counts a period, the nearest frequency there is from 4 Hz to 5.33 MHz (1 kHz is 16000 counts
// of 1/16 us; a servo's 50 Hz 20000 counts of 1 us, prescaler 4). Each channel's compare value comes from RAM through
// EasyDMA: a sequence of four 16-bit words, one a channel (DECODER's LOAD Individual), loaded once a period (SEQ[0].CNT
// 4, REFRESH 0), whose last values hold after it ends; a word is the count the output is high from the period's start
// (bits 14-0) with bit 15 set, the polarity that starts the period high and falls at the count (as Adafruit's nRF52
// core writes its duties: value | bit(15)). A new duty or pulse is written into the RAM words and the sequence started
// again (SEQSTART[0]): it takes effect at the next period. The pin is a push-pull output driving low (its idle level,
// while the PWM is stopped) while it is a PWM output, an input again after Pwm.Stop, as after start-up.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: the channel at the frequency, low (duty 0)
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1 (a double, which it
//                                  takes apart in whole numbers)
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel (and, when it was the last, the
//                                  instance) free
//   chipsharp_outputs_off          the program has failed (only in the build of a program that uses Pwm, whose failure
//                                  stop and fault handlers call it with interrupts off): every PWM pin the GPIO's output
//                                  driven low, every instance stopped and off

#include "nrf52840_chip.h"

#define FREQUENCY_MIN 4
#define FREQUENCY_MAX 5333333
#define INSTANCES 4u
#define CHANNELS 4u
#define TOP_MAX 32767u
#define TOP_MIN 3u
#define POLARITY 0x8000u

// An instance's registers from its base (PWM0's offsets; PWM1-PWM3 are the same peripheral at other bases)
#define REG(base, offset) (*(volatile u32 *)((base) + (offset)))
#define OFFSET(name) (name##_ADDRESS - PWM0_TASKS_STOP_ADDRESS + 4u)
#define TASKS_STOP OFFSET(PWM0_TASKS_STOP)
#define TASKS_SEQSTART0 OFFSET(PWM0_TASKS_SEQSTART0)
#define EVENTS_STOPPED OFFSET(PWM0_EVENTS_STOPPED)
#define SHORTS OFFSET(PWM0_SHORTS)
#define INTENCLR OFFSET(PWM0_INTENCLR)
#define ENABLE OFFSET(PWM0_ENABLE)
#define MODE OFFSET(PWM0_MODE)
#define COUNTERTOP OFFSET(PWM0_COUNTERTOP)
#define PRESCALER OFFSET(PWM0_PRESCALER)
#define DECODER OFFSET(PWM0_DECODER)
#define LOOP OFFSET(PWM0_LOOP)
#define SEQ0_PTR OFFSET(PWM0_SEQ0_PTR)
#define SEQ0_CNT OFFSET(PWM0_SEQ0_CNT)
#define SEQ0_REFRESH OFFSET(PWM0_SEQ0_REFRESH)
#define SEQ0_ENDDELAY OFFSET(PWM0_SEQ0_ENDDELAY)
#define PSEL_OUT0 OFFSET(PWM0_PSEL_OUT0)

// The instances' bases, PWM0, PWM1, PWM2, PWM3 (PS "Memory", Instantiation): each TASKS_STOP is at 0x004
static const u32 bases[INSTANCES] = {
    PWM0_TASKS_STOP_ADDRESS - 4u, PWM1_TASKS_STOP_ADDRESS - 4u, PWM2_TASKS_STOP_ADDRESS - 4u,
    PWM3_TASKS_STOP_ADDRESS - 4u,
};

// Each instance's sequence in RAM (EasyDMA's), a word a channel; its frequency (0: free), PRESCALER and COUNTERTOP; the
// pin of each channel (-1 for none)
static volatile u16 values[INSTANCES][CHANNELS];
static chipsharp_i32 frequency[INSTANCES];
static u32 prescaler[INSTANCES];
static u32 top[INSTANCES];
static chipsharp_i32 pins[INSTANCES][CHANNELS] = {
    {-1, -1, -1, -1}, {-1, -1, -1, -1}, {-1, -1, -1, -1}, {-1, -1, -1, -1},
};

// The instance and channel of a PWM pin, instance * 4 + channel; -1 when it is none.
static chipsharp_i32 output_of(chipsharp_i32 pin)
{
    for (u32 i = 0; i < INSTANCES * CHANNELS; i++)
    {
        if (pins[i / CHANNELS][i % CHANNELS] == pin)
        {
            return (chipsharp_i32)i;
        }
    }

    return -1;
}

static u32 channels_in_use(u32 instance)
{
    u32 used = 0;
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        used += pins[instance][channel] >= 0 ? 1u : 0u;
    }

    return used;
}

// The sequence started again: the instance loads the words at its next period.
static void reload(u32 instance)
{
    REG(bases[instance], TASKS_SEQSTART0) = 1u;
}

// The channel lets go of its pin (an input again, as after start-up); the last channel stops the instance.
static void release(u32 instance, u32 channel)
{
    u32 base = bases[instance];
    chipsharp_i32 pin = pins[instance][channel];
    REG(base, PSEL_OUT0 + 4u * channel) = NRF52840_PSEL_DISCONNECTED;
    nrf_configure(pin, NRF_CNF_INPUT);
    pins[instance][channel] = -1;
    values[instance][channel] = POLARITY;
    if (channels_in_use(instance) == 0)
    {
        // STOPPED within a period (at most 32767 counts of 125 kHz: 262 ms), then off
        NRF_CLEAR(REG(base, EVENTS_STOPPED));
        REG(base, TASKS_STOP) = 1u;
        u64 from = armv7m_microseconds();
        while (REG(base, EVENTS_STOPPED) == 0 && armv7m_microseconds() - from < 300000u)
        {
        }

        NRF_CLEAR(REG(base, EVENTS_STOPPED));
        REG(base, ENABLE) = 0;
        frequency[instance] = 0;
    }
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 hertz)
{
    if (!NRF_IS_USABLE(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be a PWM output: the nRF52840 has no such "
            "pin to give it (P0.00-P0.31 are 0-31, P1.00-P1.15 32-47). (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The nRF52840 cannot make a PWM frequency of "
            "{0} Hz: its PWM instances make 4 Hz to 5333333 Hz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 mask = armv7m_mask();
    chipsharp_i32 was = output_of(pin);
    if (was >= 0)
    {
        release((u32)was / CHANNELS, (u32)was % CHANNELS);
    }

    // an instance at this frequency with a free channel, else a free instance
    u32 instance = INSTANCES;
    for (u32 i = 0; i < INSTANCES && instance == INSTANCES; i++)
    {
        if (frequency[i] == hertz && channels_in_use(i) < CHANNELS)
        {
            instance = i;
        }
    }

    for (u32 i = 0; i < INSTANCES && instance == INSTANCES; i++)
    {
        if (frequency[i] == 0)
        {
            instance = i;
        }
    }

    if (instance == INSTANCES)
    {
        armv7m_unmask(mask);
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} cannot be a PWM output at {1} Hz: the "
            "nRF52840's four PWM instances each run at one frequency, and all four run at others or have no channel "
            "left. Stop an output first.", pin, hertz, 0, 0);
    }

    u32 base = bases[instance];
    if (frequency[instance] == 0)
    {
        // the smallest prescaler whose period of counts fits in COUNTERTOP's 15 bits
        u32 f = (u32)hertz;
        u32 p = 0;
        while (p < 7u && (NRF_PCLK_HZ >> p) / f > TOP_MAX)
        {
            p++;
        }

        u32 counts = ((NRF_PCLK_HZ >> p) + f / 2u) / f;
        counts = counts > TOP_MAX ? TOP_MAX : counts < TOP_MIN ? TOP_MIN : counts;
        REG(base, ENABLE) = PWM0_ENABLE_ENABLE_Enabled;
        REG(base, INTENCLR) = 0xffffffffu;
        REG(base, SHORTS) = 0;
        REG(base, MODE) = PWM0_MODE_UPDOWN_Up;
        REG(base, PRESCALER) = p;
        REG(base, COUNTERTOP) = counts;
        REG(base, DECODER) = PWM0_DECODER_LOAD_Individual | PWM0_DECODER_MODE_RefreshCount;
        REG(base, LOOP) = 0;
        for (u32 channel = 0; channel < CHANNELS; channel++)
        {
            values[instance][channel] = POLARITY;
            REG(base, PSEL_OUT0 + 4u * channel) = NRF52840_PSEL_DISCONNECTED;
        }

        REG(base, SEQ0_PTR) = (u32)(__UINTPTR_TYPE__)&values[instance][0];
        REG(base, SEQ0_CNT) = CHANNELS;
        REG(base, SEQ0_REFRESH) = 0;
        REG(base, SEQ0_ENDDELAY) = 0;
        frequency[instance] = hertz;
        prescaler[instance] = p;
        top[instance] = counts;
    }

    u32 channel = 0;
    while (pins[instance][channel] >= 0)
    {
        channel++;
    }

    // the pin low while it waits (the PWM's idle level), then the channel's
    NRF_OUTCLR(pin) = NRF_MASK(pin);
    nrf_configure(pin, NRF_CNF_OUTPUT);
    values[instance][channel] = POLARITY;
    REG(base, PSEL_OUT0 + 4u * channel) = (u32)pin;
    pins[instance][channel] = pin;
    reload(instance);
    armv7m_unmask(mask);
}

// The instance and channel of a PWM output, else a failure.
static u32 used_output(chipsharp_i32 pin)
{
    chipsharp_i32 at = output_of(pin);
    if (at < 0 || pin < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} is not a PWM output: call "
            "Pwm.Output({0}, frequency) first.", pin, 0, 0, 0);
    }

    return (u32)at;
}

// counts of the period high: as long as the period or longer keeps the pin high (a compare at COUNTERTOP is never
// reached); 0, low.
static void set_high(u32 at, u32 counts)
{
    u32 instance = at / CHANNELS;
    u32 limit = top[instance];
    u32 mask = armv7m_mask();
    values[instance][at % CHANNELS] = (u16)(POLARITY | (counts >= limit ? limit : counts));
    reload(instance);
    armv7m_unmask(mask);
}

// duty * counts, rounded, from the double's bits: duty is 0 to 1, its 53-bit mantissa m (with the leading 1) times
// 2^(exponent - 1075). In whole numbers, as the Blue Pill's runtime does: the M4F's FPU has floats but not doubles, and
// compiler-rt's __aeabi_dmul and __aeabi_dadd would take 3 KB of flash for it. m's top 32 bits are enough (a part in
// 2^32), and times a period's 32767 counts at most they fit in 64 bits.
static u32 part_of(u64 bits, u32 counts)
{
    u32 exponent = (u32)(bits >> 52) & 0x7ffu;
    if (exponent < 1023u - 32u)
    {
        return 0; // 0, -0, or below 2^-32 of the period
    }

    u32 high = (u32)(((bits & 0xfffffffffffffull) | (1ull << 52)) >> 21);
    u32 shift = 1075u - 21u - exponent; // 31 (duty 1) to 63
    return (u32)(((u64)high * counts + (1ull << (shift - 1u))) >> shift);
}

void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    u32 at = used_output(pin);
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

    set_high(at, part_of(number.bits, top[at / CHANNELS]));
}

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    u32 at = used_output(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none: it is 0 (always low) or more. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // 16 counts of 16 MHz a microsecond, over 2^PRESCALER, rounded; no period is longer than 262 ms
    u32 p = prescaler[at / CHANNELS];
    u32 us = (u32)microseconds > 1000000u ? 1000000u : (u32)microseconds;
    u32 counts = p == 0 ? us * 16u : ((us * 16u) + (1u << (p - 1u))) >> p;
    set_high(at, counts);
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    u32 at = used_output(pin);
    u32 mask = armv7m_mask();
    release(at / CHANNELS, at % CHANNELS);
    armv7m_unmask(mask);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop and the fault handlers call this, with interrupts off, in the build of a
// program that uses Pwm: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by the GPIO from now on: it is
// a push-pull output already (PwmOutput made it one), so its OUT bit cleared and the channel's PSEL disconnected give the
// pin back to the GPIO at once, mid-pulse too; then each instance that runs is stopped and off, without waiting for its
// period to end. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (u32 instance = 0; instance < INSTANCES; instance++)
    {
        u32 base = bases[instance];
        for (u32 channel = 0; channel < CHANNELS; channel++)
        {
            chipsharp_i32 pin = pins[instance][channel];
            if (pin >= 0)
            {
                NRF_OUTCLR(pin) = NRF_MASK(pin);
                nrf_configure(pin, NRF_CNF_OUTPUT);
                REG(base, PSEL_OUT0 + 4u * channel) = NRF52840_PSEL_DISCONNECTED;
                pins[instance][channel] = -1;
            }
        }

        if (frequency[instance] != 0)
        {
            REG(base, TASKS_STOP) = 1u;
            REG(base, ENABLE) = 0;
            frequency[instance] = 0;
        }
    }
}
#endif
