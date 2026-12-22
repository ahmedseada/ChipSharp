// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"): PWM outputs,
// ChipSharp.Hardware.Pwm, on the LEDC (LED PWM controller), in a program that uses Wifi (Wi-Fi wave 2, piece E2a). Each
// chip's half is its freestanding driver with the same behaviour, pins, frequencies and messages: the S3's the shared
// layer's espressif_pwm.c with the S3's data (esp32s3_chip.h), the ESP32's esp32_pwm.c; why not ESP-IDF's LEDC driver, and
// what stays ESP-IDF's: espidf_analog.h.
//
//   ChipSharp_Runtime_PwmOutput    Pwm.Output: a channel and a timer at the frequency, the pin low
//   ChipSharp_Runtime_PwmDuty      Pwm.Duty: the part of each period the output is high, 0 to 1
//   ChipSharp_Runtime_PwmPulse     Pwm.PulseMicroseconds: how long the output is high each period
//   ChipSharp_Runtime_PwmStop      Pwm.Stop: the pin an input again, the channel and (when it was the last) the timer free
//   outputs_off                    the program has failed (the glue's chipsharp_halt_failure, with interrupts off, once a
//                                  Pwm.Output or Dac.Output has set chipsharp_espidf_outputs_off): every PWM pin the simple
//                                  GPIO output driven low, its channel's signal off; then the DAC's outputs (espidf_dac.c)
//
// The LEDC's registers are ESP-IDF's ledc_dev_t (soc/<chip>/register/soc/ledc_struct.h: channel_group[g].channel[c] and
// timer_group[g].timer[t], the same layout on both chips), their bits soc/<chip>/register/soc/ledc_reg.h's, written as
// whole registers in the freestanding drivers' order; its clock on and its registers reset under ESP-IDF's lock
// (hal/ledc_ll.h ledc_ll_enable_bus_clock and ledc_ll_reset_register in PERIPH_RCC_ATOMIC: ESP-IDF's ledc.c,
// ledc_ll_enable_bus_clock at the first ledc_timer_config). Nothing in an ESP-IDF Wi-Fi app uses the LEDC but the program.
//
// The ESP32-S3 (espressif_pwm.c's comment has the whole of it): 8 low-speed channels (soc_caps.h SOC_LEDC_CHANNEL_NUM),
// their signals LEDC_LS_SIG_OUT0-7, 73 to 80 (gpio_sig_map.h), any GPIO through the GPIO matrix, on up to 4 frequencies
// (4 timers); the timers count the 40 MHz crystal (LEDC_CONF's APB_CLK_SEL 3, ledc_ll_set_slow_clk_sel's
// LEDC_SLOW_CLK_XTAL, TICK_SEL 0), as in the freestanding build, so every frequency and duty count is the same; 13 bits
// at most (100% duty is broken at the counter's 14: esp32s3_chip.h); 5 Hz to 1 MHz.
//
// The ESP32 (esp32_pwm.c's comment has the whole of it): 8 high-speed channels and 8 low-speed ones, their signals
// LEDC_HS_SIG_OUT0-7 (71 to 78) then LEDC_LS_SIG_OUT0-7 (79 to 86), on 4 high-speed and 4 low-speed timers, the
// high-speed group first; any pin with an output driver; 19 bits at most; 1 Hz to 1 MHz. The timers count APB (TICK_SEL
// 1; LEDC_CONF's APB_CLK_SEL 1 for the low-speed group's SLOW_CLK), which ESP-IDF runs at 80 MHz with the CPU at 160 MHz
// (soc/esp32/include/soc/soc.h APB_CLK_FREQ; the freestanding build's APB is the crystal's 40 MHz): the same
// frequencies 1 Hz to 1 MHz, each at one bit more of resolution where the divider allows (find_divider), and the same
// rules for a duty that is still being taken.
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv") run the S3's lines with their own data under
// CONFIG_IDF_TARGET_ARCH_RISCV, the freestanding layer's espressif_pwm.c with esp32c3_chip.h's, esp32c6_chip.h's and
// esp32c5_chip.h's: 6 low-speed channels (soc_caps.h SOC_LEDC_CHANNEL_NUM), their signals LEDC_LS_SIG_OUT0-5
// (gpio_sig_map.h: the C3's 45 to 50, the C6's and the C5's 0 to 5), any GPIO through the GPIO matrix, on up to 4
// frequencies; the timers count the crystal (the C5's 48 MHz); 13 bits at most and 5 Hz to 1 MHz on the C3, 20 bits and
// 1 Hz to 1 MHz on the C6 and the C5 (their 20-bit timers). The C3's LEDC is the S3's (LEDC_CONF's APB_CLK_SEL 3 for the
// crystal, the fade of one step in CONF1). The C6's and the C5's take their clock from PCR (PCR_LEDC_SCLK_CONF:
// ledc_ll_set_slow_clk_sel's LEDC_SLOW_CLK_XTAL, ledc_ll_enable_clock) and a duty's fade from the channel's gamma RAM (one
// range of one step: ledc_ll_set_fade_param_range, ledc_ll_set_range_number), as their freestanding builds' esp_ledc_start
// and esp_ledc_one_step write them.
//
// A pin the chip does not have (or, on the ESP32, cannot drive), a frequency it cannot make, an output too many or a
// timer too many, and a pin used before Pwm.Output stop the program with the freestanding build's message
// (chipsharp_hardware_failure, espressif_failures.c).

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_private/periph_ctrl.h"
#include "soc/soc.h"
#include "soc/gpio_sig_map.h"
#include "soc/ledc_reg.h"
#include "soc/ledc_struct.h"
#include "hal/ledc_ll.h"
#include "espidf_analog.h"

