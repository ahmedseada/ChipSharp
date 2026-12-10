// ChipSharp runtime for the ATtiny85: PWM outputs (ChipSharp.Hardware.Pwm) on Timer1's compare outputs, PB1 (OC1A) and
// PB4 (OC1B), the board's of them ("pinFunctions.pwm").
//
// Freestanding, like attiny85_runtime.c. Timer1 (DS 12) runs in PWM mode (TCCR1's PWM1A, GTCCR's PWM1B): it counts the
// chip's clock / N, N = 1, 2, 4, ... 16384 (CS13:10, Table 12-5), from 0 to OCR1C and round again, so a period is
// N * (OCR1C + 1) cycles; each output goes high at 0 and low at its compare (COM1x1:0 = 10, Table 12-1), so it is high
// OCR1x counts of the OCR1C + 1. Pwm.Output takes the smallest N whose period fits 256 counts, and the count nearest the
// frequency asked for: from 8 MHz / (16384 * 256), 1.9 Hz (3.9 Hz at 16.5 MHz), to 8 MHz / 16, 500 kHz, with 16 steps
// of duty cycle at least (the target's "pwm.frequency"). The two outputs run at Timer1's one frequency.
//
//   ChipSharp_Runtime_PwmOutput        Pwm.Output: the pin's output at the frequency, the pin low
//   ChipSharp_Runtime_PwmDuty          Pwm.Duty: the part of each period high, 0 to 1, in counts of the period
//   ChipSharp_Runtime_PwmPulse         Pwm.PulseMicroseconds: the time high, from the start of each period, in counts
//                                      (N / clock each: 128 us for a servo's 50 Hz at 8 MHz, 124 us at 16.5 MHz)
//   ChipSharp_Runtime_PwmStop          Pwm.Stop: the pin no longer driven; Timer1 stopped once neither output is used
//   chipsharp_outputs_off              the program has failed (only in the build of a program that uses Pwm, whose
//                                      failure stop calls it with interrupts off): every PWM pin PORTB's output, low
//
// A new duty cycle takes effect at the next period: Timer1 takes OCR1A and OCR1B from their buffers when it starts one
// (DS 12.2.2). A duty of 0 or of the whole period is the pin's plain level (PORTB, the compare output off), switched to
// and from at the end of the period that runs (TOV1, which Timer1 sets there), so no period is cut short.
//
// The clock (Timer0) is untouched: Timer1 has a prescaler of its own. Its 64 MHz PLL clock (PCKE) is not used.
//
// A pin that is not a PWM pin, a frequency Timer1 cannot make, a second frequency while the other output runs, PB1
// while the SPI bus has it (the USI's DO), the console's pin once the console has sent, and a pin used before
// Pwm.Output stop the program (chipsharp_hardware_failure, attiny85_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "attiny85_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;
typedef unsigned long long u64;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR 0x40
#define PRR_TIMER1 0x08u

#define DDRB 0x37
#define PORTB 0x38

#define TCCR1 0x50
#define CTC1 0x80u
#define PWM1A 0x40u
#define COM1A_CLEAR 0x20u // COM1A1:0 = 10: cleared at the compare, set at 0
#define COM1A_MASK 0x30u
#define GTCCR 0x4c
#define PWM1B 0x40u
#define COM1B_CLEAR 0x20u
#define COM1B_MASK 0x30u
#define OCR1A 0x4e
#define OCR1B 0x4b
#define OCR1C 0x4d
#define TCNT1 0x4f
#define TIFR 0x58
#define TOV1 0x04u

#define USICR 0x2d
#define THREE_WIRE 0x10u // USIWM1:0 = 01: SPI, DO on PB1
#define USI_MODE 0x30u
#define DO_PIN 1

#define LOWEST_TOP 16u   // OCR1C + 1 at least: 16 steps of duty
#define HIGHEST_TOP 256u

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_pwm" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In attiny85_failures.c and attiny85_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
void chipsharp_console_pin_check(i32 pin);

static u8 timer_select;  // CS13:10 of the frequency Timer1 runs at; 0: stopped
static u16 timer_top;    // OCR1C + 1: counts a period
static i32 timer_hertz;  // the frequency the program asked for
static u8 outputs;       // PORTB's bits of the pins made PWM outputs
static u8 running;       // of those, the ones with a compare output on (a duty between 0 and the whole period)

