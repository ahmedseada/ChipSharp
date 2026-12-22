// ChipSharp runtime for the Espressif ESP32: PWM outputs, ChipSharp.Hardware.Pwm, on the LEDC (LED PWM controller).
//
// Freestanding, like esp32_runtime.c. The ESP32's LEDC (0x3ff59000; TRM v5, chapter 28) has two groups: eight high-speed
// channels driven by four high-speed timers, and eight low-speed channels driven by four low-speed timers (a channel
// takes a timer of its own group only). A channel's signal goes to a pin through the GPIO matrix (gpio_sig_map.h:
// LEDC_HS_SIG_OUT0_IDX 71 to 78, LEDC_LS_SIG_OUT0_IDX 79 to 86: the channel numbered here 0 to 15 is signal 71 + n), so
// any pin that can drive is an output (the board's "pinFunctions.pwm" says which a program may use): up to 16 outputs at
// once on up to 8 frequencies, the outputs at the same frequency sharing a timer of their group. The high-speed group is
// used first.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: a channel and a timer at the frequency (1 to 1000000 Hz), the pin low
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period (a servo's pulse)
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel and (when it was the last) the timer free
//   esp32_pwm_off                  the program has failed (esp32_adc.c's chipsharp_outputs_off, only in the build of a
//                                  program that uses Pwm or Dac, with interrupts masked): every PWM pin the simple GPIO
//                                  output driven low, its channel's signal off
//
// The clock. Every timer counts APB (40 MHz here): a high-speed timer with TICK_SEL 1 (APB_CLK; 0 is REF_TICK), a
// low-speed one with TICK_SEL 1 (SLOW_CLK) and LEDC_CONF's APB_CLK_SEL 1, which makes SLOW_CLK the APB too (else the 8 MHz
// RC_FAST; TRM 28.2.2; ESP-IDF's ledc_ll_set_slow_clk_sel). The timer divides it by CLK_DIV, a fixed-point number of 10
// integer and 8 fractional bits from 1 to 1023 + 255/256, and wraps every 2^DUTY_RES counts: the frequency is APB over
// CLK_DIV * 2^DUTY_RES (TRM 28.2.2). The finest resolution that fits is the highest DUTY_RES for which the divider is at
// least 1 (ESP-IDF's ledc_find_suitable_duty_resolution), up to 19 bits, not the counter's 20: with 20, a duty of 2^20
// (always high) is not reachable on the ESP32 ("due to a hardware bug, 100% duty cycle (i.e. 2**duty_res) is not reachable
// when the binded timer selects the maximum duty resolution", ESP-IDF's ledc.c, ledc_channel_config). There the divider is
// between 1 and 2 and its 256ths are coarse (1 kHz at 15 bits is 998.4 Hz), so of that resolution and the four below it
// the one whose divider, rounded to the nearest 256th as ESP-IDF's ledc_calculate_divisor rounds it, makes the frequency
// nearest is taken, the finer on a tie: 14 bits at 1 kHz (exactly), 16 at a servo's 50 Hz, 5 at 1 MHz. Every frequency
// here keeps CLK_DIV * 2^DUTY_RES >= 40, above the TRM's limit of 8 (28.2.2.1).
//
// A channel's output is high from the count HPOINT (0) for DUTY counts (the register has 4 fractional bits more, 0 here),
// low for the rest; a duty of 2^DUTY_RES is high all the time (TRM 28.2.3). A new duty is set as ESP-IDF's
// ledc_set_duty_with_hpoint and ledc_update_duty set it: HPOINT, DUTY, CONF1's fade of one step (DUTY_INC 1, DUTY_NUM 1,
// DUTY_CYCLE 1, DUTY_SCALE 0), SIG_OUT_EN, then DUTY_START, which the channel takes at its next period. The high-speed
// group takes it from there itself; the low-speed group only once the channel's PARA_UP is set too, and a low-speed timer
// takes its divider and resolution only once its PARA_UP is set (TRM 28.2.2: the high-speed counter and divider are
// glitch-free, "the low-speed counter and divider will update these values only when LEDC_LSTIMERx_PARA_UP is set";
// ESP-IDF's ledc_ls_timer_update and ledc_ls_channel_update). On the ESP32 a duty must not be set while the one before is
// still being taken: DUTY_START clears itself when the step is done, a period or two later, and the next waits for it
// (ESP-IDF's ledc_ll_set_duty_start: "this is necessary on ESP32 only, otherwise, internal logic might mess up", and
// _ledc_fade_hw_acquire's wait; TRM 28.2.3: "Configure the second fade only after LEDC_DUTY_CHNG_END_HSCHn ... is
// generated"), so a second Pwm.Duty or PulseMicroseconds within a period waits until the first is taken (at most 3 periods
// here, then it goes on). The fade is never decremental, so the duty overflow of ESP32 errata LEDC-3.12 (decremental fade,
// a scale of 1 and a duty of 2^DUTY_RES) cannot happen.
//
// A pin that cannot drive, a frequency the LEDC cannot make, a 17th output or a 9th frequency, and a pin used before
// Pwm.Output stop the program with a message (chipsharp_hardware_failure, esp32_failures.c).

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define CHANNELS 16          // 0-7 the high-speed channels, 8-15 the low-speed ones
#define TIMERS 8             // 0-3 the high-speed timers, 4-7 the low-speed ones
#define GROUP_SIZE_CHANNELS 8
#define GROUP_SIZE_TIMERS 4
#define FREQUENCY_MIN 1
#define FREQUENCY_MAX 1000000
#define MAX_RESOLUTION 19u   // the 20-bit counter less one: 100% at 20 bits is not reachable (above)
#define MAX_DIVIDER 0x3ffffu // CLK_DIV's 18 bits: 1023 + 255/256

// Channel n (0-15) is LEDC_HSCHn (n < 8) or LEDC_LSCH(n-8), its registers 0x14 apart in that order from LEDC_HSCH0_CONF0
// (CONF0, HPOINT, DUTY, CONF1); timer t (0-7) LEDC_HSTIMERt or LEDC_LSTIMER(t-4), 8 apart from LEDC_HSTIMER0_CONF
#define CHANNEL_REG(channel, offset) (*(volatile uint32_t *)(LEDC_HSCH0_CONF0_ADDRESS + 0x14u * (unsigned int)(channel) + (offset)))
#define CONF0 0x00u
#define HPOINT 0x04u
#define DUTY 0x08u
#define CONF1 0x0cu
#define TIMER_CONF(timer) (*(volatile uint32_t *)(LEDC_HSTIMER0_CONF_ADDRESS + 8u * (unsigned int)(timer)))

// CONF0: TIMER_SEL (bits 0-1), SIG_OUT_EN (2), IDLE_LV (3), PARA_UP (4, the low-speed channels'); CONF1: DUTY_SCALE (0-9),
// DUTY_CYCLE (10-19), DUTY_NUM (20-29), DUTY_INC (30), DUTY_START (31); a timer's CONF: DUTY_RES (0-4), DIV_NUM (5-22),
// PAUSE (23), RST (24), TICK_SEL (25), PARA_UP (26, the low-speed timers')
#define SIG_OUT_EN LEDC_HSCH0_CONF0_SIG_OUT_EN_MASK
#define IDLE_LV LEDC_HSCH0_CONF0_IDLE_LV_MASK
#define CHANNEL_PARA_UP LEDC_LSCH0_CONF0_PARA_UP_MASK
#define DUTY_START LEDC_HSCH0_CONF1_DUTY_START_MASK
#define ONE_STEP (LEDC_HSCH0_CONF1_DUTY_INC_MASK | LEDC_HSCH0_CONF1_DUTY_NUM(1) | LEDC_HSCH0_CONF1_DUTY_CYCLE(1))
#define TIMER_RST LEDC_HSTIMER0_CONF_RST_MASK
#define TIMER_APB LEDC_HSTIMER0_CONF_TICK_SEL_MASK
#define TIMER_PARA_UP LEDC_LSTIMER0_CONF_PARA_UP_MASK

// The output signal of channel 0 (LEDC_HS_SIG_OUT0_IDX); channel n's is 71 + n, the low-speed ones' following on (79)
#define SIGNAL_CHANNEL0 71u

static unsigned int started;                 // the LEDC's clock is on and it is set up
static signed char channel_pin[CHANNELS];    // the pin a channel drives, or -1
static unsigned char channel_timer[CHANNELS]; // its timer, 0-7
static unsigned int timer_divider[TIMERS];   // a timer's CLK_DIV (Q10.8); 0 while it is free
static unsigned char timer_bits[TIMERS];     // its resolution
static unsigned char timer_users[TIMERS];    // the channels on it

static int low_speed(int channel)
{
    return channel >= GROUP_SIZE_CHANNELS;
}

static void check_pin(chipsharp_i32 pin)
{
    if (!esp32_output_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a PWM output: the ESP32's "
            "outputs are GPIO 0-19, 21-23, 25-27, 32 and 33 (34-39 are inputs only). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The channel that drives pin, after checking that it is a PWM output.
static int channel_of(chipsharp_i32 pin)
{
    check_pin(pin);
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        if (channel_pin[channel] == pin)
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a PWM output: call Pwm.Output({0}, "
        "frequency) first.", pin, 0, 0, 0);
}

// The LEDC's clock on and its registers reset (ESP-IDF's ledc_ll_enable_bus_clock and ledc_ll_enable_reset_reg: DPORT's
// LEDC bits), the low-speed group's SLOW_CLK the APB.
static void start_ledc(void)
{
    for (int channel = 0; channel < CHANNELS; channel++)
    {
        channel_pin[channel] = -1;
    }

    esp32_peripheral_reset(DPORT_PERIP_CLK_EN_LEDC_CLK_EN_MASK);
    LEDC_CONF = LEDC_CONF_APB_CLK_SEL_MASK;
    started = 1;
}

// The resolution and the divider (Q10.8) for the frequency (above): of the highest resolution (1 to 19 bits) at which a
// divider of at least 1 makes it and the four below, the one whose rounded divider, APB * 256 / (hertz * 2^bits), comes
// nearest. Its error is |APB * 256 - hertz * divider * 2^bits| over about APB * 256 for every candidate, so the numerators
// compare.
static unsigned int find_divider(unsigned int hertz, unsigned int *bits)
{
    unsigned int highest = 1;
    while (highest < MAX_RESOLUTION && (ESP32_APB_HZ >> (highest + 1u)) >= hertz)
    {
        highest++;
    }

    unsigned long long target = (unsigned long long)ESP32_APB_HZ << 8;
    unsigned long long best_error = ~0ull;
    unsigned int best_divider = 256u;
    *bits = highest;
    for (unsigned int resolution = highest; resolution >= 1u && resolution + 4u >= highest; resolution--)
    {
        unsigned long long precision = (unsigned long long)hertz << resolution;
        unsigned long long divider = (target + precision / 2u) / precision;
        if (divider < 256u || divider > MAX_DIVIDER)
        {
            continue;
        }

        unsigned long long made = precision * divider;
        unsigned long long error = made > target ? made - target : target - made;
        if (error < best_error)
        {
            best_error = error;
            best_divider = (unsigned int)divider;
            *bits = resolution;
        }
    }

    return best_divider;
}

// Waits until the channel's last duty is taken (DUTY_START clear), then returns with the interrupts masked (the PS to
// give back): at most three periods of its timer and a millisecond, then it goes on anyway.
static unsigned int duty_done(int channel)
{
    unsigned int timer = channel_timer[channel];
    unsigned long long period = (unsigned long long)timer_divider[timer] * (1u << timer_bits[timer])
        * ESP32_TICKS_PER_MICROSECOND / (ESP32_APB_HZ / 1000000u) / 256u;
    unsigned long long deadline = esp32_ticks() + 3u * period + 1000u * ESP32_TICKS_PER_MICROSECOND;
    for (;;)
    {
        unsigned int ps = esp32_interrupts_off();
        if ((CHANNEL_REG(channel, CONF1) & DUTY_START) == 0 || esp32_ticks() > deadline)
        {
            return ps;
        }

        esp32_interrupts_back(ps);
    }
}

// Gives the channel its duty, in counts of its timer (0 to 2^bits), from its next period: the update before taken first.
static void set_duty(int channel, unsigned int counts)
{
    unsigned int ps = duty_done(channel);
    CHANNEL_REG(channel, HPOINT) = 0;
    CHANNEL_REG(channel, DUTY) = counts << 4; // 4 fractional bits
    CHANNEL_REG(channel, CONF1) = ONE_STEP;
    CHANNEL_REG(channel, CONF0) |= SIG_OUT_EN;
    CHANNEL_REG(channel, CONF1) = ONE_STEP | DUTY_START;
    if (low_speed(channel))
    {
        CHANNEL_REG(channel, CONF0) |= CHANNEL_PARA_UP;
    }

    esp32_interrupts_back(ps);
}

// Sets up a timer: its divider and resolution with the APB as its clock, held in reset meanwhile, then counting (a
// low-speed one's settings taken over with its PARA_UP).
static void start_timer(int timer, unsigned int divider, unsigned int bits)
{
    uint32_t value = LEDC_HSTIMER0_CONF_DUTY_RES(bits) | LEDC_HSTIMER0_CONF_DIV_NUM(divider) | TIMER_APB;
    TIMER_CONF(timer) = value | TIMER_RST;
    TIMER_CONF(timer) = value;
    if (timer >= GROUP_SIZE_TIMERS)
    {
        TIMER_CONF(timer) = value | TIMER_PARA_UP;
    }

    timer_divider[timer] = divider;
    timer_bits[timer] = (unsigned char)bits;
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    check_pin(pin);
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        if (channel_pin[channel] != pin)
        {
            continue;
        }

        // the signal off, idle low (ESP-IDF's ledc_stop), once the last duty is taken; a low-speed channel takes it with
        // its PARA_UP, at its timer's next overflow. The last channel's timer is only marked free, not paused, as
        // ledc_stop leaves it (it pauses no timer): a paused counter never overflows, so the channel would never take the
        // stop, nor clear a DUTY_START, nor, used again on another timer, take its new one (the same as the C5's and the
        // S3's, espressif_pwm.c). A timer used again is set up afresh from reset (start_timer).
        unsigned int ps = duty_done(channel);
        uint32_t conf0 = CHANNEL_REG(channel, CONF0) & ~(SIG_OUT_EN | IDLE_LV);
        CHANNEL_REG(channel, CONF0) = conf0 | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
        channel_pin[channel] = -1;
        int timer = channel_timer[channel];
        if (--timer_users[timer] == 0)
        {
            timer_divider[timer] = 0;
        }

        // the pin no longer the channel's (the simple GPIO output again, whose driver GPIO_ENABLE turns off): an input
        ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
        esp32_interrupts_back(ps);
        ChipSharp_Runtime_PinInput(pin);
        return;
    }
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (esp32_adc.c's chipsharp_outputs_off calls this, with interrupts masked, in the build of a
// program that uses Pwm or Dac: only it has chipsharp_outputs_off.h). Each PWM pin is driven low by the GPIO from now on:
// its GPIO_OUT bit cleared first, then the simple GPIO output selected in the matrix in place of the channel's signal
// (GPIO_ENABLE's bit is set already: esp32_connect_output), which takes the pin at once, mid-pulse too; then the
// channel's signal off, idle low, without waiting for a duty still being taken. A second call finds nothing left on.
void esp32_pwm_off(void)
{
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        int pin = channel_pin[channel];
        if (pin < 0)
        {
            continue;
        }

        ESP32_GPIO_OUT_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
        ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
        ESP32_GPIO_ENABLE_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
        uint32_t conf0 = CHANNEL_REG(channel, CONF0) & ~(SIG_OUT_EN | IDLE_LV);
        CHANNEL_REG(channel, CONF0) = conf0 | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
        channel_pin[channel] = -1;
        timer_users[channel_timer[channel]] = 0;
        timer_divider[channel_timer[channel]] = 0;
    }
}
#endif

// A timer of the group from first to first + GROUP_SIZE_TIMERS that runs the divider and resolution and has a free
// channel in its group, else a free timer of the group with a free channel; -1 when none. *channel is the channel.
static int find_timer(int first, unsigned int divider, unsigned int bits, int *channel)
{
    int free_channel = -1;
    int first_channel = first / GROUP_SIZE_TIMERS * GROUP_SIZE_CHANNELS;
    for (int c = first_channel; c < first_channel + GROUP_SIZE_CHANNELS && free_channel < 0; c++)
    {
        if (channel_pin[c] < 0)
        {
            free_channel = c;
        }
    }

    if (free_channel < 0)
    {
        return -1;
    }

    *channel = free_channel;
    for (int t = first; t < first + GROUP_SIZE_TIMERS; t++)
    {
        if (timer_users[t] != 0 && timer_divider[t] == divider && timer_bits[t] == bits)
        {
            return t;
        }
    }

    for (int t = first; t < first + GROUP_SIZE_TIMERS; t++)
    {
        if (timer_users[t] == 0)
        {
            return t;
        }
    }

    return -1;
}

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32 cannot make a PWM frequency of {0} Hz: "
            "it makes 1 Hz to 1000000 Hz. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    ChipSharp_Runtime_PwmStop(pin); // an output on this pin before starts afresh
    unsigned int ps = esp32_interrupts_off();
    if (!started)
    {
        start_ledc();
    }

    unsigned int bits;
    unsigned int divider = find_divider((unsigned int)frequency, &bits);
    int channel = -1;
    int timer = find_timer(0, divider, bits, &channel);
    if (timer < 0)
    {
        timer = find_timer(GROUP_SIZE_TIMERS, divider, bits, &channel);
    }

    if (timer < 0)
    {
        esp32_interrupts_back(ps);
        int used = 0;
        for (int c = 0; c < CHANNELS; c++)
        {
            used += channel_pin[c] >= 0;
        }

        if (used == CHANNELS)
        {
            chipsharp_hardware_failure("System.InvalidOperationException: The ESP32 has 16 PWM outputs (LEDC channels), "
                "and all are in use: stop one with Pwm.Stop before starting GPIO {0}.", pin, 0, 0, 0);
        }

        chipsharp_hardware_failure("System.InvalidOperationException: The ESP32 has 8 PWM timers, 4 for the 8 "
            "high-speed outputs and 4 for the 8 low-speed ones, one for each frequency, and the ones with a free output "
            "are in use at other frequencies than {0} Hz: give GPIO {1} the frequency of an output that runs, or stop one "
            "with Pwm.Stop first.", frequency, pin, 0, 0);
    }

    if (timer_users[timer] == 0)
    {
        start_timer(timer, divider, bits);
    }

    timer_users[timer]++;
    channel_pin[channel] = (signed char)pin;
    channel_timer[channel] = (unsigned char)timer;
    // the timer of the channel's own group (TIMER_SEL 0-3), the signal off and idle low until set_duty
    CHANNEL_REG(channel, CONF0) = (unsigned int)timer % GROUP_SIZE_TIMERS | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
    esp32_interrupts_back(ps);
    set_duty(channel, 0);

    ps = esp32_interrupts_off();
    esp32_select(chipsharp_esp32_pad(pin), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(pin, 0);
    esp32_connect_output(pin, SIGNAL_CHANNEL0 + (unsigned int)channel);
    esp32_interrupts_back(ps);
}

// Sets the duty of pin's output, in counts of its timer, from 0 to 2^bits.
static void level(int channel, unsigned int counts)
{
    unsigned int full = 1u << timer_bits[channel_timer[channel]];
    set_duty(channel, counts > full ? full : counts);
}

void ChipSharp_Runtime_PwmDuty(chipsharp_i32 pin, chipsharp_f64 duty)
{
    int channel = channel_of(pin);
    if (!(duty >= 0.0 && duty <= 1.0))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A duty cycle is from 0 (always low) to 1 "
            "(always high). (Parameter 'duty')", 0, 0, 0, 0);
    }

    double full = (double)(1u << timer_bits[channel_timer[channel]]);
    level(channel, (unsigned int)(duty * full + 0.5));
}

// A count of the timer is CLK_DIV / 256 APB cycles, 40 a microsecond: counts = microseconds * 40 * 256 / CLK_DIV, rounded;
// a pulse of a period or more is high all the time.
void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    int channel = channel_of(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    unsigned int divider = timer_divider[channel_timer[channel]];
    unsigned long long counts = ((unsigned long long)(unsigned int)microseconds * (ESP32_APB_HZ / 1000000u) * 256u
        + divider / 2u) / divider;
    level(channel, counts > 0xffffffffull ? 0xffffffffu : (unsigned int)counts);
}

// The pulse counters (PulseCounter, on the PCNT), in this file's object: esp32_pulse_counter.h says why.
#include "esp32_pulse_counter.h"

// The bit streams (Bitstream, on the RMT), in this file's object too: esp32_bitstream.h says why.
#include "esp32_bitstream.h"

// The I2S buses (I2s, on I2S0 and I2S1), in this file's object too: esp32_i2s.h says why.
#include "esp32_i2s.h"

// A camera's parallel bus (CameraBus, on I2S0), only in the build of a program that uses it: esp32_camera.h.
#if __has_include("esp32_camera.h")
#include "esp32_camera.h"
#endif

// The SD bus (SdBus, on the SD/MMC host), only in the build of a program that uses it: esp32_sdmmc.h.
#if __has_include("esp32_sdmmc.h")
#include "esp32_sdmmc.h"
#endif