// The DAC's part of the failure stop (espidf_analog.h): here, so that it is there on the S3 too, which has no DAC
void (*espidf_dac_outputs_off)(void);

#if CONFIG_IDF_TARGET_ESP32

#define CHANNELS 16          // 0-7 the high-speed channels, 8-15 the low-speed ones
#define TIMERS 8             // 0-3 the high-speed timers, 4-7 the low-speed ones
#define GROUP_CHANNELS 8
#define GROUP_TIMERS 4
#define FREQUENCY_MIN 1
#define FREQUENCY_MAX 1000000
#define MAX_RESOLUTION 19u   // the 20-bit counter less one: 100% at 20 bits is not reachable (esp32_pwm.c)
#define MAX_DIVIDER 0x3ffffu // CLK_DIV's 18 bits: 1023 + 255/256
#define SOURCE_HZ APB_CLK_FREQ
#define SIGNAL_CHANNEL0 LEDC_HS_SIG_OUT0_IDX

// CONF0, CONF1 and a timer's CONF (esp32_pwm.c's names; ledc_reg.h: the low-speed group's bits are the high-speed ones')
#define SIG_OUT_EN LEDC_SIG_OUT_EN_HSCH0
#define IDLE_LV LEDC_IDLE_LV_HSCH0
#define CHANNEL_PARA_UP LEDC_PARA_UP_LSCH0
#define DUTY_START LEDC_DUTY_START_HSCH0
#define ONE_STEP (LEDC_DUTY_INC_HSCH0 | (1u << LEDC_DUTY_NUM_HSCH0_S) | (1u << LEDC_DUTY_CYCLE_HSCH0_S))
#define TIMER_DUTY_RES_S LEDC_HSTIMER0_DUTY_RES_S
#define TIMER_DIVIDER_S LEDC_DIV_NUM_HSTIMER0_S
#define TIMER_RST LEDC_HSTIMER0_RST
#define TIMER_APB LEDC_TICK_SEL_HSTIMER0
#define TIMER_PARA_UP LEDC_LSTIMER0_PARA_UP

#elif CONFIG_IDF_TARGET_ESP32S3 // the ESP32-S3

#define CHANNELS 8
#define TIMERS 4
#define GROUP_CHANNELS 8
#define GROUP_TIMERS 4
#define FREQUENCY_MIN 5
#define FREQUENCY_MAX 1000000
#define MAX_RESOLUTION 13u
#define SOURCE_HZ 40000000u   // the crystal (soc_caps.h SOC_XTAL_SUPPORT_40M), LEDC_SLOW_CLK_XTAL
#define SIGNAL_CHANNEL0 LEDC_LS_SIG_OUT0_IDX

