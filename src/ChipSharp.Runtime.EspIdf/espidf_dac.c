// ChipSharp runtime of an ESP-IDF build on the ESP32 (the runtime "espidf-xtensa"): analog outputs,
// ChipSharp.Hardware.Dac, on its two 8-bit DACs, in a program that uses Wifi (Wi-Fi wave 2, piece E2a). The freestanding
// esp32_adc.c's second part, whose comment has the whole of it, with the same behaviour, pins, steps and messages; why not
// ESP-IDF's DAC driver, and what stays ESP-IDF's: espidf_analog.h. The ESP32-S3 has no DAC (soc_caps.h has no
// SOC_DAC_SUPPORTED): its "espIdf" block leaves "dac" as the chip's, none, so this file is the ESP32's glue's only
// (EspIdfXtensaRuntime.Glue) and chipsharp check refuses Dac on the S3 as it does without Wifi.
//
//   ChipSharp_Runtime_DacOutput   Dac.Output: the pin a DAC output at step 0
//   ChipSharp_Runtime_DacWrite    Dac.Write: the step, 0 (0 V) to 255 (the supply, 3.3 V)
//   ChipSharp_Runtime_DacVolts    Dac.Volts: the step nearest volts * 255 / 3.3
//   ChipSharp_Runtime_DacStop     Dac.Stop: step 0 for 10 us, then the channel off and the pin an input
//   outputs_off                   the program has failed (after the PWM outputs, espidf_pwm.c, with interrupts off): every
//                                 DAC output as Stop leaves it
//
// DAC1 is on GPIO25 and DAC2 on GPIO26 (soc/esp32 dac_channel.h; TRM v5.9, 31.4); each channel's register is RTCIO's
// RTC_IO_PAD_DACn (ESP-IDF's rtc_io_dev_t pad_dac[n], soc/esp32/register/soc/rtc_io_struct.h, its bits rtc_io_reg.h's:
// PDACn_DAC the step, PDACn_XPD_DAC and PDACn_DAC_XPD_FORCE the channel on), written as whole registers in esp32_adc.c's
// order, with ESP-IDF's rtc_spinlock held (and so this core's interrupts off, as the freestanding build turns them off):
// the RTC's registers are ESP-IDF's to share (the DAC driver's dac_priv_channel_enable holds it the same way,
// esp_driver_dac/dac_common.c). Output's steps are ESP-IDF v6.1's dac_priv_channel_enable's and esp32_adc.c's: the pad an
// analog pin (Pin.Input's, then its digital input off), step 0 and the channel off in one write, the step from the register
// (not the cosine generator, SENS_SAR_DAC_CTRL2's DAC_CW_ENn, nor DMA, SENS_SAR_DAC_CTRL1's DAC_DIG_FORCE:
// dac_ll_pad_set_data_source), ADC1's hold on the DACs' power off (dac_ll_sync_by_adc(false)), then the channel on.
//
// A pin that is not a DAC pin, a step outside 0-255, a volts that is not a number, and a pin used before Dac.Output stop
// the program with a message (chipsharp_hardware_failure, espressif_failures.c).

#include <stdint.h>
#include "sdkconfig.h"
#include "soc/soc.h"
#include "soc/rtc_io_reg.h"
#include "soc/rtc_io_struct.h"
#include "soc/sens_struct.h"
#include "hal/dac_ll.h"
#include "espidf_analog.h"

#if !CONFIG_IDF_TARGET_ESP32
#error "espidf_dac.c: the DACs are the ESP32's (the S3 has none: SOC_DAC_SUPPORTED)"
#endif

#define DAC_FIRST_PIN 25  // GPIO25, DAC1; GPIO26 is DAC2
#define DAC_HIGHEST 255   // the highest step: 8 bits
#define DAC_REFERENCE 3.3 // VDD3P3_RTC, the board's 3.3 V: the volts step 255 is
#define DAC_HOLD_US 10u   // how long Stop holds step 0 before the channel goes off

// The fields of RTC_IO_PAD_DACn (DAC2's at the same bits as DAC1's: rtc_io_reg.h)
#define DAC_STEP_MASK RTC_IO_PDAC1_DAC_M
#define DAC_STEP_SHIFT RTC_IO_PDAC1_DAC_S
#define DAC_POWER (RTC_IO_PDAC1_XPD_DAC_M | RTC_IO_PDAC1_DAC_XPD_FORCE_M)

static unsigned int dac_outputs; // bit c: channel c (0 DAC1, 1 DAC2) is an output

#define PAD(channel) (RTCIO.pad_dac[(channel)].val)

static void outputs_off(void);

