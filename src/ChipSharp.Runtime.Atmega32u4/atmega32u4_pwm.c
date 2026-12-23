// ChipSharp runtime for the ATmega32U4: PWM outputs (ChipSharp.Hardware.Pwm) on D3, D5, D9 and D11 (the Pro Micro has
// D3, D5 and D9 on its headers). Not yet tried on a real board.
//
// Freestanding, like atmega32u4_runtime.c: the Uno's atmega328p_pwm.c on this chip's timers. Each pin is a compare
// output of a timer (DS 1.1, ports; pins_arduino.h's digital_pin_to_timer_PGM):
//
//   D3, D11   Timer0's outputs B and A (OC0B on PD0, OC0A on PB7)    8 bits: 256 steps a period (fast PWM) or 255
//   D5        Timer3's output A (OC3A on PC6), in its 8-bit modes   (phase correct), as the Uno's Timer0
//   D9        Timer1's output A (OC1A on PB5)                        every half microsecond: 1 Hz to 10 kHz, as the
//                                                                    Uno's D9
//   D10       Timer1's output B (OC1B): not a PWM output, as Timer1's compare B is the timer event's
//   D6, D13   Timer4's (OC4D, OC4A): Timer4, the 10-bit high-speed timer, is not driven by ChipSharp
//
// Timer0 and Timer3 count from 0 to 255 at 16 MHz / N (N 1, 8, 64, 256 or 1024 for both: DS 13.8, 14.10; Timer3 in
// mode 5, fast PWM 8-bit, or mode 1, phase correct 8-bit: DS Table 14-4), so they make the Uno's Timer0's frequencies,
// from 62500 Hz down to 30.6 Hz: 62500, 31373, 7813, 3922, 977, 490, 244, 123, 61, 31 Hz; Pwm.Output takes the one
// nearest the frequency asked for. Timer0's two outputs run at its one frequency. D3 is also the I2C bus's SCL: not
// while the bus is open. Everything else (the duty cycle, a change of frequency while the output runs, D9's edges from
// Timer1's compare A) is the Uno's, as atmega328p_pwm.c describes it.
//
//   ChipSharp_Runtime_PwmOutput        Pwm.Output: the pin's timer at the frequency, the pin low
//   ChipSharp_Runtime_PwmDuty          Pwm.Duty: the part of each period high, 0 to 1
//   ChipSharp_Runtime_PwmPulse         Pwm.PulseMicroseconds: the time high, from the start of each period
//   ChipSharp_Runtime_PwmStop          Pwm.Stop: the pin no longer driven; the timer stopped once no output uses it
//   chipsharp_outputs_off              the program has failed (only in the build of a program that uses Pwm, whose
//                                      failure stop calls it with interrupts off): every PWM pin its port's output, low
//
// A pin that is not one of the board's PWM pins, a frequency the pin's timer cannot make, a second frequency on Timer0
// while its other output runs, D3 while the I2C bus has it, and a pin used before Pwm.Output stop the program
// (chipsharp_hardware_failure, atmega32u4_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "atmega32u4_board.h"

typedef unsigned char u8;
typedef signed char i8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;
typedef unsigned long long u64;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f

// The pins' registers, as atmega32u4_runtime.c has them: PINx, then DDRx, then PORTx.
#define PORT_B 0x23u
#define PORT_C 0x26u
#define PORT_D 0x29u
#define DDR_REGISTER 1u
#define PORT_REGISTER 2u
#define PIN_REGISTER 0u

#define WGM_FAST 0x03u  // Timer0: WGM01, WGM00 (mode 3); Timer3: WGM30 here and WGM32 in TCCR3B (mode 5)
#define WGM_PHASE 0x01u // Timer0: WGM00 (mode 1); Timer3: WGM30 (mode 1)
#define PHASE 0x80u     // in a setting: phase correct; its low 3 bits are the clock select, CSn2:0
#define TOV 0x01u       // TIFRn: the overflow (fast PWM: at the top; phase correct: at the bottom)
#define OCFA 0x02u      // compare A's match, and B's
#define OCFB 0x04u