// The texts of the freestanding S3's messages (esp32s3_chip.h: ESP_PINS_TEXT, ESP_LEDC_FREQUENCIES_TEXT, _CHANNELS_TEXT)
#define PINS_TEXT "GPIO0 to GPIO21 and GPIO26 to GPIO48"
#define FREQUENCIES_TEXT "5 Hz to 1000000 Hz"
#define CHANNELS_TEXT "8"

#define SIG_OUT_EN LEDC_SIG_OUT_EN_LSCH0
#define IDLE_LV LEDC_IDLE_LV_LSCH0
#define CHANNEL_PARA_UP LEDC_PARA_UP_LSCH0
#define DUTY_START LEDC_DUTY_START_LSCH0
#define ONE_STEP (LEDC_DUTY_INC_LSCH0 | (1u << LEDC_DUTY_NUM_LSCH0_S) | (1u << LEDC_DUTY_CYCLE_LSCH0_S))
#define TIMER_DUTY_RES_S LEDC_LSTIMER0_DUTY_RES_S
#define TIMER_DIVIDER_S LEDC_CLK_DIV_LSTIMER0_S
#define TIMER_RST LEDC_LSTIMER0_RST
#define TIMER_PARA_UP LEDC_LSTIMER0_PARA_UP

#else // the RISC-V chips (D2)

#define CHANNELS 6
#define TIMERS 4
#define GROUP_CHANNELS 6
#define GROUP_TIMERS 4
#define FREQUENCY_MAX 1000000
#define SIGNAL_CHANNEL0 LEDC_LS_SIG_OUT0_IDX
#define CHANNELS_TEXT "6"

// The freestanding builds' numbers and texts (esp32c3_chip.h, esp32c6_chip.h, esp32c5_chip.h: ESP_LEDC_FREQUENCY_MIN,
// ESP_LEDC_MAX_RESOLUTION, ESP_PINS_TEXT, ESP_LEDC_FREQUENCIES_TEXT), the crystal
#if CONFIG_IDF_TARGET_ESP32C3
#define FREQUENCY_MIN 5
#define MAX_RESOLUTION 13u
#define SOURCE_HZ 40000000u
#define PINS_TEXT "GPIO0 to GPIO21"
#define FREQUENCIES_TEXT "5 Hz to 1000000 Hz"
#else
#define FREQUENCY_MIN 1
#define MAX_RESOLUTION 20u
#if CONFIG_IDF_TARGET_ESP32C5
#define SOURCE_HZ 48000000u
#define PINS_TEXT "GPIO0 to GPIO28"
#else
#define SOURCE_HZ 40000000u
#define PINS_TEXT "GPIO0 to GPIO30"
#endif
#define FREQUENCIES_TEXT "1 Hz to 1000000 Hz"
#endif

// The channels' and timers' bits: the C3's names are the S3's (soc/esp32c3/register/soc/ledc_reg.h), the C6's and the C5's
// their own, with no fade fields in CONF1 (the gamma RAM has them: SET_ONE_STEP below)
#if CONFIG_IDF_TARGET_ESP32C3
#define SIG_OUT_EN LEDC_SIG_OUT_EN_LSCH0
#define IDLE_LV LEDC_IDLE_LV_LSCH0
#define CHANNEL_PARA_UP LEDC_PARA_UP_LSCH0
#define DUTY_START LEDC_DUTY_START_LSCH0
#define ONE_STEP (LEDC_DUTY_INC_LSCH0 | (1u << LEDC_DUTY_NUM_LSCH0_S) | (1u << LEDC_DUTY_CYCLE_LSCH0_S))
#define TIMER_DUTY_RES_S LEDC_LSTIMER0_DUTY_RES_S
#define TIMER_DIVIDER_S LEDC_CLK_DIV_LSTIMER0_S
#define TIMER_RST LEDC_LSTIMER0_RST
#define TIMER_PARA_UP LEDC_LSTIMER0_PARA_UP
#else
#define SIG_OUT_EN LEDC_SIG_OUT_EN_CH0
#define IDLE_LV LEDC_IDLE_LV_CH0
#define CHANNEL_PARA_UP LEDC_PARA_UP_CH0
#define DUTY_START LEDC_DUTY_START_CH0
#define TIMER_DUTY_RES_S LEDC_TIMER0_DUTY_RES_S
#define TIMER_DIVIDER_S LEDC_CLK_DIV_TIMER0_S
#define TIMER_RST LEDC_TIMER0_RST
#define TIMER_PARA_UP LEDC_TIMER0_PARA_UP
// A duty's fade of one step, increasing, one cycle: the gamma RAM's one range (ESP-IDF's ledc_ll_set_fade_param_range and
// ledc_ll_set_range_number, the freestanding esp_ledc_one_step's entries)
#define SET_ONE_STEP(c) \
    do \
    { \
        ledc_ll_set_fade_param_range(&LEDC, LEDC_LOW_SPEED_MODE, (ledc_channel_t)(c), 0, 1, 1, 0, 1); \
        ledc_ll_set_range_number(&LEDC, LEDC_LOW_SPEED_MODE, (ledc_channel_t)(c), 1); \
    } while (0)