static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// The pin's bit, for a PWM pin of the board's.
static u8 bit_of(i32 pin)
{
    if ((u32)pin >= 8 || (ATTINY85_PWM_MASK & (1u << (u8)pin)) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not a PWM output: on " ATTINY85_BOARD
            " they are " ATTINY85_PWM_PINS " (Timer1's OC1A and OC1B). (Parameter 'pin')"), pin, 0, 0, 0);
    }

    return (u8)(1u << (u8)pin);
}

// The pin's bit, for a pin Pwm.Output has made an output.
static u8 output_of(i32 pin)
{
    u8 bit = bit_of(pin);
    if ((outputs & bit) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is not a PWM output yet: call "
            "Pwm.Output({0}, frequency) first."), pin, 0, 0, 0);
    }

    return bit;
}

// Waits for the end of the period that runs (TOV1: Timer1 went from OCR1C to 0), at most a period.
static void period_end(void)
{
    REG(TIFR) = TOV1;
    while ((REG(TIFR) & TOV1) == 0)
    {
    }
}

// The pin's compare output on (high counts of each period, from the next period on) or off (the pin at PORTB's level).
static void compare(u8 bit, u8 on)
{
    u8 sreg = interrupts_off();
    if (bit == 0x02u)
    {
        REG(TCCR1) = (REG(TCCR1) & (u8)~COM1A_MASK) | (on ? COM1A_CLEAR : 0u);
    }
    else
    {
        REG(GTCCR) = (REG(GTCCR) & (u8)~COM1B_MASK) | (on ? COM1B_CLEAR : 0u);
    }

    running = on ? running | bit : running & (u8)~bit;
    interrupts_back(sreg);
}

static void level(u8 bit, u8 high)
{
    u8 sreg = interrupts_off();
    REG(PORTB) = high ? REG(PORTB) | bit : REG(PORTB) & (u8)~bit;
    interrupts_back(sreg);
}

// The pin high counts of each period from the next period on: 0 low, timer_top or more high.
static void set_counts(u8 bit, u16 counts)
{
    if (counts == 0 || counts >= timer_top)
    {
        if (running & bit)
        {
            period_end();
            level(bit, counts != 0);
            compare(bit, 0);
        }
        else
        {
            level(bit, counts != 0);
        }

        return;
    }

    REG(bit == 0x02u ? OCR1A : OCR1B) = (u8)counts;
    if ((running & bit) == 0)
    {
        period_end(); // OCR1x is taken at the period's start: the output starts with the next whole period
        compare(bit, 1);
    }
}

void ChipSharp_Runtime_PwmOutput(i32 pin, i32 frequency)
{
    u8 bit = bit_of(pin);
    if (pin == DO_PIN && (REG(USICR) & USI_MODE) == THREE_WIRE)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is the SPI bus's DO (Spi.Open), so it "
            "cannot be a PWM output while the bus is open."), pin, 0, 0, 0);
    }

    chipsharp_console_pin_check(pin);
    if (running & bit)
    {
        compare(bit, 0); // Pwm.Output again: the pin starts low at once, at the new frequency
    }

    u8 others = outputs & (u8)~bit;
    if (others != 0 && frequency != timer_hertz)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Timer1 makes both PWM outputs (" ATTINY85_PWM_PINS
            ") at one frequency: pin {0} cannot run at {1} Hz while the other runs at {2} Hz. Give both the same "
            "frequency, or Pwm.Stop the other first."), pin, frequency, timer_hertz, 0);
    }

    if (others == 0)
    {
        // the smallest prescaler whose period fits 256 counts, and the count nearest the frequency
        u8 select = 0;
        u32 top = 0;
        if (frequency > 0)
        {
            for (select = 1; select <= 15; select++)
            {
                u32 per = (u32)frequency << (select - 1); // the frequency times the prescaler
                top = (ATTINY85_CLOCK_HZ + per / 2u) / per;
                if (top <= HIGHEST_TOP)
                {
                    break;
                }
            }
        }

        if (select == 0 || select > 15 || top < LOWEST_TOP)
        {
            chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: Timer1 makes PWM at {1} to {2} Hz on "
                ATTINY85_BOARD ", not {0} Hz. (Parameter 'frequency')"), frequency,
                (i32)((ATTINY85_CLOCK_HZ + (16384ul * HIGHEST_TOP) - 1u) / (16384ul * HIGHEST_TOP)),
                (i32)(ATTINY85_CLOCK_HZ / LOWEST_TOP), 0);
        }

        u8 sreg = interrupts_off();
        REG(PRR) &= (u8)~PRR_TIMER1;
        REG(TCCR1) = 0; // stopped while it is set up
        REG(GTCCR) = PWM1B;
        REG(OCR1C) = (u8)(top - 1u);
        REG(TCNT1) = 0;
        REG(TCCR1) = CTC1 | PWM1A | select;
        timer_select = select;
        timer_top = (u16)top;
        timer_hertz = frequency;
        interrupts_back(sreg);
    }

    u8 sreg = interrupts_off();
    outputs |= bit;
    REG(PORTB) &= (u8)~bit;
    REG(DDRB) |= bit;
    interrupts_back(sreg);
}