#define TCCR1A 0x80
#define TCCR1C 0x82
#define FOC1A 0x80u
#define COM1A_CLEAR 0x80u // compare A clears OC1A
#define COM1A_SET 0xc0u   // compare A sets OC1A
#define OCR1AL 0x88
#define TCNT1L 0x84
#define TCNT1H 0x85
#define OCR1AH 0x89
#define TIMSK1 0x6f
#define OCIE1A 0x02u
#define TIFR1 0x36
#define OCF1A 0x02u
#define D9_BIT 0x20u // PB5

#define TWCR 0xbc
#define TWEN 0x04u

#define HOOK_PWM 3

#define OUTPUTS 3
#define D9 4
#define NONE 0xffu
#define LOWEST_FREQUENCY 30
#define HIGHEST_FREQUENCY 62500
#define D9_LOWEST_FREQUENCY 1
#define D9_HIGHEST_FREQUENCY 10000

// D9's times, in counts of Timer1 (half microseconds), as the Uno's.
#define SOON 32
#define MIN_EDGE 40u
#define START 64u
#define HALF_ROUND 0x7000u // under half a round of Timer1: a count in 16 bits from the edge before is unambiguous
#define D9_ARMED 2         // d9_running: compare A set to the next edge itself, the one after under HALF_ROUND later

#define INVALID 0xffffffffu

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_pwm" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In atmega32u4_failures.c and atmega32u4_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
void chipsharp_clock_read(u32 *rounds, u16 *count);
extern void (*volatile chipsharp_interrupt_hooks[4])(u8 source);

// The two timers: TCCRnA, TCCRnB, TCNTn (the low byte; Timer3's high byte follows it), TIFRn, the power reduction
// register and its bit (PRR0's PRTIM0, PRR1's PRTIM3), the bit of TCCRnB that makes the 8-bit mode fast (Timer3's
// WGM32), and its number for the messages.
struct timer
{
    u8 control;
    u8 control_b;
    u8 count;
    u8 flags;
    u8 power;
    u8 power_bit;
    u8 fast_b;
    u8 number;
};

static const __flash struct timer timers[2] = {
    {0x44u, 0x45u, 0x46u, 0x35u, 0x64u, 0x20u, 0x00u, 0}, // Timer0
    {0x90u, 0x91u, 0x94u, 0x38u, 0x65u, 0x08u, 0x08u, 3}, // Timer3
};

// The outputs: the pin, its timer, the compare output's mode bits in TCCRnA (non-inverting: cleared at the compare, set
// at the bottom; the bit below is the mode's other bit), its OCRn (the low byte: Timer3's OCR3AH follows it, written 0),
// its match flag in TIFRn, its port and bit, and the other output of its timer (NONE: none).
struct output
{
    u8 pin;
    u8 timer;
    u8 compare;
    u8 level;
    u8 match;
    u8 port;
    u8 mask;
    u8 other;
};

static const __flash struct output outputs[OUTPUTS] = {
    {3, 0, 0x20u, 0x48u, OCFB, PORT_D, 0x01u, 1},     // D3: OC0B, PD0
    {11, 0, 0x80u, 0x47u, OCFA, PORT_B, 0x80u, 0},    // D11: OC0A, PB7
    {5, 1, 0x80u, 0x98u, OCFA, PORT_C, 0x40u, NONE},  // D5: OC3A, PC6
};

// The settings by frequency, from the highest, the Uno's Timer0's (both timers have its clock selects): the first whose
// lowest frequency is at or below the one asked for, CSn2:0 and PHASE.
struct setting
{
    u16 from;
    u8 value;
};