#endif

#endif

#ifndef SET_ONE_STEP
// A duty's fade of one step in CONF1 (the S3's, the C3's: espressif_pwm.c's set_duty)
#define SET_ONE_STEP(c) (CHANNEL(c).conf1.val = ONE_STEP)
#endif

#if CONFIG_IDF_TARGET_ESP32C5
// A channel's duty register: the C5's is named duty_init (soc/esp32c5/register/soc/ledc_struct.h)
#define CHANNEL_DUTY(c) (CHANNEL(c).duty_init)
#else
#define CHANNEL_DUTY(c) (CHANNEL(c).duty)
#endif

// Channel c (0 to CHANNELS - 1) and timer t (0 to TIMERS - 1) in ESP-IDF's register structure: the S3's one group, the
// ESP32's high-speed group (0) then its low-speed group (1)
#define CHANNEL(c) (LEDC.channel_group[(c) / GROUP_CHANNELS].channel[(c) % GROUP_CHANNELS])
#define TIMER_CONF(t) (LEDC.timer_group[(t) / GROUP_TIMERS].timer[(t) % GROUP_TIMERS].conf.val)

static unsigned int started;                   // the LEDC's clock is on and it is set up
static signed char channel_pin[CHANNELS];      // the pin a channel drives, or -1 (set by start_ledc)
static unsigned char channel_timer[CHANNELS];  // its timer
static unsigned int timer_divider[TIMERS];     // a timer's CLK_DIV (Q10.8); 0 while it is free
static unsigned int timer_hertz[TIMERS];       // the frequency it makes, the actual one (the S3's)
static unsigned char timer_bits[TIMERS];       // its resolution
static unsigned char timer_users[TIMERS];      // the channels on it

static void outputs_off(void);

// The failure stop's function from now on (espidf_analog.h)
static void take_failure_stop(void)
{
    chipsharp_espidf_outputs_off = outputs_off;
}

// The LEDC's clock on, out of reset (as ESP-IDF's ledc_timer_config: ledc_ll_enable_bus_clock, ledc_ll_reset_register),
// its timers' source chosen: the S3's the crystal (LEDC_CONF's APB_CLK_SEL 3 and CLK_EN, as esp32s3_chip.h's
// esp_ledc_start writes it), the ESP32's low-speed group's SLOW_CLK the APB (APB_CLK_SEL 1, esp32_pwm.c's start_ledc)
static void start_ledc(void)
{
    for (int channel = 0; channel < CHANNELS; channel++)
    {
        channel_pin[channel] = -1;
    }

    PERIPH_RCC_ATOMIC()
    {
        ledc_ll_enable_bus_clock(0, true);
        ledc_ll_reset_register(0);
    }

#if CONFIG_IDF_TARGET_ESP32
    LEDC.conf.val = LEDC_APB_CLK_SEL;
#elif CONFIG_IDF_TARGET_ESP32C6 || CONFIG_IDF_TARGET_ESP32C5
    // the C6's and the C5's timers' clock: PCR's, the crystal (D2)
    ledc_ll_set_slow_clk_sel(&LEDC, LEDC_SLOW_CLK_XTAL);
    ledc_ll_enable_clock(0, true);
    LEDC.conf.val = LEDC_CLK_EN;
#else
    LEDC.conf.val = (3u << LEDC_APB_CLK_SEL_S) | LEDC_CLK_EN;
#endif
    started = 1;
}

static int low_speed(int channel)
{
    return channel >= CHANNELS - 8;
}

// ---- The chip's own: pins, dividers, timers, duties ---------------------------------------------------------------

#if CONFIG_IDF_TARGET_ESP32

