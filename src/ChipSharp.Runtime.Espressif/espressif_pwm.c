// ChipSharp runtime for Espressif's chips: PWM outputs, ChipSharp.Hardware.Pwm, on the LEDC (LED PWM controller), shared
// by the ESP32-C5 and the ESP32-S3.
//
// Freestanding, like the layer's other files. The LEDC has 4 timers and, on the C5, 6 channels (the S3: 8), all "low
// speed" (their registers take a new setting at the next period, which is what the contract asks for; neither chip has
// the ESP32's high-speed channels: soc_caps.h has no SOC_LEDC_SUPPORT_HS_MODE). A channel makes a PWM signal from a
// timer's count and goes to a pin through the GPIO matrix (the signals LEDC_LS_SIG_OUT0 to 5 on the C5, 0 to 5; on the S3
// 0 to 7, 73 to 80: ESP-IDF's gpio_sig_map.h), so any GPIO can be an output (the board's "pinFunctions.pwm" says which a
// program may use); one output per channel, on up to 4 frequencies at once: outputs at the same frequency share a timer.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: a channel and a timer at the frequency, the pin low
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel and (when it was the last) the timer free
//   chipsharp_outputs_off          the program has failed (only in the build of a program that uses Pwm, whose failure
//                                  stop calls it with interrupts off): every PWM pin the simple GPIO output driven low,
//                                  its channel's signal off
//
// A timer counts its clock source (the crystal on both: the C5's PCR_LEDC_SCLK_CONF XTAL, 48 MHz; the S3's LEDC_CONF
// APB_CLK_SEL 3, XTAL_CLK, 40 MHz) divided by CLK_DIV (a fraction: 10 bits and 8 fractional bits, ESP-IDF's
// LEDC_LL_FRACTIONAL_BITS) and wraps every 2^DUTY_RES counts: the frequency is the source over CLK_DIV * 2^DUTY_RES. The
// resolution is the finest that fits: the highest DUTY_RES, 1 to the chip's widest (ESP_LEDC_MAX_RESOLUTION: the C5's
// SOC_LEDC_TIMER_BIT_WIDTH, 20; on the S3 13, one less than its 14, as 100% duty is broken at 14 bits there: see
// esp32s3_chip.h), for which the divider is at least 1 (as ESP-IDF's ledc_find_suitable_duty_resolution finds it). A
// channel's duty is a count of 0 to 2^DUTY_RES (2^DUTY_RES is high all the time), its output high from the count HPOINT
// (0) for that many counts. The setting of a channel is the one ESP-IDF's ledc_set_duty does (ledc_duty_config): the
// duty, its fade parameters for a step of one (the chip's esp_ledc_one_step: the C5's in its gamma RAM, the S3's in
// CONF1), then DUTY_START and PARA_UP, which the channel takes over at the end of the period.
//
// What differs between the chips is their data (espressif.h lists it): the channels and their first signal, the widest
// resolution, the timer register's fields (the C5's DUTY_RES has 5 bits, the S3's 4, and the fields above it move with
// it), the clocks (the C5's PCR, the S3's SYSTEM_PERIP_CLK_EN0 and LEDC_CONF), the fade parameters' place, and the
// frequencies a timer makes (the lowest is the source over 1024 * 2^widest, the divider's most: 1 Hz on the C5, 5 Hz on
// the S3).
//
// A pin the chip does not have, a frequency it cannot make, an output too many or a fifth frequency, and a pin used
// before Pwm.Output stop the program with a message (chipsharp_hardware_failure, espressif_failures.c).

#include "chipsharp_hardware.h"
#include "espressif.h"

#define CHANNELS ESP_LEDC_CHANNELS
#define TIMERS 4
#define FREQUENCY_MIN ESP_LEDC_FREQUENCY_MIN
#define FREQUENCY_MAX ESP_LEDC_FREQUENCY_MAX
#define MAX_RESOLUTION ESP_LEDC_MAX_RESOLUTION

// the registers of the LEDC by channel (0x14 apart: CONF0, HPOINT, DUTY, CONF1, DUTY_R) and timer (8 apart: CONF, VALUE),
// the same on both chips (their SVDs)
#define CHANNEL_REG(channel, offset) (*(volatile uint32_t *)(LEDC_CH0_CONF0_ADDRESS + 0x14u * (unsigned int)(channel) + (offset)))
#define CONF0 0x00u
#define HPOINT 0x04u
#define DUTY 0x08u
#define CONF1 0x0cu
#define TIMER_CONF(timer) (*(volatile uint32_t *)(LEDC_TIMER0_CONF_ADDRESS + 8u * (unsigned int)(timer)))

static unsigned int started;           // the LEDC's clocks are on
static signed char channel_pin[CHANNELS];   // the pin a channel drives, or -1 (set by first use)
static unsigned char channel_timer[CHANNELS];
static unsigned int timer_hertz[TIMERS];    // the frequency a timer makes (0: free), the actual one
static unsigned int timer_bits[TIMERS];     // its resolution
static unsigned int timer_users[TIMERS];    // the channels on it