static const __flash struct setting timer_settings[10] = {
    {44281u, 1u},         // 62500 Hz: fast PWM, N = 1
    {15656u, 1u | PHASE}, // 31372.5 Hz: phase correct, N = 1
    {5536u, 2u},          // 7812.5 Hz: N = 8
    {1957u, 2u | PHASE},  // 3921.6 Hz
    {692u, 3u},           // 976.6 Hz: N = 64
    {346u, 3u | PHASE},   // 490.2 Hz
    {173u, 4u},           // 244.1 Hz: N = 256
    {87u, 4u | PHASE},    // 122.5 Hz
    {44u, 5u},            // 61.0 Hz: N = 1024
    {0u, 5u | PHASE},     // 30.6 Hz
};

// log2 of N by the clock select.
static const __flash u8 timer_shifts[6] = {0, 0, 3, 6, 8, 10};

static u8 settings[2]; // each timer's setting while it runs, else 0
static i32 asked[2];   // the frequency each was asked for, for the messages
// bit n: output n is a PWM output (bit 0, D3's, atmega32u4_i2c.c reads); bit D9: D9
u8 chipsharp_pwm_outputs;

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

// ---- Pins --------------------------------------------------------------------------------------------------------

// The output of a PWM pin (D9 for D9), or -1; only the board's PWM pins (atmega32u4_board.h: its "pinFunctions.pwm").
static i8 output_of(i32 pin)
{
    if ((u32)pin >= 32 || (ATMEGA32U4_PWM_MASK & (1ul << (u8)pin)) == 0)
    {
        return -1;
    }

    if (pin == 9)
    {
        return D9;
    }

    for (u8 i = 0; i < OUTPUTS; i++)
    {
        if (outputs[i].pin == pin)
        {
            return (i8)i;
        }
    }

    return -1;
}

static u8 check_pin(i32 pin)
{
    if (pin == 10)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin 10 (D10) cannot be a PWM output: its timer output, "
            "OC1B, is Timer1's compare B, which the timer event (Timing.Every..., After...) uses. The PWM pins are "
            ATMEGA32U4_PWM_PINS ". (Parameter 'pin')"), 0, 0, 0, 0);
    }

    i8 output = output_of(pin);
    if (output < 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not a PWM pin: on " ATMEGA32U4_BOARD
            " they are " ATMEGA32U4_PWM_PINS ". (Parameter 'pin')"), pin, 0, 0, 0);
    }

    return (u8)output;
}

// The output of a PWM output pin, after checking that it is one.
static u8 pwm_output(i32 pin)
{
    u8 output = check_pin(pin);
    if ((chipsharp_pwm_outputs & (1u << output)) == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is not a PWM output: call "
            "Pwm.Output({0}, frequency) first."), pin, 0, 0, 0);
    }

    return output;
}

// ---- The duty cycle ----------------------------------------------------------------------------------------------

// duty * 65536, rounded down, for a duty cycle from 0 to 1 (0x10000 for 1), from the double's bits; INVALID for any other
// number, NaN too.
static u32 fraction(double duty)
{
    union
    {
        double value;
        u64 bits;
    } number;
    number.value = duty;
    u32 high = (u32)(number.bits >> 32);
    u32 low = (u32)number.bits;
    u16 exponent = (u16)(high >> 20) & 0x7ffu;
    if ((high & 0x80000000u) != 0)
    {
        return ((high << 1) | low) == 0 ? 0 : INVALID; // -0.0 is 0
    }

    if (exponent >= 1023u)
    {
        return exponent == 1023u && (high & 0xfffffu) == 0 && low == 0 ? 0x10000u : INVALID;
    }

    if (exponent < 1007u)
    {
        return 0; // below 2^-16
    }

    // 1.fraction times 2^(exponent - 1023), its 20 top bits: times 65536 is a shift right by 1023 + 4 - exponent
    return ((high & 0xfffffu) | 0x100000u) >> (1027u - exponent);
}

static void check_duty(u32 part)
{
    if (part > 0x10000u)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: A duty cycle is from 0 (always low) to 1 "
            "(always high). (Parameter 'duty')"), 0, 0, 0, 0);
    }
}

