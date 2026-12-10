// ChipSharp runtime for the Raspberry Pi RP2350: PWM outputs (ChipSharp.Hardware.Pwm). rp2040_pwm.c at the RP2350's
// addresses and clk_sys (150 MHz).
//
// The PWM block has 12 slices (datasheet 12.5), each a 16-bit counter that counts clk_sys through a divider (1 to 255
// 15/16, in sixteenths) from 0 to TOP and wraps, and two outputs, A and B: an output is high while the counter is below
// its level (CC), so a period is TOP + 1 counts and the duty cycle CC / (TOP + 1). On the RP2350A's GPIO 0-29, GPIO n is
// output A (n even) or B (n odd) of slice (n / 2) % 8, as on the RP2040, so GPIO n and n + 16 are the same output; slices
// 8-11 reach only the RP2350B's GPIO 32-47 (9.4, Table 677).
//
//   ChipSharp_Runtime_PwmOutput        Pwm.Output: the pin's slice at the frequency, the pin's output low
//   ChipSharp_Runtime_PwmDuty          Pwm.Duty: the output's level, as a part of the period (0 to 1)
//   ChipSharp_Runtime_PwmPulse         Pwm.PulseMicroseconds: the output's level, as a time
//   ChipSharp_Runtime_PwmStop          Pwm.Stop: the pin no longer driven; the slice stopped once neither output is used
//   chipsharp_outputs_off              the program has failed (only in the build of a program that uses Pwm, whose
//                                      failure stop and fault handlers call it with interrupts off): every PWM output
//                                      low, SIO's output in place of the PWM's, and every slice stopped
//
// A frequency is made with the most counts per period that fit (TOP + 1 up to 65535, so that a level of TOP + 1, high
// all the time, fits CC's 16 bits too) and the smallest divider: the finest duty cycle. Levels change at the end of a
// period (CC is double-buffered), so no period is cut short.
//
// A pin the chip does not have, a frequency it cannot make, a second frequency for a slice whose other output is in use,
// an output already driving another pin, and a pin used before Pwm.Output stop the program (chipsharp_hardware_failure)
// with a message that says what to do.

#include "rp2350_chip.h"

#define PWM_SLICE(slice) (PWM_CH0_CSR + 0x14u * (u32)(slice))
#define PWM_CSR 0x00u
#define PWM_DIV 0x04u
#define PWM_CTR 0x08u
#define PWM_CC 0x0cu
#define PWM_TOP 0x10u
#define PWM_CSR_EN (1u << 0)
#define SLICE_COUNT 8 // the slices GPIO 0-29 reach

// The frequencies: the divider at most 4095 sixteenths and 65535 counts (150 MHz * 16 / (4095 * 65535): 8.9 Hz), down
// to 2 counts (75 MHz)
#define FREQUENCY_MIN 9
#define FREQUENCY_MAX 75000000
#define COUNTS_MAX 65535u
#define DIVIDER_MAX 4095u

// clk_sys's counts in a microsecond, in sixteenths: 150 * 16
#define SIXTEENTHS_PER_MICROSECOND (RP2350_CLK_SYS_HZ / 1000000u * 16u)

static u32 pwm_started;
static chipsharp_i32 slice_frequency[SLICE_COUNT]; // the frequency each slice runs at; 0 while stopped
static chipsharp_i32 output_pin[SLICE_COUNT * 2];  // the pin each output (slice * 2 + B) drives, plus one; 0 for none

static chipsharp_i32 slice_of(chipsharp_i32 pin)
{
    return (pin >> 1) & 7;
}

static chipsharp_i32 output_of(chipsharp_i32 pin)
{
    return (slice_of(pin) << 1) | (pin & 1);
}

// True when pin is still the PWM output it was made: Pin.Output, for one, gives the pin to SIO.
static int drives(chipsharp_i32 pin)
{
    return output_pin[output_of(pin)] == pin + 1 && (REG(IO_BANK0_GPIO_CTRL(pin)) & FUNCTION_MASK) == FUNCTION_PWM;
}

