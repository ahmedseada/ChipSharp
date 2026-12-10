// ChipSharp runtime for the Espressif ESP8266: ChipSharp.Hardware.Pwm, in software. The ESP8266EX datasheet's PWM is
// "implemented via software programming" (the SDKs' pwm.c drives the pins from FRC1's interrupt), and so is this one.
//
// Freestanding, like esp8266_runtime.c. Up to 8 pins at once (the target's "pwm"), each at its own frequency, 1 to 1000
// Hz (the target's "pwm.frequency"), on any of GPIO0-5, 9, 10 and 12-15. Each output's period and its time high are
// numbers of the CPU's cycles, and its edges times of the 64-bit count (esp8266_runtime.c): a period starts high (unless
// the time high is 0) at its start time, falls at the start plus the time high (unless that is the whole period) and the
// next starts a period on, so the frequency stays exact whatever the interrupt's delay is. A new duty or pulse is taken at
// the next period's start, so no period is cut short.
//
// FRC1 (timer_register.h, timer_struct.h; the RTOS SDK's hw_timer.c sets it up the same way) counts down from its LOAD at
// the bus's clock over 16 (3.25 MHz: CTRL's divider 4, TIMER_CLKDIV_16), its interrupt an edge one (CTRL's INTR_TYPE 0)
// that DPORT's EDGE_INT_ENABLE bit 1 lets through to CPU interrupt 9 (ETS_FRC_TIMER1_INUM, rom/ets_sys.h; an edge line of
// the core, which INTCLEAR clears). It is set for the soonest edge of every output each time: its handler makes every
// edge that is due, then sets it again. 23 bits of 16 cycles reach 2.58 s, more than the longest period (1 s at 1 Hz).
// An edge takes the interrupt's entry and return, some microseconds from the flash: so a few kHz on 8 pins would take
// most of the CPU, and the highest frequency is 1000 Hz. When the program fails, chipsharp_outputs_off (only in the build
// of a program that uses Pwm) takes every output low and stops FRC1.

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

#define FREQUENCY_MIN 1
#define FREQUENCY_MAX 1000
#define CHANNELS 8

// FRC1's tick: 16 of the CPU's cycles (the divider by 16)
#define FRC1_CYCLES 16u

struct pwm
{
    chipsharp_i32 pin;          // -1: free
    unsigned int period;        // cycles
    unsigned int high;          // cycles high from the period's start, taken at its start from next_high
    unsigned int next_high;     // what Duty or PulseMicroseconds set last
    unsigned long long edge;    // the count of the next edge
    unsigned int rising;        // the next edge is a period's start (else the fall)
};

static struct pwm outputs[CHANNELS] = {
    { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 },
    { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 }, { -1, 0, 0, 0, 0, 0 },
};

static unsigned int started;   // FRC1's interrupt is set up and on

static int pwm_pin(chipsharp_i32 pin)
{
    return pin >= 0 && pin < 16 && chipsharp_esp8266_iomux(pin) != 0;
}

static struct pwm *find(chipsharp_i32 pin)
{
    for (unsigned int i = 0; i < CHANNELS; i++)
    {
        if (outputs[i].pin == pin)
        {
            return &outputs[i];
        }
    }

    return 0;
}

// FRC1 set for the soonest edge (with the interrupts masked): stopped while LOAD is written, then counting down by 16 from
// the cycles to it, at least one tick; or left stopped when no output is on.
static void arm(unsigned long long now)
{
    unsigned long long soonest = ~0ull;
    for (unsigned int i = 0; i < CHANNELS; i++)
    {
        if (outputs[i].pin >= 0 && outputs[i].edge < soonest)
        {
            soonest = outputs[i].edge;
        }
    }

    ESP8266_FRC1_CTRL = 0;
    if (soonest == ~0ull)
    {
        return;
    }

    unsigned long long ticks = soonest > now ? (soonest - now) / FRC1_CYCLES : 0;
    if (ticks < 1)
    {
        ticks = 1;
    }
    else if (ticks > ESP8266_FRC1_MAX)
    {
        ticks = ESP8266_FRC1_MAX;
    }

    ESP8266_FRC1_LOAD = (uint32_t)ticks;
    ESP8266_FRC1_CTRL = ESP8266_FRC1_DIVIDE_BY_16 | ESP8266_FRC1_ENABLE;
}