static void check_pulse(i32 microseconds)
{
    if (microseconds < 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none. (Parameter 'microseconds')"), microseconds, 0, 0, 0);
    }
}

// ---- Timer0 and Timer3 -------------------------------------------------------------------------------------------

// The counts of a period, by the output's timer: 256 in fast PWM, 255 (each up and down) phase correct.
static u16 steps_of(u8 output)
{
    return (settings[outputs[output].timer] & PHASE) != 0 ? 255u : 256u;
}

// The output's OCR: Timer3's 16 bits, the high byte (0) first through its temporary register (DS 14.2).
static void set_level(const __flash struct output *o, u8 value)
{
    if (o->timer != 0)
    {
        REG(o->level + 1u) = 0;
    }

    REG(o->level) = value;
}

// The output high for high counts of each period (0 to 256 fast, 0 to 255 phase correct), with interrupts off: none or
// all of them a plain level, the others the compare's (OCR + 1 counts high in fast PWM, 2 * OCR of 510 phase correct).
static void set_high(u8 output, u16 high)
{
    const __flash struct output *o = &outputs[output];
    u8 control = timers[o->timer].control;
    u16 steps = steps_of(output);
    u8 mode = o->compare | o->compare >> 1;
    if (high == 0 || high >= steps)
    {
        // the level first, which the pin does not show while the compare output drives it, then the compare output off
        REG(o->port + PORT_REGISTER) = high != 0 ? REG(o->port + PORT_REGISTER) | o->mask
                                                 : REG(o->port + PORT_REGISTER) & (u8)~o->mask;
        REG(control) &= (u8)~mode;
    }
    else
    {
        set_level(o, (u8)(steps == 256u ? high - 1u : high));
        REG(control) = (REG(control) & (u8)~mode) | o->compare;
    }
}

// The pulse of the period an output runs ends as it would, then the output is a plain low, as the Uno's pulse_end
// (atmega328p_pwm.c): returns with interrupts off, the SREG to give back.
static u8 pulse_end(u8 output)
{
    const __flash struct output *o = &outputs[output];
    const __flash struct timer *t = &timers[o->timer];
    u8 control = t->control;
    u8 flags = t->flags;
    u8 match = o->match;
    u8 mode = o->compare | o->compare >> 1;
    u8 phase = (settings[o->timer] & PHASE) != 0;
    u8 port = o->port;
    u8 mask = o->mask;
    u8 sreg = interrupts_off();
    if ((REG(control) & mode) == 0)
    {
        return sreg;
    }

    REG(port + PORT_REGISTER) &= (u8)~mask; // the plain low ready, unseen while the compare output drives the pin
    for (u8 tries = 0; tries < 3u; tries++)
    {
        REG(flags) = TOV | match; // a 1 clears a flag
        interrupts_back(sreg);
        if (phase)
        {
            while ((REG(flags) & TOV) == 0)
            {
            }

            REG(flags) = match;
        }

        while ((REG(flags) & match) == 0)
        {
        }

        sreg = interrupts_off();
        if ((REG(port + PIN_REGISTER) & mask) == 0)
        {
            break;
        }
    }

    REG(control) &= (u8)~mode;
    return sreg;
}