static void check_pin(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " ESP_CHIP_NAME " has no GPIO {0}: its pins "
            "are " ESP_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The channel that drives pin, after checking that it is a PWM output.
static int channel_of(chipsharp_i32 pin)
{
    check_pin(pin);
    for (int channel = 0; channel < CHANNELS; channel++)
    {
        if (started && channel_pin[channel] == pin && ESP_GPIO_OUT_SEL(pin) == ESP_LEDC_SIGNAL0 + (unsigned int)channel)
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a PWM output: call Pwm.Output({0}, "
        "frequency) first.", pin, 0, 0, 0);
}

static void start_ledc(void)
{
    for (int channel = 0; channel < CHANNELS; channel++)
    {
        channel_pin[channel] = -1;
    }

    // the LEDC's clocks on, out of reset, its timers on the crystal (the chip's: espressif.h)
    esp_ledc_start();
    started = 1;
}

// The highest resolution (1 to the chip's widest) at which a divider of at least 1 makes the frequency, and the divider
// (Q10.8) for it: source * 256 / (frequency * 2^bits).
static unsigned int find_divider(unsigned int hertz, unsigned int *bits)
{
    unsigned int source = esp_ledc_source_hz();
    unsigned int resolution = 1;
    while (resolution < MAX_RESOLUTION && (source >> (resolution + 1u)) >= hertz)
    {
        resolution++;
    }

    *bits = resolution;
    return (unsigned int)(((unsigned long long)source << 8) / ((unsigned long long)hertz << resolution));
}

// Sets up a timer for the frequency as ESP-IDF's ledc_timer_config does (ledc_set_timer_params, then ledc_timer_resume
// and ledc_timer_rst): the divider and resolution written with the counter held in reset (RST, set after reset too), then
// PARA_UP, so that the timer takes them at once (it takes them at its next overflow otherwise, and a counter that has
// never run, with the divider 0 of reset, never overflows), then the counter let go, not paused: counting from 0.
static void start_timer(int timer, unsigned int hertz)
{
    unsigned int bits;
    unsigned int divider = find_divider(hertz, &bits);
    unsigned int value = (bits << ESP_LEDC_TIMER_DUTY_RES_POS) | (divider << ESP_LEDC_TIMER_CLK_DIV_POS);
    TIMER_CONF(timer) = value | ESP_LEDC_TIMER_RST;
    TIMER_CONF(timer) = value | ESP_LEDC_TIMER_RST | ESP_LEDC_TIMER_PARA_UP;
    TIMER_CONF(timer) = value;
    timer_bits[timer] = bits;
    // the frequency it makes: source / (divider / 256 * 2^bits)
    timer_hertz[timer] = (unsigned int)(((unsigned long long)esp_ledc_source_hz() << 8) / ((unsigned long long)divider << bits));
}

// Gives the channel its duty, in counts of its timer (0 to 2^bits), to start at the next period.
static void set_duty(int channel, unsigned int counts)
{
    CHANNEL_REG(channel, HPOINT) = 0;
    CHANNEL_REG(channel, DUTY) = counts << 4; // 4 fractional bits
    esp_ledc_one_step(channel);
    CHANNEL_REG(channel, CONF0) |= ESP_LEDC_SIG_OUT_EN;
    CHANNEL_REG(channel, CONF1) |= ESP_LEDC_DUTY_START;
    CHANNEL_REG(channel, CONF0) |= ESP_LEDC_PARA_UP;
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    check_pin(pin);
    if (!started)
    {
        return;
    }

    for (int channel = 0; channel < CHANNELS; channel++)
    {
        if (channel_pin[channel] != pin)
        {
            continue;
        }

        unsigned int enabled = esp_interrupts_off();
        // the signal off, idle low (ESP-IDF's ledc_stop), which the channel takes at its timer's next overflow; the pin
        // an input as Pin.Input leaves it. The last channel's timer is only marked free, not paused, as ledc_stop leaves
        // it: a paused counter never overflows, so the channel would never take the stop (nor, used again on another
        // timer, its new one)
        CHANNEL_REG(channel, CONF0) = (CHANNEL_REG(channel, CONF0) & ~(ESP_LEDC_SIG_OUT_EN | ESP_LEDC_IDLE_LV))
            | ESP_LEDC_PARA_UP;
        channel_pin[channel] = -1;
        int timer = channel_timer[channel];
        if (--timer_users[timer] == 0)
        {
            timer_hertz[timer] = 0;
        }

        esp_interrupts_back(enabled);
        ChipSharp_Runtime_PinInput(pin);
        return;
    }
}

#if __has_include("chipsharp_outputs_off.h")
// The program has failed (the failure stop calls this, with interrupts off, in the build of a program that uses Pwm: only
// it has chipsharp_outputs_off.h). Each PWM pin is driven low by the GPIO block from now on: its GPIO_OUT bit cleared and
// its GPIO_ENABLE bit set first, then the simple GPIO output selected in the matrix in place of the channel's signal,
// which takes the pin at once, mid-pulse too; then the channel's signal off, idle low. A second call finds nothing left
// on.
void chipsharp_outputs_off(void)
{
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        int pin = channel_pin[channel];
        if (pin < 0)
        {
            continue;
        }

        ESP_GPIO(GPIO_OUT_W1TC, GPIO_OUT1_W1TC, pin) = ESP_GPIO_BIT(pin);
        ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, pin) = ESP_GPIO_BIT(pin);
        ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
        CHANNEL_REG(channel, CONF0) = (CHANNEL_REG(channel, CONF0) & ~(ESP_LEDC_SIG_OUT_EN | ESP_LEDC_IDLE_LV))
            | ESP_LEDC_PARA_UP;
        channel_pin[channel] = -1;
        timer_users[channel_timer[channel]] = 0;
        timer_hertz[channel_timer[channel]] = 0;
    }
}
#endif

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " ESP_CHIP_NAME " cannot make a PWM frequency of "
            "{0} Hz: it makes " ESP_LEDC_FREQUENCIES_TEXT ". (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    ChipSharp_Runtime_PwmStop(pin); // an output on this pin before starts afresh
    unsigned int enabled = esp_interrupts_off();
    if (!started)
    {
        start_ledc();
    }

    unsigned int bits;
    unsigned int divider = find_divider((unsigned int)frequency, &bits);
    unsigned int actual = (unsigned int)(((unsigned long long)esp_ledc_source_hz() << 8) / ((unsigned long long)divider << bits));
    int timer = -1;
    for (int t = 0; t < TIMERS; t++)
    {
        if (timer_users[t] != 0 && timer_hertz[t] == actual)
        {
            timer = t;
            break;
        }
    }

    if (timer < 0)
    {
        for (int t = 0; t < TIMERS; t++)
        {
            if (timer_users[t] == 0)
            {
                timer = t;
                break;
            }
        }
    }

    int channel = -1;
    for (int c = 0; c < CHANNELS; c++)
    {
        if (channel_pin[c] < 0)
        {
            channel = c;
            break;
        }
    }

    if (timer < 0 || channel < 0)
    {
        esp_interrupts_back(enabled);
        if (channel < 0)
        {
            chipsharp_hardware_failure("System.InvalidOperationException: The " ESP_CHIP_NAME " has " ESP_LEDC_CHANNELS_TEXT
                " PWM outputs (LEDC channels), and all are in use: stop one with Pwm.Stop before starting GPIO {0}.", pin, 0,
                0, 0);
        }

        chipsharp_hardware_failure("System.InvalidOperationException: The " ESP_CHIP_NAME " has 4 PWM timers, one for each "
            "frequency, and all are in use at other frequencies than {0} Hz: give GPIO {1} the frequency of an output "
            "that runs, or stop one with Pwm.Stop first.", frequency, pin, 0, 0);
    }

    if (timer_users[timer] == 0)
    {
        start_timer(timer, (unsigned int)frequency);
    }

    timer_users[timer]++;
    channel_pin[channel] = (signed char)pin;
    channel_timer[channel] = (unsigned char)timer;
    CHANNEL_REG(channel, CONF0) = (unsigned int)timer; // timer_sel, the signal off, idle low
    set_duty(channel, 0);
    esp_pad(pin, 0);
    esp_open_drain(pin, 0);
    esp_connect_output(pin, ESP_LEDC_SIGNAL0 + (unsigned int)channel);
    esp_interrupts_back(enabled);
}