// The channel of a DAC pin, 0 or 1
static unsigned int channel_of(chipsharp_i32 pin)
{
    if (pin != DAC_FIRST_PIN && pin != DAC_FIRST_PIN + 1)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a DAC output: on the ESP32 they are "
            "GPIO 25 (DAC1) and GPIO 26 (DAC2). (Parameter 'pin')", pin, 0, 0, 0);
    }

    return (unsigned int)(pin - DAC_FIRST_PIN);
}

// The channel of a DAC output, after checking that Dac.Output made it one
static unsigned int output_of(chipsharp_i32 pin)
{
    unsigned int channel = channel_of(pin);
    if ((dac_outputs & (1u << channel)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a DAC output yet: call "
            "Dac.Output({0}) first.", pin, 0, 0, 0);
    }

    return channel;
}

// The channel's step: one write of its register, the rest of it as it reads (dac_ll_pad_set_output_code)
static void set_step(unsigned int channel, unsigned int step)
{
    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    PAD(channel) = (PAD(channel) & ~DAC_STEP_MASK) | (step << DAC_STEP_SHIFT);
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
}

void ChipSharp_Runtime_DacOutput(chipsharp_i32 pin)
{
    unsigned int channel = channel_of(pin);
    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    if ((dac_outputs & (1u << channel)) == 0)
    {
        ChipSharp_Runtime_PinInput(pin); // not driven, no pull, the GPIO's pad (MUX_SEL clear)
        gpio_ll_input_disable(&GPIO, (uint32_t)pin);
        PAD(channel) &= ~(DAC_STEP_MASK | DAC_POWER); // step 0 while the channel is off
        dac_ll_pad_set_data_source((dac_channel_t)channel, DAC_DATA_SOURCE_DIRECT);
        dac_ll_sync_by_adc(false);
        PAD(channel) |= DAC_POWER;
        dac_outputs |= 1u << channel;
        // the failure stop turns DAC outputs off after the PWM's: espidf_pwm.c's outputs_off runs this one; the glue's
        // pointer is PWM's once a PWM output was made, else this file's
        espidf_dac_outputs_off = outputs_off;
        if (chipsharp_espidf_outputs_off == NULL)
        {
            chipsharp_espidf_outputs_off = outputs_off;
        }
    }
    else
    {
        PAD(channel) &= ~DAC_STEP_MASK; // an output already: back to 0 V
    }

    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
}

void ChipSharp_Runtime_DacWrite(chipsharp_i32 pin, chipsharp_i32 value)
{
    unsigned int channel = output_of(pin);
    if (value < 0 || value > DAC_HIGHEST)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32's DAC has no step {0}: its steps are "
            "0 (0 V) to 255 (3.3 V). (Parameter 'value')", value, 0, 0, 0);
    }

    set_step(channel, (unsigned int)value);
}

// The step nearest volts, a half step up: volts * 255 / 3.3 + 0.5, its whole part, 0 below 0 V and 255 above the top
void ChipSharp_Runtime_DacVolts(chipsharp_i32 pin, chipsharp_f64 volts)
{
    unsigned int channel = output_of(pin);
    if (volts != volts)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A voltage is a number of volts, not NaN. "
            "(Parameter 'volts')", 0, 0, 0, 0);
    }

    double step = volts * DAC_HIGHEST / DAC_REFERENCE + 0.5;
    set_step(channel, step <= 0.0 ? 0u : step >= DAC_HIGHEST ? (unsigned int)DAC_HIGHEST : (unsigned int)step);
}

void ChipSharp_Runtime_DacStop(chipsharp_i32 pin)
{
    unsigned int channel = channel_of(pin);
    if ((dac_outputs & (1u << channel)) != 0)
    {
        set_step(channel, 0);
        esp_rom_delay_us(DAC_HOLD_US);
    }

    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    PAD(channel) &= ~DAC_POWER;
    dac_outputs &= ~(1u << channel);
    ChipSharp_Runtime_PinInput(pin);
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
}

// The program has failed (after the PWM outputs, with this core's interrupts off): each DAC output as Stop leaves it, step
// 0 on both channels at once, held 10 us, then the channels off and their pins inputs as Pin.Input makes them
// (esp32_adc.c's chipsharp_outputs_off). A second call finds nothing left on.
static void outputs_off(void)
{
    unsigned int outputs = dac_outputs;
    if (outputs == 0)
    {
        return;
    }

    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    for (unsigned int channel = 0; channel < 2u; channel++)
    {
        if ((outputs & (1u << channel)) != 0)
        {
            PAD(channel) &= ~DAC_STEP_MASK;
        }
    }

    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    esp_rom_delay_us(DAC_HOLD_US);
    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    for (unsigned int channel = 0; channel < 2u; channel++)
    {
        if ((outputs & (1u << channel)) != 0)
        {
            PAD(channel) &= ~DAC_POWER;
            ChipSharp_Runtime_PinInput(DAC_FIRST_PIN + (chipsharp_i32)channel);
        }
    }

    dac_outputs = 0;
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
}