static void timer_output(i32 pin, u8 output, i32 frequency)
{
    const __flash struct output *o = &outputs[output];
    u8 index = o->timer;
    const __flash struct timer *t = &timers[index];
    if (pin == 3 && (REG(TWCR) & TWEN) != 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin 3 (D3) is I2C0's SCL while the bus is "
            "open, so it cannot be a PWM output. Use pin 5 or 9."), 0, 0, 0, 0);
    }

    if (frequency < LOWEST_FREQUENCY || frequency > HIGHEST_FREQUENCY)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: The ATmega32U4 cannot make a PWM frequency of "
            "{0} Hz on pin {1}: Timer{2} makes 30 to 62500 Hz (pin 9, any from 1 to 10000 Hz). (Parameter 'frequency')"),
            frequency, pin, t->number, 0);
    }

    u8 setting = 0;
    for (u8 i = 0; i < 10; i++)
    {
        if ((u32)frequency >= timer_settings[i].from)
        {
            setting = timer_settings[i].value;
            break;
        }
    }

    u8 other = o->other;
    u8 shared = other != NONE && (chipsharp_pwm_outputs & (1u << other)) != 0;
    if (shared && settings[index] != setting)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} shares Timer{1} with pin {2}, which "
            "runs at {3} Hz, and a timer runs at one frequency. Give both the same frequency, stop pin {2} first, or use a "
            "pin of another timer."), pin, t->number, outputs[other].pin, asked[index]);
    }

    // an output that runs: its pulse ends first, then it is a plain low while its timer changes
    u8 sreg = (chipsharp_pwm_outputs & (1u << output)) != 0 ? pulse_end(output) : interrupts_off();
    REG(t->power) &= (u8)~t->power_bit; // on already when it runs
    set_high(output, 0);
    if (!shared)
    {
        REG(t->control_b) = 0; // stopped while it is set up
        // WGMn1:0 in TCCRnA: Timer0's 3 (fast) or 1 (phase correct); Timer3's 1 either way, its WGM32 in TCCR3B making
        // mode 5 (fast) of mode 1
        REG(t->control) = (setting & PHASE) != 0 || t->fast_b != 0 ? WGM_PHASE : WGM_FAST;
        if (t->fast_b != 0)
        {
            REG(t->count + 1u) = 0; // TCNT3H first, through the temporary register
        }

        REG(t->count) = 0;
        REG(t->control_b) = (setting & 0x07u) | ((setting & PHASE) == 0 ? t->fast_b : 0u);
        settings[index] = setting;
        asked[index] = frequency;
    }

    REG(o->port + DDR_REGISTER) |= o->mask;
    chipsharp_pwm_outputs |= (u8)(1u << output);
    interrupts_back(sreg);
}

static void timer_pulse(u8 output, i32 microseconds)
{
    // a count is N clocks of 16 MHz: microseconds * 16 / N counts high (fast PWM), or OCR = that / 2 (phase correct); the
    // longest period is 32640 microseconds (N = 1024, phase correct), so a pulse longer than 40000 microseconds is taken as
    // 640000 clocks, the whole period. In 32 bits, as the Uno's (atmega328p_pwm.c): an int is 16 bits on an AVR (avr-libc's
    // FAQ, "What registers are used by the C compiler?"), where 40000u * 16u is 640000 modulo 65536, 50176
    u8 setting = settings[outputs[output].timer];
    u8 shift = timer_shifts[setting & 0x07u];
    u32 clocks = microseconds > 40000l ? 640000ul : (u32)microseconds * 16u;
    u32 high = (setting & PHASE) != 0 ? (clocks + (1u << shift)) >> (shift + 1u)
                                      : (clocks + ((1u << shift) >> 1)) >> shift;
    u8 sreg = interrupts_off();
    set_high(output, high > 256u ? 256u : (u16)high);
    interrupts_back(sreg);
}

static void timer_stop(u8 output)
{
    const __flash struct output *o = &outputs[output];
    const __flash struct timer *t = &timers[o->timer];
    u8 sreg = interrupts_off();
    REG(t->control) &= (u8)~(o->compare | o->compare >> 1);
    REG(o->port + DDR_REGISTER) &= (u8)~o->mask;
    REG(o->port + PORT_REGISTER) &= (u8)~o->mask;
    chipsharp_pwm_outputs &= (u8)~(1u << output);
    if (o->other == NONE || (chipsharp_pwm_outputs & (1u << o->other)) == 0)
    {
        REG(t->control_b) = 0;
        REG(t->control) = 0;
        settings[o->timer] = 0;
    }

    interrupts_back(sreg);
}