// Sets the duty of pin's output, in counts of its timer, from 0 to 2^bits.
static void level(chipsharp_i32 pin, unsigned int counts)
{
    int channel = channel_of(pin);
    unsigned int enabled = esp_interrupts_off();
    unsigned int full = 1u << timer_bits[channel_timer[channel]];
    set_duty(channel, counts > full ? full : counts);
    esp_interrupts_back(enabled);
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
    level(pin, (unsigned int)(duty * full + 0.5));
}

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    int channel = channel_of(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    unsigned int timer = channel_timer[channel];
    unsigned int hertz = timer_hertz[timer];
    unsigned int full = 1u << timer_bits[timer];
    // a pulse of a period or more is high all the time; else counts = microseconds * hertz * 2^bits / 1000000, rounded
    // (the product is below 10^6 * 10^6 * 2^20 < 2^63)
    if ((unsigned long long)(unsigned int)microseconds * hertz >= 1000000ull)
    {
        level(pin, full);
        return;
    }

    level(pin, (unsigned int)(((unsigned long long)(unsigned int)microseconds * hertz * full + 500000ull) / 1000000ull));
}

// The pulse counters (PulseCounter, on the PCNT), in this file's object, on a chip whose header has them (the S3, the
// C6): espressif_pulse_counter.h says why.
#ifdef ESP_PCNT_UNITS
#include "espressif_pulse_counter.h"
#endif

// The bit streams (Bitstream, on the RMT), in this file's object too, on a chip whose header has them:
// espressif_bitstream.h says why.
#ifdef ESP_RMT_TX_CHANNELS
#include "espressif_bitstream.h"
#endif