static void check_pin(chipsharp_i32 pin)
{
    if (!GPIO_IS_VALID_OUTPUT_GPIO(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a PWM output: the ESP32's "
            "outputs are GPIO 0-19, 21-23, 25-27, 32 and 33 (34-39 are inputs only). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The channel that drives pin (its check first), or -1
static int channel_driving(chipsharp_i32 pin)
{
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        if (channel_pin[channel] == pin)
        {
            return channel;
        }
    }

    return -1;
}

// The resolution and the divider (Q10.8) for the frequency, as esp32_pwm.c's find_divider: of the highest resolution (1
// to 19 bits) at which a divider of at least 1 makes it and the four below, the one whose rounded divider,
// APB * 256 / (hertz * 2^bits), comes nearest, the finer on a tie
static unsigned int find_divider(unsigned int hertz, unsigned int *bits)
{
    unsigned int highest = 1;
    while (highest < MAX_RESOLUTION && (SOURCE_HZ >> (highest + 1u)) >= hertz)
    {
        highest++;
    }

    unsigned long long target = (unsigned long long)SOURCE_HZ << 8;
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

// Waits until the channel's last duty is taken (DUTY_START clear), then returns with the interrupts off (the PS to give
// back): at most three periods of its timer and a millisecond, then it goes on anyway (esp32_pwm.c's duty_done: on the
// ESP32 a duty must not be set while the one before is still being taken, ESP-IDF's ledc_ll_set_duty_start)
static unsigned int duty_done(int channel)
{
    unsigned int timer = channel_timer[channel];
    unsigned long long period = ((unsigned long long)timer_divider[timer] << timer_bits[timer])
        / (SOURCE_HZ / 1000000u) / 256u;
    unsigned long long deadline = espidf_analog_microseconds() + 3u * period + 1000u;
    for (;;)
    {
        unsigned int ps = espidf_analog_interrupts_off();
        if ((CHANNEL(channel).conf1.val & DUTY_START) == 0 || espidf_analog_microseconds() > deadline)
        {
            return ps;
        }

        espidf_analog_interrupts_back(ps);
    }
}

// Gives the channel its duty, in counts of its timer (0 to 2^bits), from its next period: the update before taken first
static void set_duty(int channel, unsigned int counts)
{
    unsigned int ps = duty_done(channel);
    CHANNEL(channel).hpoint.val = 0;
    CHANNEL(channel).duty.val = counts << 4; // 4 fractional bits
    CHANNEL(channel).conf1.val = ONE_STEP;
    CHANNEL(channel).conf0.val |= SIG_OUT_EN;
    CHANNEL(channel).conf1.val = ONE_STEP | DUTY_START;
    if (low_speed(channel))
    {
        CHANNEL(channel).conf0.val |= CHANNEL_PARA_UP;
    }

    espidf_analog_interrupts_back(ps);
}

// Sets up a timer: its divider and resolution with the APB as its clock, held in reset meanwhile, then counting (a
// low-speed one's settings taken over with its PARA_UP)
static void start_timer(int timer, unsigned int divider, unsigned int bits)
{
    uint32_t value = (bits << TIMER_DUTY_RES_S) | (divider << TIMER_DIVIDER_S) | TIMER_APB;
    TIMER_CONF(timer) = value | TIMER_RST;
    TIMER_CONF(timer) = value;
    if (timer >= GROUP_TIMERS)
    {
        TIMER_CONF(timer) = value | TIMER_PARA_UP;
    }

    timer_divider[timer] = divider;
    timer_bits[timer] = (unsigned char)bits;
}

// The channel's signal off, idle low (ESP-IDF's ledc_stop), once its last duty is taken; the pin the simple GPIO output
// again (whose driver GPIO_ENABLE then turns off: Pin.Input), the channel and maybe its timer free. Interrupts back after.
static void stop_channel(int channel, chipsharp_i32 pin)
{
    unsigned int ps = duty_done(channel);
    uint32_t conf0 = CHANNEL(channel).conf0.val & ~(SIG_OUT_EN | IDLE_LV);
    CHANNEL(channel).conf0.val = conf0 | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
    channel_pin[channel] = -1;
    int timer = channel_timer[channel];
    if (--timer_users[timer] == 0)
    {
        timer_divider[timer] = 0;
    }

    GPIO.func_out_sel_cfg[pin].val = SIG_GPIO_OUT_IDX;
    espidf_analog_interrupts_back(ps);
}

// A timer of the group from first to first + GROUP_TIMERS that runs the divider and resolution and has a free channel in
// its group, else a free timer of the group with a free channel; -1 when none. *channel is the channel.
static int find_timer(int first, unsigned int divider, unsigned int bits, int *channel)
{
    int free_channel = -1;
    int first_channel = first / GROUP_TIMERS * GROUP_CHANNELS;
    for (int c = first_channel; c < first_channel + GROUP_CHANNELS && free_channel < 0; c++)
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
    for (int t = first; t < first + GROUP_TIMERS; t++)
    {
        if (timer_users[t] != 0 && timer_divider[t] == divider && timer_bits[t] == bits)
        {
            return t;
        }
    }

    for (int t = first; t < first + GROUP_TIMERS; t++)
    {
        if (timer_users[t] == 0)
        {
            return t;
        }
    }

    return -1;
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin);

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32 cannot make a PWM frequency of {0} Hz: "
            "it makes 1 Hz to 1000000 Hz. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    ChipSharp_Runtime_PwmStop(pin); // an output on this pin before starts afresh
    unsigned int ps = espidf_analog_interrupts_off();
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
        timer = find_timer(GROUP_TIMERS, divider, bits, &channel);
    }

    if (timer < 0)
    {
        espidf_analog_interrupts_back(ps);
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
    take_failure_stop();
    // the timer of the channel's own group (TIMER_SEL 0-3), the signal off and idle low until set_duty
    CHANNEL(channel).conf0.val = (unsigned int)timer % GROUP_TIMERS | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
    espidf_analog_interrupts_back(ps);
    set_duty(channel, 0);

    // the pad the GPIO matrix's, push-pull, then the channel's signal on it with its driver on (esp32_bus.h's
    // esp32_connect_output, as ESP-IDF's esp_rom_gpio_connect_out_signal leaves GPIO_ENABLE)
    ps = espidf_analog_interrupts_off();
    espidf_analog_pad(pin);
    gpio_ll_od_disable(&GPIO, (uint32_t)pin);
    GPIO.func_out_sel_cfg[pin].val = SIGNAL_CHANNEL0 + (unsigned int)channel;
    gpio_ll_output_enable(&GPIO, (uint32_t)pin);
    espidf_analog_interrupts_back(ps);
}

// The counts of a pulse of microseconds: a count is CLK_DIV / 256 APB cycles, so counts = microseconds * APB's
// megahertz * 256 / CLK_DIV, rounded (esp32_pwm.c's PwmPulse); level() makes a pulse of a period or more high all the time
static unsigned int pulse_counts(int channel, chipsharp_i32 microseconds)
{
    unsigned int divider = timer_divider[channel_timer[channel]];
    unsigned long long counts = ((unsigned long long)(unsigned int)microseconds * (SOURCE_HZ / 1000000u) * 256u
        + divider / 2u) / divider;
    return counts > 0xffffffffull ? 0xffffffffu : (unsigned int)counts;
}

#else // the ESP32-S3

static void check_pin(chipsharp_i32 pin)
{
    if (!GPIO_IS_VALID_GPIO(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " ESPIDF_ANALOG_CHIP_NAME " has no GPIO {0}: its pins are "
            PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The channel that drives pin, or -1: its signal still on the pin's GPIO matrix output (espressif_pwm.c's channel_of)
static int channel_driving(chipsharp_i32 pin)
{
    for (int channel = 0; channel < CHANNELS; channel++)
    {
        if (started && channel_pin[channel] == pin
            && GPIO.func_out_sel_cfg[pin].val == SIGNAL_CHANNEL0 + (unsigned int)channel)
        {
            return channel;
        }
    }

    return -1;
}

// The highest resolution (1 to 13) at which a divider of at least 1 makes the frequency, and the divider (Q10.8) for it:
// source * 256 / (frequency * 2^bits), as espressif_pwm.c's find_divider (ESP-IDF's ledc_find_suitable_duty_resolution)
static unsigned int find_divider(unsigned int hertz, unsigned int *bits)
{
    unsigned int resolution = 1;
    while (resolution < MAX_RESOLUTION && (SOURCE_HZ >> (resolution + 1u)) >= hertz)
    {
        resolution++;
    }

    *bits = resolution;
    return (unsigned int)(((unsigned long long)SOURCE_HZ << 8) / ((unsigned long long)hertz << resolution));
}

// The frequency a divider and resolution make: source / (divider / 256 * 2^bits)
static unsigned int made_hertz(unsigned int divider, unsigned int bits)
{
    return (unsigned int)(((unsigned long long)SOURCE_HZ << 8) / ((unsigned long long)divider << bits));
}

// Sets up a timer for the frequency as ESP-IDF's ledc_timer_config does (espressif_pwm.c's start_timer): the divider and
// resolution written with the counter held in reset, then PARA_UP, so that it takes them at once, then the counter let go
static void start_timer(int timer, unsigned int hertz)
{
    unsigned int bits;
    unsigned int divider = find_divider(hertz, &bits);
    unsigned int value = (bits << TIMER_DUTY_RES_S) | (divider << TIMER_DIVIDER_S);
    TIMER_CONF(timer) = value | TIMER_RST;
    TIMER_CONF(timer) = value | TIMER_RST | TIMER_PARA_UP;
    TIMER_CONF(timer) = value;
    timer_bits[timer] = (unsigned char)bits;
    timer_divider[timer] = divider;
    timer_hertz[timer] = made_hertz(divider, bits);
}

// Gives the channel its duty, in counts of its timer (0 to 2^bits), to start at the next period, as ESP-IDF's
// ledc_set_duty and ledc_update_duty (espressif_pwm.c's set_duty, with the S3's fade of one step in CONF1)
static void set_duty(int channel, unsigned int counts)
{
    CHANNEL(channel).hpoint.val = 0;
    CHANNEL_DUTY(channel).val = counts << 4; // 4 fractional bits
    SET_ONE_STEP(channel);
    CHANNEL(channel).conf0.val |= SIG_OUT_EN;
    CHANNEL(channel).conf1.val |= DUTY_START;
    CHANNEL(channel).conf0.val |= CHANNEL_PARA_UP;
}

// The channel's signal off, idle low (ESP-IDF's ledc_stop), which it takes at its timer's next overflow; the channel and
// maybe its timer free (only marked free, not paused: espressif_pwm.c's PwmStop says why)
static void stop_channel(int channel, chipsharp_i32 pin)
{
    (void)pin;
    unsigned int ps = espidf_analog_interrupts_off();
    CHANNEL(channel).conf0.val = (CHANNEL(channel).conf0.val & ~(SIG_OUT_EN | IDLE_LV)) | CHANNEL_PARA_UP;
    channel_pin[channel] = -1;
    int timer = channel_timer[channel];
    if (--timer_users[timer] == 0)
    {
        timer_hertz[timer] = 0;
        timer_divider[timer] = 0;
    }

    espidf_analog_interrupts_back(ps);
}

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin);

void ChipSharp_Runtime_PwmOutput(chipsharp_i32 pin, chipsharp_i32 frequency)
{
    check_pin(pin);
    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " ESPIDF_ANALOG_CHIP_NAME " cannot make a PWM frequency of "
            "{0} Hz: it makes " FREQUENCIES_TEXT ". (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    ChipSharp_Runtime_PwmStop(pin); // an output on this pin before starts afresh
    unsigned int ps = espidf_analog_interrupts_off();
    if (!started)
    {
        start_ledc();
    }

    unsigned int bits;
    unsigned int divider = find_divider((unsigned int)frequency, &bits);
    unsigned int actual = made_hertz(divider, bits);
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
        espidf_analog_interrupts_back(ps);
        if (channel < 0)
        {
            chipsharp_hardware_failure("System.InvalidOperationException: The " ESPIDF_ANALOG_CHIP_NAME " has " CHANNELS_TEXT " PWM outputs "
                "(LEDC channels), and all are in use: stop one with Pwm.Stop before starting GPIO {0}.", pin, 0, 0, 0);
        }

        chipsharp_hardware_failure("System.InvalidOperationException: The " ESPIDF_ANALOG_CHIP_NAME " has 4 PWM timers, one for each "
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
    take_failure_stop();
    CHANNEL(channel).conf0.val = (unsigned int)timer; // timer_sel, the signal off, idle low
    set_duty(channel, 0);
    // the pad the GPIO matrix's, push-pull, the channel's signal on it (OEN_SEL 0: espressif.h's esp_connect_output)
    espidf_analog_pad(pin);
    gpio_ll_od_disable(&GPIO, (uint32_t)pin);
    GPIO.func_out_sel_cfg[pin].val = SIGNAL_CHANNEL0 + (unsigned int)channel;
    espidf_analog_interrupts_back(ps);
}

// The counts of a pulse of microseconds: microseconds * hertz * 2^bits / 1000000, rounded (espressif_pwm.c's PwmPulse; the
// product is below 10^6 * 10^6 * 2^13 < 2^63); a pulse of a period or more is high all the time
static unsigned int pulse_counts(int channel, chipsharp_i32 microseconds)
{
    unsigned int timer = channel_timer[channel];
    unsigned int hertz = timer_hertz[timer];
    unsigned int full = 1u << timer_bits[timer];
    if ((unsigned long long)(unsigned int)microseconds * hertz >= 1000000ull)
    {
        return full;
    }

    return (unsigned int)(((unsigned long long)(unsigned int)microseconds * hertz * full + 500000ull) / 1000000ull);
}

#endif

// ---- Both chips ---------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_PwmStop(chipsharp_i32 pin)
{
    check_pin(pin);
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        if (channel_pin[channel] == pin)
        {
            stop_channel(channel, pin);
            ChipSharp_Runtime_PinInput(pin);
            return;
        }
    }
}

// The program has failed (the glue's chipsharp_halt_failure calls this through chipsharp_espidf_outputs_off, with this
// core's interrupts off). Each PWM pin is driven low by the GPIO block from now on: its GPIO_OUT bit cleared and its
// GPIO_ENABLE bit set, then the simple GPIO output selected in the matrix in place of the channel's signal, which takes the
// pin at once, mid-pulse too; then the channel's signal off, idle low (the freestanding chipsharp_outputs_off,
// espressif_pwm.c; esp32_pwm.c's esp32_pwm_off). Then the DAC's outputs (espidf_dac.c), as esp32_adc.c's
// chipsharp_outputs_off does them after the PWM's. A second call finds nothing left on.
static void outputs_off(void)
{
    for (int channel = 0; started && channel < CHANNELS; channel++)
    {
        int pin = channel_pin[channel];
        if (pin < 0)
        {
            continue;
        }

        gpio_ll_set_level(&GPIO, (uint32_t)pin, 0);
        gpio_ll_output_enable(&GPIO, (uint32_t)pin);
        GPIO.func_out_sel_cfg[pin].val = SIG_GPIO_OUT_IDX;
        uint32_t conf0 = CHANNEL(channel).conf0.val & ~(SIG_OUT_EN | IDLE_LV);
        CHANNEL(channel).conf0.val = conf0 | (low_speed(channel) ? CHANNEL_PARA_UP : 0u);
        channel_pin[channel] = -1;
        timer_users[channel_timer[channel]] = 0;
        timer_hertz[channel_timer[channel]] = 0;
        timer_divider[channel_timer[channel]] = 0;
    }

    if (espidf_dac_outputs_off != NULL)
    {
        espidf_dac_outputs_off();
    }
}

// The channel that drives pin, after checking that it is a PWM output
static int channel_of(chipsharp_i32 pin)
{
    check_pin(pin);
    int channel = channel_driving(pin);
    if (channel < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a PWM output: call Pwm.Output({0}, "
            "frequency) first.", pin, 0, 0, 0);
    }

    return channel;
}

// Sets the duty of the channel's output, in counts of its timer, from 0 to 2^bits
static void level(int channel, unsigned int counts)
{
    unsigned int full = 1u << timer_bits[channel_timer[channel]];
#if CONFIG_IDF_TARGET_ESP32
    set_duty(channel, counts > full ? full : counts); // with the interrupts off once the duty before is taken
#else
    unsigned int ps = espidf_analog_interrupts_off();
    set_duty(channel, counts > full ? full : counts);
    espidf_analog_interrupts_back(ps);
#endif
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

void ChipSharp_Runtime_PwmPulse(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    int channel = channel_of(pin);
    if (microseconds < 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A pulse of {0} microseconds is shorter than "
            "none. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    level(channel, pulse_counts(channel, microseconds));
}