// ---- D9: Timer1's compare A --------------------------------------------------------------------------------------

static u32 d9_period;  // counts of Timer1 (half microseconds) a period
static u32 d9_high;    // of them high, from the next rising edge on
static u32 d9_rise;    // when the next rising edge comes
static u32 d9_fall;    // when the falling edge of the period started last comes
static u8 d9_rising;   // whether the next edge is the rising one, else the falling one
static u8 d9_level;    // D9's level now
static u8 d9_running;  // whether compare A's interrupt makes the edges: 0 not, 1, or D9_ARMED

// Timer1's count with its rounds, the low 32 bits: the clock's half microseconds (they go round after 35 minutes).
static u32 counts_now(void)
{
    u32 rounds;
    u16 count;
    chipsharp_clock_read(&rounds, &count);
    return rounds << 16 | count;
}

// D9 high or low at once (FOC1A forces what compare A would do), and kept so by a match before the next edge's.
static void d9_force(u8 high)
{
    REG(TCCR1A) = high ? COM1A_SET : COM1A_CLEAR;
    REG(TCCR1C) = FOC1A;
    d9_level = high;
}

// Sets compare A to make the next edge, with interrupts off: an edge that is due (or late) is made here, and the one
// after it is taken. An edge more than half a round of Timer1 away gets a match a quarter round from now first, which
// keeps D9's level, so that every match is unambiguous. A period starts at its rise, with the length and the pulse
// d9_period and d9_high have then: a pulse of none makes no rise (D9 stays low), one of the whole period no fall (D9
// stays high), and there the edges stop (d9_running 0) until a PulseMicroseconds or Duty starts them again. An edge
// planned on its own count, whose next comes under HALF_ROUND after it (a rise's pulse, a fall's gap), is D9_ARMED:
// d9_event sets compare A to that next one as soon as it is made (made, below). A new pulse or frequency plans the next
// edge again (d9_set, d9_output), so it is decided again with them.
//
// made: compare A has made the edge it was set to, at its count, and d9_event has set it to the next one in time: the
// edge is taken as made, and the next one left to compare A.
static void d9_schedule(u8 made)
{
    for (;;)
    {
        u32 edge = d9_rising ? d9_rise : d9_fall;
        u8 level = d9_rising && d9_high != 0; // the level the edge leaves D9 at
        if (made)
        {
            d9_level = level;
        }
        else
        {
            u32 now = counts_now();
            i32 until = (i32)(edge - now);
            if (until > SOON)
            {
                u8 high = d9_level;
                u16 match = (u16)now + 0x4000u;
                u8 running = 1;
                if (until < 0x8000)
                {
                    high = level;
                    match = (u16)edge;
                    running = (d9_rising ? d9_high : d9_rise - d9_fall) < HALF_ROUND ? D9_ARMED : 1u;
                }

                REG(OCR1AH) = (u8)(match >> 8); // the high byte first: it goes through Timer1's temporary register
                REG(OCR1AL) = (u8)match;
                REG(TCCR1A) = high ? COM1A_SET : COM1A_CLEAR;
                REG(TIFR1) = OCF1A;
                d9_running = running;
                return;
            }

            if (d9_rising && until < -(i32)d9_period)
            {
                // more than a period late (a handler of the program's ran long): the periods missed are left out
                d9_rise += (u32)-until / d9_period * d9_period;
                continue;
            }

            // made here: a match that comes meanwhile (planned when the edge was further away) makes the same edge
            REG(TCCR1A) = level ? COM1A_SET : COM1A_CLEAR;
            while ((i32)(edge - counts_now()) > 0)
            {
            }

            d9_force(level);
        }

        if (d9_rising)
        {
            if (d9_high == 0 || d9_high >= d9_period)
            {
                REG(TIMSK1) &= (u8)~OCIE1A;
                d9_running = 0;
                return;
            }

            d9_fall = d9_rise + d9_high;
            d9_rise += d9_period;
        }

        d9_rising ^= 1u;
        if (made)
        {
            return; // compare A makes the next edge
        }
    }
}