static void check_pin(chipsharp_i32 pin)
{
    if (!RP2350_IS_PIN(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2350A has no GPIO {0}: its pins are GPIO 0 "
            "to 29. (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The slice of a PWM output pin, after checking that it is one.
static chipsharp_i32 pwm_slice(chipsharp_i32 pin)
{
    check_pin(pin);
    if (!drives(pin))
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a PWM output: call Pwm.Output({0}, "
            "frequency) first.", pin, 0, 0, 0);
    }

    return slice_of(pin);
}

// Sets the level of pin's output (A: CC's low half, B: its high half), in counts.
static void set_level(chipsharp_i32 pin, u32 level)
{
    u32 address = PWM_SLICE(slice_of(pin)) + PWM_CC;
    u32 mask = armv7m_mask();
    REG(address) = (pin & 1) != 0 ? (REG(address) & 0xffffu) | (level << 16) : (REG(address) & 0xffff0000u) | level;
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2350 cannot make a PWM frequency of {0} "
            "Hz: it makes 9 Hz to 75000000 Hz. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    chipsharp_i32 slice = slice_of(pin);
    chipsharp_i32 twin = pin < 16 ? pin + 16 : pin - 16; // the same output's other pin
    if (twin < RP2350_PIN_COUNT && drives(twin))
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} and GPIO {1} are the same PWM output "
            "(slice {2}): GPIO {1} is a PWM output already. Stop GPIO {1} first, or use a pin of another slice.",
            pin, twin, slice, 0);
    }

    chipsharp_i32 other = pin ^ 1; // the slice's other output, on this pin's side or the twin's
    chipsharp_i32 neighbour = drives(other) ? other : other + 16 < RP2350_PIN_COUNT && drives(other + 16) ? other + 16
        : other >= 16 && drives(other - 16) ? other - 16 : -1;
    if (neighbour >= 0 && slice_frequency[slice] != frequency)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} shares PWM slice {1} with GPIO {2}, which "
            "runs at {3} Hz, and a slice runs at one frequency. Give both the same frequency, stop GPIO {2} first, or "
            "use a pin of another slice.", pin, slice, neighbour, slice_frequency[slice]);
    }

    if (!pwm_started)
    {
        rp2350_unreset(RESET_PWM);
        pwm_started = 1;
    }

    u32 base = PWM_SLICE(slice);
    if (neighbour < 0)
    {
        // clk_sys counts per period, in sixteenths (2,400,000,000 / frequency: it fits 32 bits), then the smallest
        // divider that makes them fit 65535 counts
        u32 sixteenths = (RP2350_CLK_SYS_HZ * 16u + (u32)frequency / 2u) / (u32)frequency;
        u32 divider = (sixteenths + COUNTS_MAX - 1u) / COUNTS_MAX;
        divider = divider < 16u ? 16u : divider;
        u32 counts = (sixteenths + divider / 2u) / divider;
        REG(base + PWM_CSR) = 0;
        REG(base + PWM_DIV) = divider; // 8.4 fixed point: the integer part in bits 11-4
        REG(base + PWM_TOP) = counts - 1u;
        REG(base + PWM_CC) = 0;
        REG(base + PWM_CTR) = 0;
        REG(base + PWM_CSR) = PWM_CSR_EN;
        slice_frequency[slice] = frequency;
    }

    set_level(pin, 0);
    output_pin[output_of(pin)] = pin + 1;
    rp2350_select_function(pin, FUNCTION_PWM);
}

void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    chipsharp_i32 slice = pwm_slice(pin);
    if (!(duty >= 0.0 && duty <= 1.0))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A duty cycle is from 0 (always low) to 1 "
            "(always high). (Parameter 'duty')", 0, 0, 0, 0);
    }

    u32 counts = (REG(PWM_SLICE(slice) + PWM_TOP) & 0xffffu) + 1u;
    set_level(pin, (u32)(duty * (double)counts + 0.5));
}

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    chipsharp_i32 slice = pwm_slice(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // counts = microseconds * clk_sys / divider: 2400 sixteenths of a count each, so a period is at most 4095 * 65535 /
    // 2400 microseconds (112 ms); a longer pulse is high all the time
    u32 base = PWM_SLICE(slice);
    u32 counts = (REG(base + PWM_TOP) & 0xffffu) + 1u;
    u32 divider = REG(base + PWM_DIV) & 0xfffu;
    u32 level = (u32)microseconds > 120000u
        ? counts
        : ((u32)microseconds * SIXTEENTHS_PER_MICROSECOND + divider / 2u) / divider;
    set_level(pin, level > counts ? counts : level);
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    check_pin(pin);
    if (!drives(pin))
    {
        return;
    }

    chipsharp_i32 slice = slice_of(pin);
    set_level(pin, 0);
    output_pin[output_of(pin)] = 0;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_NONE;
    if (output_pin[slice << 1] == 0 && output_pin[(slice << 1) | 1] == 0)
    {
        REG(PWM_SLICE(slice) + PWM_CSR) = 0;
        slice_frequency[slice] = 0;
    }
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop and the fault handlers call this, with interrupts off, in the build of a
// program that uses Pwm: only it has chipsharp_outputs_off.h). Each pin that is still a PWM output is driven low by SIO
// from now on: its GPIO_OUT bit cleared and its output enabled first, then the pin SIO's, which takes it from the PWM at
// once, mid-pulse too. Then every slice stops. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (chipsharp_i32 output = 0; output < SLICE_COUNT * 2; output++)
    {
        chipsharp_i32 pin = output_pin[output] - 1;
        if (pin >= 0 && drives(pin))
        {
            REG(SIO_GPIO_OUT_CLR) = 1u << pin;
            REG(SIO_GPIO_OE_SET) = 1u << pin;
            REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_SIO;
        }

        output_pin[output] = 0;
    }

    for (chipsharp_i32 slice = 0; slice < SLICE_COUNT; slice++)
    {
        if (slice_frequency[slice] != 0)
        {
            REG(PWM_SLICE(slice) + PWM_CSR) = 0;
            slice_frequency[slice] = 0;
        }
    }
}
#endif