// duty * top, rounded, from the double's bits: the double add, multiply and compare would take some 8 KB of
// software float, more than the chip's flash. The duty's sign, exponent and 16 bits of its mantissa (with the leading
// 1: 17), times top (at most 256: 25 bits), shifted right by what the exponent says. Below 0 (and NaN) is 0, 1 or
// more is the whole period.
static u16 duty_counts(double duty, u16 top)
{
    union
    {
        double value;
        unsigned long long bits;
    } number;
    number.value = duty;
    u16 high = (u16)(number.bits >> 48); // the sign, the exponent (11 bits) and the mantissa's first 4 bits
    u16 exponent = (high >> 4) & 0x7ffu;
    if ((high & 0x8000u) != 0 || exponent < 1023u - 24u)
    {
        return 0; // negative, or too small for a count
    }

    if (exponent >= 1023u)
    {
        return exponent == 0x7ffu && (number.bits & 0x000fffffffffffffull) != 0 ? 0u : top; // NaN, or 1 and more
    }

    u32 mantissa = ((u32)(number.bits >> 36) & 0xffffu) | 0x10000u; // the duty is mantissa * 2^(exponent - 1039)
    u32 product = mantissa * top;
    u8 shift = (u8)(1039u - exponent); // 17 to 40
    return shift > 31 ? 0u : (u16)((product + (1ul << (shift - 1))) >> shift);
}

void ChipSharp_Runtime_PwmDuty(i32 pin, double duty)
{
    u8 bit = output_of(pin);
    set_counts(bit, duty_counts(duty, timer_top));
}

void ChipSharp_Runtime_PwmPulse(i32 pin, i32 microseconds)
{
    u8 bit = output_of(pin);
    u16 counts = 0;
    if (microseconds > 0)
    {
        // microseconds * clock / (prescaler * 10^6), rounded, in 32 bits: the clock in half megahertz (16 at 8 MHz, 33 at
        // 16.5), a pulse of a second at most (longer than any period)
        u32 time = (u32)microseconds > 1000000u ? 1000000u : (u32)microseconds;
        u32 per = 2ul << (timer_select - 1);
        u32 whole = (time * (ATTINY85_CLOCK_HZ / 500000u) + per / 2u) / per;
        counts = whole > timer_top ? timer_top : (u16)whole;
    }

    set_counts(bit, counts);
}

void ChipSharp_Runtime_PwmStop(i32 pin)
{
    u8 bit = bit_of(pin);
    if ((outputs & bit) == 0)
    {
        return;
    }

    compare(bit, 0);
    u8 sreg = interrupts_off();
    outputs &= (u8)~bit;
    REG(DDRB) &= (u8)~bit;
    REG(PORTB) &= (u8)~bit;
    if (outputs == 0)
    {
        REG(TCCR1) = 0;
        REG(GTCCR) = 0;
        timer_select = 0;
        timer_top = 0;
    }

    interrupts_back(sreg);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (avr_runtime.c's failure stop calls this, with interrupts off, in the build of a program that
// uses Pwm: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by PORTB from now on: its bit cleared first
// (the pin is an output already, unseen while the compare output drives it), then both compare outputs off and Timer1
// stopped (TCCR1 and GTCCR 0), which gives the pins to PORTB at once, mid-pulse too. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    if (outputs == 0)
    {
        return;
    }

    REG(PORTB) &= (u8)~outputs;
    REG(DDRB) |= outputs;
    REG(TCCR1) = 0;
    REG(GTCCR) = 0;
    outputs = 0;
    running = 0;
    timer_select = 0;
    timer_top = 0;
}
#endif