// TIMER1_COMPA (atmega32u4_interrupts.S): an edge was made, or a match on the way to one.
//
// An edge that was D9_ARMED was made at its count: compare A is set to the next one first thing, from that count, in 16
// bits (it is under HALF_ROUND later) and with no clock read, some 7 microseconds after the edge, most of it the
// interrupt's entry, so that the next edge may come as soon as MIN_EDGE after it; d9_schedule then takes
// the edge as made. Not at a rise where the edges stop (a pulse of none or of the whole period): d9_schedule stops them.
static void d9_event(u8 source)
{
    (void)source;
    u8 made = 0;
    if (d9_running == D9_ARMED)
    {
        u16 high = (u16)d9_high;
        u16 match = (u16)d9_rise; // after a fall, the next rise, which the rise before planned
        u8 control = d9_high != 0 ? COM1A_SET : COM1A_CLEAR;
        u8 stops = 0;
        if (d9_rising)
        {
            stops = high == 0 || high == (u16)d9_period;
            match += high; // the rise's fall
            control = COM1A_CLEAR;
        }

        if (!stops)
        {
            REG(OCR1AH) = (u8)(match >> 8);
            REG(OCR1AL) = (u8)match;
            REG(TCCR1A) = control;
            REG(TIFR1) = OCF1A;
            u8 low = REG(TCNT1L); // the low byte first: it latches the high one
            made = (int)(match - ((u16)REG(TCNT1H) << 8 | low)) > 0; // set before its count comes
        }
    }

    if (d9_running)
    {
        d9_schedule(made);
    }
}

// D9 high for high counts of each period, from the next period on: the period that runs keeps its pulse, as the edges
// already due are made first with the pulse they were planned with, then the next edge is planned again with this one
// (a pulse of none or of the whole period then stops the edges at the next rise, D9 left low or high). While no period
// runs, a pulse of none or of the whole period is D9's level at once, and any other starts the periods.
static void d9_set(u32 high)
{
    high = high > d9_period ? d9_period : high;
    high = high < MIN_EDGE ? 0 : d9_period - high < MIN_EDGE ? d9_period : high;
    u8 sreg = interrupts_off();
    if (d9_running)
    {
        d9_schedule(0);
    }

    d9_high = high;
    if (d9_running)
    {
        d9_schedule(0);
    }
    else if (high == 0 || high == d9_period)
    {
        d9_force(high != 0);
    }
    else
    {
        chipsharp_interrupt_hooks[HOOK_PWM] = d9_event;
        d9_rise = counts_now() + START;
        d9_rising = 1;
        d9_running = 1;
        d9_schedule(0);
        REG(TIMSK1) |= OCIE1A;
    }

    interrupts_back(sreg);
}

// D9 a PWM output at the frequency, low (no pulse) until a PulseMicroseconds or Duty. On an output whose periods run,
// the period it is in ends as it was, its pulse and its length, and the new frequency's periods start from its end
// (Timer1, the clock, is never restarted): a pulse given before then is theirs. So a new frequency makes no short pulse
// and no gap; stopping first is not needed.
static void d9_output(i32 frequency)
{
    if (frequency < D9_LOWEST_FREQUENCY || frequency > D9_HIGHEST_FREQUENCY)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: The ATmega32U4 cannot make a PWM frequency of "
            "{0} Hz on pin 9: Timer1's compare A makes 1 to 10000 Hz there. (Parameter 'frequency')"), frequency, 0, 0, 0);
    }

    u32 period = (2000000u + (u32)frequency / 2u) / (u32)frequency;
    u8 sreg = interrupts_off();
    if (d9_running)
    {
        d9_schedule(0); // the edges due first, with the period and pulse they were planned with
    }

    d9_period = period;
    d9_high = 0;
    if (d9_running)
    {
        d9_schedule(0);
    }
    else
    {
        d9_force(0);
        REG(PORT_B + PORT_REGISTER) &= (u8)~D9_BIT;
        REG(PORT_B + DDR_REGISTER) |= D9_BIT;
    }

    chipsharp_pwm_outputs |= 1u << D9;
    interrupts_back(sreg);
}