// Every edge that is due (up to a few microseconds ahead, which the next interrupt would come too late for), each output
// as many as have passed.
static void edges(unsigned long long now)
{
    unsigned long long soon = now + 4u * ESP8266_TICKS_PER_MICROSECOND;
    for (unsigned int i = 0; i < CHANNELS; i++)
    {
        struct pwm *output = &outputs[i];
        while (output->pin >= 0 && output->edge <= soon)
        {
            unsigned int bit = 1u << output->pin;
            if (output->rising)
            {
                output->high = output->next_high;
                if (output->high == 0)
                {
                    ESP8266_GPIO_OUT_W1TC = bit;
                    output->edge += output->period;
                }
                else if (output->high >= output->period)
                {
                    ESP8266_GPIO_OUT_W1TS = bit;
                    output->edge += output->period;
                }
                else
                {
                    ESP8266_GPIO_OUT_W1TS = bit;
                    output->edge += output->high;
                    output->rising = 0;
                }
            }
            else
            {
                ESP8266_GPIO_OUT_W1TC = bit;
                output->edge += output->period - output->high;
                output->rising = 1;
            }
        }
    }
}

// FRC1's interrupt (CPU interrupt 9): cleared at FRC1 and at the core (an edge line), the due edges made, FRC1 set again.
void chipsharp_isr_irq9(void)
{
    ESP8266_FRC1_INT = 1u;
    esp8266_clear_cpu_interrupt(ESP8266_CPU_FRC1);
    unsigned long long now = chipsharp_esp8266_count();
    edges(now);
    arm(now);
}

static void check_pin(chipsharp_i32 pin)
{
    if (!pwm_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be a PWM output: the ESP8266's PWM, in "
            "software, is on GPIO 0-5, 9, 10 and 12-15. (Parameter 'pin')", pin, 0, 0, 0);
    }
}

static struct pwm *output_of(chipsharp_i32 pin)
{
    check_pin(pin);
    struct pwm *output = find(pin);
    if (output == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a PWM output: call Pwm.Output({0}, "
            "frequency) first.", pin, 0, 0, 0);
    }

    return output;
}

// Pwm.Output: the pin a PWM output at the frequency, low (no time high) until a duty or a pulse is set; its period's
// cycles the nearest to the CPU's 52 MHz over the frequency.
void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A PWM frequency of {0} Hz is not one the ESP8266 "
            "makes: its PWM, in software, runs at 1 to 1000 Hz. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    unsigned int ps = esp8266_interrupts_off();
    struct pwm *output = find(pin);
    if (output == 0)
    {
        output = find(-1);
    }

    if (output == 0)
    {
        esp8266_interrupts_back(ps);
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot be a PWM output: the ESP8266's PWM, "
            "in software, has {1} outputs at once and they are all in use: stop one with Pwm.Stop first.", pin, CHANNELS, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    unsigned long long now = chipsharp_esp8266_count();
    output->pin = pin;
    output->period = (ESP8266_CPU_HZ + (unsigned int)frequency / 2u) / (unsigned int)frequency;
    output->high = 0;
    output->next_high = 0;
    output->edge = now + output->period;
    output->rising = 1;
    if (!started)
    {
        ESP8266_EDGE_INT_ENABLE |= ESP8266_EDGE_INT_FRC1;
        esp8266_cpu_interrupt(ESP8266_CPU_FRC1, 1);
        started = 1;
    }

    arm(now);
    esp8266_interrupts_back(ps);
}

static void set_high(chipsharp_i32 pin, unsigned long long cycles)
{
    struct pwm *output = output_of(pin);
    unsigned int ps = esp8266_interrupts_off();
    output->next_high = cycles >= output->period ? output->period : (unsigned int)cycles;
    esp8266_interrupts_back(ps);
}

// Pwm.Duty: the part of each period the output is high, 0 to 1 (outside: the nearest end).
void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    struct pwm *output = output_of(pin);
    double part = duty <= 0.0 ? 0.0 : duty >= 1.0 ? 1.0 : duty;
    set_high(pin, (unsigned long long)(part * (double)output->period + 0.5));
}

// Pwm.PulseMicroseconds: the time high at the start of each period (at most the period).
void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    set_high(pin, microseconds <= 0 ? 0 : (unsigned long long)(unsigned int)microseconds * ESP8266_TICKS_PER_MICROSECOND);
}

// Pwm.Stop: the output off and the pin an input (no pull), as after start-up; its place free.
void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    struct pwm *output = output_of(pin);
    unsigned int ps = esp8266_interrupts_off();
    output->pin = -1;
    arm(chipsharp_esp8266_count());
    esp8266_interrupts_back(ps);
    ChipSharp_Runtime_PinInput(pin);
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop calls this, with interrupts masked, in the build of a program that uses Pwm:
// only it has chipsharp_outputs_off.h). With FRC1's interrupt masked no edge would come any more, and a pin high at that
// moment would stay high: each output's pin is driven low (it is a GPIO output already), its place freed, and FRC1
// stopped. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    for (unsigned int i = 0; i < CHANNELS; i++)
    {
        if (outputs[i].pin >= 0)
        {
            ESP8266_GPIO_OUT_W1TC = 1u << outputs[i].pin;
            outputs[i].pin = -1;
        }
    }

    ESP8266_FRC1_CTRL = 0;
}
#endif