static void d9_stop(void)
{
    u8 sreg = interrupts_off();
    REG(TIMSK1) &= (u8)~OCIE1A;
    d9_running = 0;
    REG(TCCR1A) = 0; // D9 is its port's again
    REG(PORT_B + DDR_REGISTER) &= (u8)~D9_BIT;
    REG(PORT_B + PORT_REGISTER) &= (u8)~D9_BIT;
    chipsharp_pwm_outputs &= (u8)~(1u << D9);
    interrupts_back(sreg);
}

// ---- The runtime functions ---------------------------------------------------------------------------------------

void ChipSharp_Runtime_PwmOutput(i32 pin, i32 frequency)
{
    u8 output = check_pin(pin);
    if (output == D9)
    {
        d9_output(frequency);
    }
    else
    {
        timer_output(pin, output, frequency);
    }
}

void ChipSharp_Runtime_PwmDuty(i32 pin, double duty)
{
    u8 output = pwm_output(pin);
    u32 part = fraction(duty);
    check_duty(part);
    if (output == D9)
    {
        // d9_period * part / 65536, rounded, in two halves that fit 32 bits
        d9_set((d9_period >> 16) * part + (((d9_period & 0xffffu) * part + 0x8000u) >> 16));
        return;
    }

    u8 sreg = interrupts_off();
    set_high(output, (u16)((part * steps_of(output) + 0x8000u) >> 16));
    interrupts_back(sreg);
}

void ChipSharp_Runtime_PwmPulse(i32 pin, i32 microseconds)
{
    u8 output = pwm_output(pin);
    check_pulse(microseconds);
    if (output == D9)
    {
        d9_set((u32)microseconds * 2u);
    }
    else
    {
        timer_pulse(output, microseconds);
    }
}

void ChipSharp_Runtime_PwmStop(i32 pin)
{
    u8 output = check_pin(pin);
    if ((chipsharp_pwm_outputs & (1u << output)) == 0)
    {
        return;
    }

    if (output == D9)
    {
        d9_stop();
    }
    else
    {
        timer_stop(output);
    }
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (avr_runtime.c's failure stop calls this, with interrupts off, before the USB console's end, in
// the build of a program that uses Pwm: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by its port from
// now on: PORTx's bit cleared first and the pin an output (both unseen while the compare output drives it), then the
// compare output off, which gives the pin to the port at once, mid-pulse too; Timer0 and Timer3 stop. D9's edges are its
// interrupt's, off with the rest: the compare output off too, or the last edge set would hold D9 high. A second call
// finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (u8 output = 0; output < OUTPUTS; output++)
    {
        if ((chipsharp_pwm_outputs & (1u << output)) != 0)
        {
            const __flash struct output *o = &outputs[output];
            const __flash struct timer *t = &timers[o->timer];
            REG(o->port + PORT_REGISTER) &= (u8)~o->mask;
            REG(o->port + DDR_REGISTER) |= o->mask;
            REG(t->control) &= (u8)~(o->compare | o->compare >> 1);
            REG(t->control_b) = 0;
            settings[o->timer] = 0;
        }
    }

    if ((chipsharp_pwm_outputs & (1u << D9)) != 0)
    {
        REG(TIMSK1) &= (u8)~OCIE1A;
        d9_running = 0;
        REG(PORT_B + PORT_REGISTER) &= (u8)~D9_BIT;
        REG(PORT_B + DDR_REGISTER) |= D9_BIT;
        REG(TCCR1A) = 0;
    }

    chipsharp_pwm_outputs = 0;
}
#endif
