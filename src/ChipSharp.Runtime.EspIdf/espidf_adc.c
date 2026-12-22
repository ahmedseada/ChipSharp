// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"): analog inputs,
// ChipSharp.Hardware.Adc, on the SAR ADC1 read one conversion at a time through its RTC controller, and the S3's
// temperature sensor, in a program that uses Wifi (Wi-Fi wave 2, piece E2a). Each chip's half is its freestanding driver
// (the S3's esp32s3_adc.c, the ESP32's esp32_adc.c, whose comments have the whole of it) with the same behaviour, pins,
// range and messages, but for ADC2; why not ESP-IDF's ADC driver, and what stays ESP-IDF's: espidf_analog.h.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (not driven, no pull, its digital input off)
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion, 12 bits at 12 dB
//   ChipSharp_Runtime_AdcTemperature  Adc.Temperature: the S3's temperature sensor in degrees Celsius; the ESP32 has none
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be (the S3's 3.1 * 4096 / 4095, the ESP32's three
//                                     times its Vref)
//   ChipSharp_Runtime_AdcFullScale    4096
//
// ADC2 is the Wi-Fi radio's while Wi-Fi is on (the ESP32-S3 datasheet v2.2, 4.2.2.1 "SAR ADC": "the ADC2_CHx analog
// functions ... cannot be used with Wi-Fi simultaneously"; ESP-IDF v6.1.1's docs/en/api-reference/peripherals/adc/
// adc_oneshot.rst, "Hardware Limitations": "ADC2 is also used by Wi-Fi", adc_oneshot_read then fails with ESP_ERR_TIMEOUT,
// components/esp_adc/adc_oneshot.c lines 228-230), and a program built with ESP-IDF is one that uses Wifi: a pin of ADC2
// (the S3's GPIO11 to GPIO20, the ESP32's GPIO 0, 2, 4, 12-15 and 25-27) stops the program with a message saying so, at
// Adc.Input and Adc.Read, as chipsharp check refuses such a pin when it is a constant (EspIdfRules, the chip file's
// "espIdf.adc2"). ADC1's pins are the freestanding build's.
//
// A conversion is the freestanding build's (ESP-IDF's adc_oneshot_hal_setup and adc_oneshot_hal_convert for the chip,
// components/esp_hal_ana_conv/adc_oneshot_hal.c), its registers through ESP-IDF's LL (hal/adc_ll.h, hal/dac_ll.h) and SENS's
// structure, with ESP-IDF's rtc_spinlock held (as adc_oneshot_read holds it, line 231) and so this core's interrupts off,
// as the freestanding build turns them off: a handler never starts a conversion in the middle of another. Its power is
// ESP-IDF's count (sar_periph_ctrl_adc_oneshot_power_acquire, once, never given back), not FORCE_XPD_SAR written here: the
// Wi-Fi PHY takes and gives back the same power (espidf_analog.h). A conversion that does not end within 2 ms reads what
// the register holds then (the S3's) or 0 (the ESP32's), as the freestanding drivers do; ESP-IDF's LL waits for ever
// (adc_oneshot_ll_start's MEAS_STATUS, adc_oneshot_hal_convert's done flag), which in Espressif's QEMU, whose machines
// model no SENS (an unimplemented device on the esp32, reads of 0 on the esp32s3), would never end.
//
// The ESP32-S3: before every conversion, as ESP-IDF's adc_oneshot_read does (adc_hal_calibration_init,
// adc_set_hw_calibration_code), the SAR's reference DREF 4 and its initial code the eFuses' for ADC1 at 12 dB, through
// ESP-IDF's locked analog I2C writes (hal/adc_ll.h adc_ll_calibration_init, adc_ll_set_calibration_param:
// REGI2C_WRITE_MASK), the code read from the eFuses' registers as esp32s3_adc.c reads it (BLOCK2, "ADC calib V1"; none on
// a chip without calibration, which keeps its own). The temperature sensor's power is ESP-IDF's count too
// (temperature_sensor_power_acquire, which the PHY shares: its clock, reset, power and range, the range of offset 0, -10
// to 80 degrees Celsius, that esp32s3_adc.c sets, unless the PHY has moved it since), then a reading as
// temperature_sensor_ll_get_raw_value takes it, with a time limit: celsius = 0.4386 * raw - 27.88 * offset - 20.52, the
// offset that of the range the sensor is in (TSENS_DAC through REGI2C_READ_MASK, temperature_sensor_ll_get_offset, looked up
// in ESP-IDF's temperature_sensor_attributes; 0 when it is none of them), as hal/esp32s3 temperature_sensor_ll.h's factors.
//
// The ESP32: the SAR's amplifier and hall sensor off and ADC1's hold on the DACs' power off (adc_ll_amp_disable,
// adc_ll_hall_disable, adc_ll_hall_phase_disable, dac_ll_sync_by_adc(false): esp32_adc.c's power_up, ESP-IDF's
// adc_oneshot_hal_setup and its s_disable_dac), then the conversion with the data inverted (ADC_LL_DATA_INVERT_DEFAULT 1).
// Adc.Temperature stops the program, as the freestanding build's does: the ESP32 has no documented temperature sensor.
//
// A pin that is not an analog input, a pin of ADC2, or an input used before Adc.Input stops the program with a message
// (chipsharp_hardware_failure, espressif_failures.c).
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv") are their own section, CONFIG_IDF_TARGET_ARCH_RISCV
// below, the S3's and the ESP32's file after it as it was: their freestanding drivers' (esp32c3_adc.c, esp32c6_adc.c,
// esp32c5_adc.c, whose comments have the whole of it), with the same pins, range and messages. One SAR ADC, ADC1 (none of
// the three has an ADC2 a program reads: the C3's GPIO5 is one, which its freestanding build leaves out too), on the C3's
// GPIO0 to GPIO4, the C6's GPIO0 to GPIO6, the C5's GPIO1 to GPIO6 (soc/<chip>/include/soc/adc_channel.h), 12 bits at 12 dB
// (ADC_ATTEN_DB_12), uncalibrated as the freestanding builds read it, the nominal scale 1.1 V / 0.25 at 4095. A conversion
// is ESP-IDF's adc_oneshot_hal_setup and adc_oneshot_hal_convert through the digital controller's one-shot mode
// (hal/adc_ll.h: adc_oneshot_ll_set_atten, _set_output_bits, _set_channel, _start, _get_event, _get_raw_result; the start a
// pulse of 5 us each way, as long as the freestanding C6's), with ESP-IDF's rtc_spinlock held as adc_oneshot_read holds it,
// and a time limit of 2 ms, where ESP-IDF's HAL waits for ever (Espressif's QEMU models no ADC on these chips). What it shares
// with the Wi-Fi PHY is ESP-IDF's count, never written here: the SAR's power (sar_periph_ctrl_adc_oneshot_power_acquire,
// with the analog I2C and the power detector's override that the freestanding power_up writes) and the APB_SARADC's clock
// and reset (adc_apb_periph_claim, ESP-IDF's shared claim of the block). The temperature sensor as on the S3: its power
// ESP-IDF's count (temperature_sensor_power_acquire), a reading temperature_sensor_ll_get_raw_value's, celsius = 0.4386 *
// raw - 27.88 * offset - 20.52 with the offset of the range it is in (the freestanding builds' formula at offset 0).

#include "sdkconfig.h"

#if CONFIG_IDF_TARGET_ARCH_RISCV

#include <stdint.h>
#include "esp_rom_sys.h"
#include "esp_private/sar_periph_ctrl.h"
#include "esp_private/adc_share_hw_ctrl.h"
#include "soc/gpio_sig_map.h"
#include "hal/adc_ll.h"
#include "hal/temperature_sensor_ll.h"
#include "hal/temperature_sensor_periph.h"
#include "espidf_analog.h"

#define FULL_SCALE 4096
#define WAIT_MICROSECONDS 2000u // the most a conversion is waited for (the freestanding drivers' 2 ms)
#define START_MICROSECONDS 5u   // each half of the start pulse (esp32c6_adc.c's; the C3's 3)

// ADC1's pins (channel n is GPIO FIRST_PIN + n), and how the freestanding builds' messages name them
#if CONFIG_IDF_TARGET_ESP32C3
#define FIRST_PIN 0
#define LAST_PIN 4
#define ANALOG_PINS_TEXT "GPIO0 to GPIO4 (ADC1's channels 0 to 4)"
#elif CONFIG_IDF_TARGET_ESP32C6
#define FIRST_PIN 0
#define LAST_PIN 6
#define ANALOG_PINS_TEXT "GPIO0 to GPIO6 (ADC1's channels 0 to 6)"
#else
#define FIRST_PIN 1
#define LAST_PIN 6
#define ANALOG_PINS_TEXT "GPIO1 to GPIO6 (ADC1's channels 0 to 5)"
#endif

static unsigned int powered;   // the SAR is powered and its block claimed
static unsigned int inputs;    // bit n: GPIOn is an analog input
static unsigned int sensor_on; // the temperature sensor is powered

static void check_pin(chipsharp_i32 pin)
{
    if (pin < FIRST_PIN || pin > LAST_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the "
            ESPIDF_ANALOG_CHIP_NAME " they are " ANALOG_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// Adc.Input: no output, no digital input, no pull: the pad is the analog switch's (the freestanding builds' AdcInput)
void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    check_pin(pin);
    unsigned int was = espidf_analog_interrupts_off();
    gpio_ll_output_disable(&GPIO, (uint32_t)pin);
    GPIO.func_out_sel_cfg[pin].val = SIG_GPIO_OUT_IDX;
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_disable(&GPIO, (uint32_t)pin);
    gpio_ll_pullup_dis(&GPIO, (uint32_t)pin);
    gpio_ll_pulldown_dis(&GPIO, (uint32_t)pin);
    inputs |= 1u << pin;
    espidf_analog_interrupts_back(was);
}

// The SAR's power and its block's clock, ESP-IDF's counts, once, never given back
static void power_up(void)
{
    if (!powered)
    {
        sar_periph_ctrl_adc_oneshot_power_acquire();
        adc_apb_periph_claim();
        powered = 1;
    }
}

// One conversion of ADC1's channel at 12 dB, 12 bits (adc_oneshot_hal_setup, then adc_oneshot_hal_convert); rtc_spinlock
// is held. What the result register holds when it does not end within WAIT_MICROSECONDS.
static unsigned int convert(unsigned int channel)
{
#ifdef ADC_LL_POWER_MANAGE_SUPPORTED
    adc_ll_set_power_manage(ADC_UNIT_1, ADC_LL_POWER_SW_ON);
#endif
    adc_ll_digi_clk_sel(ADC_DIGI_CLK_SRC_DEFAULT);
    adc_ll_digi_controller_clk_div(ADC_LL_CLKM_DIV_NUM_DEFAULT, ADC_LL_CLKM_DIV_B_DEFAULT, ADC_LL_CLKM_DIV_A_DEFAULT);
    adc_ll_digi_set_clk_div(ADC_LL_DIGI_SAR_CLK_DIV_DEFAULT);
    adc_oneshot_ll_output_invert(ADC_UNIT_1, ADC_LL_DATA_INVERT_DEFAULT(ADC_UNIT_1));
    adc_oneshot_ll_set_atten(ADC_UNIT_1, (adc_channel_t)channel, ADC_ATTEN_DB_12);
    adc_oneshot_ll_set_output_bits(ADC_UNIT_1, ADC_BITWIDTH_12);
    adc_oneshot_ll_set_channel(ADC_UNIT_1, (adc_channel_t)channel);
    adc_oneshot_ll_clear_event(ADC_LL_EVENT_ADC1_ONESHOT_DONE);
    adc_oneshot_ll_enable(ADC_UNIT_1);
    adc_oneshot_ll_start(ADC_UNIT_1, true);
    esp_rom_delay_us(START_MICROSECONDS);
    adc_oneshot_ll_start(ADC_UNIT_1, false);
    esp_rom_delay_us(START_MICROSECONDS);
    unsigned long long deadline = espidf_analog_microseconds() + WAIT_MICROSECONDS;
    while (!adc_oneshot_ll_get_event(ADC_LL_EVENT_ADC1_ONESHOT_DONE) && espidf_analog_microseconds() < deadline)
    {
    }

    unsigned int reading = (unsigned int)adc_oneshot_ll_get_raw_result(ADC_UNIT_1) & 0xfffu;
    adc_oneshot_ll_disable_all_unit();
    return reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    check_pin(pin);
    if ((inputs & (1u << pin)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    power_up();
    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    unsigned int reading = convert((unsigned int)(pin - FIRST_PIN));
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    return (chipsharp_i32)reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// The nominal full scale at 12 dB: Vref 1.1 V over k 0.25 is 4095, so 4096 is a 4095th more (the freestanding builds')
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 1.1 / 0.25 * 4096.0 / 4095.0;
}

// The offset of the range the sensor is in: its DAC value looked up in ESP-IDF's table (temperature_sensor_periph.c), 0
// (offset 0's range, the one ESP-IDF and the freestanding builds start it in) when it is none of them
static int sensor_offset(void)
{
    uint32_t dac = temperature_sensor_ll_get_offset();
    for (int i = 0; i < TEMPERATURE_SENSOR_ATTR_RANGE_NUM; i++)
    {
        if ((uint32_t)temperature_sensor_attributes[i].reg_val == dac)
        {
            return temperature_sensor_attributes[i].offset;
        }
    }

    return 0;
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    // the sensor's clock, reset, power and range (ESP-IDF's count, shared with the PHY), once, then a moment for it to
    // settle, as the freestanding builds wait (ESP-IDF waits 200 us before its first reading: sar_tsens_ctrl.c)
    if (!sensor_on)
    {
        temperature_sensor_power_acquire();
        sensor_on = 1;
        esp_rom_delay_us(300);
    }

    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    unsigned int raw = (unsigned int)temperature_sensor_ll_get_raw_value();
    int offset = sensor_offset();
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    return TEMPERATURE_SENSOR_LL_ADC_FACTOR * (double)raw - TEMPERATURE_SENSOR_LL_DAC_FACTOR * (double)offset
        - TEMPERATURE_SENSOR_LL_OFFSET_FACTOR;
}

#else // the ESP32-S3 and the ESP32

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_private/sar_periph_ctrl.h"
#include "soc/soc.h"
#include "soc/sens_struct.h"
#include "soc/efuse_reg.h"
#include "hal/adc_ll.h"
#if CONFIG_IDF_TARGET_ESP32
#include "hal/dac_ll.h"
#else
#include "soc/rtc_cntl_reg.h"
#include "hal/temperature_sensor_ll.h"
#include "hal/temperature_sensor_periph.h"
#endif
#include "espidf_analog.h"

#define FULL_SCALE 4096
#define WAIT_MICROSECONDS 2000u // the most a conversion is waited for (the freestanding drivers' 2 ms)

static unsigned int powered;   // the SAR is powered and set up

#if CONFIG_IDF_TARGET_ESP32

// The SAR ADC1 conversion's registers: SENS_SAR_MEAS_START1 (soc/esp32/register/soc/sens_struct.h)
#define MEAS1 SENS.sar_meas_start1

// A pin's ADC: (unit << 4) | channel, unit 1 or 2 (soc/esp32 adc_channel.h; esp32_adc.c's table); 0 for a pin that is none
static const unsigned char adc_of[40] =
{
    0x21, 0, 0x22, 0, 0x20, 0, 0, 0, 0, 0,                          // GPIO0 ADC2_CH1, GPIO2 CH2, GPIO4 CH0
    0, 0, 0x25, 0x24, 0x26, 0x23, 0, 0, 0, 0,                       // GPIO12 CH5, 13 CH4, 14 CH6, 15 CH3
    0, 0, 0, 0, 0, 0x28, 0x29, 0x27, 0, 0,                          // GPIO25 CH8, 26 CH9, 27 CH7
    0, 0, 0x14, 0x15, 0x16, 0x17, 0x10, 0x11, 0x12, 0x13,           // GPIO32-35 ADC1_CH4-7, 36-39 ADC1_CH0-3
};

#define VREF_DESIGN_MV 1100      // ESP-IDF's VREF_OFFSET (esp32_adc.c)
#define VREF_STEP_MV 7           // VREF_STEP_SIZE
#define ADC1_SCALE_12_DB 196602u // adc1_vref_atten_scale[3]

static unsigned long long inputs; // bit n: GPIOn is an analog input

// ADC1's channel of pin, after checking that it is an analog input of ADC1
static unsigned int channel_of(chipsharp_i32 pin)
{
    if (pin < 0 || pin >= 40 || adc_of[pin] == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the ESP32 they are "
            "GPIO 32-39 (ADC1) and GPIO 0, 2, 4, 12-15 and 25-27 (ADC2). (Parameter 'pin')", pin, 0, 0, 0);
    }

    if ((adc_of[pin] >> 4) != 1)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is one of ADC2's, which the Wi-Fi radio has while "
            "Wi-Fi is on: in a program that uses Wifi the ESP32's analog inputs are ADC1's, GPIO 32-39. (Parameter 'pin')",
            pin, 0, 0, 0);
    }

    return adc_of[pin] & 15u;
}

static int is_input(chipsharp_i32 pin)
{
    return (inputs & (1ull << pin)) != 0;
}

static void mark_input(chipsharp_i32 pin)
{
    inputs |= 1ull << pin;
}

// The SAR's power (ESP-IDF's count) and what the freestanding power_up turns off, once
static void power_up(void)
{
    sar_periph_ctrl_adc_oneshot_power_acquire();
    adc_ll_amp_disable();
    adc_ll_hall_disable();
    adc_ll_hall_phase_disable();
    dac_ll_sync_by_adc(false);
}

// The SAR's clock divider 1, 12 bits, the data inverted (its RTC controllers' raw data is the complement), the channel's
// attenuation (12 dB), the RTC controller started by software with the channel's pad (esp32_adc.c's convert1)
static void set_up(unsigned int channel)
{
    adc_ll_set_sar_clk_div(ADC_UNIT_1, ADC_LL_SAR_CLK_DIV_DEFAULT(ADC_UNIT_1));
    adc_oneshot_ll_set_output_bits(ADC_UNIT_1, ADC_BITWIDTH_12);
    adc_oneshot_ll_output_invert(ADC_UNIT_1, ADC_LL_DATA_INVERT_DEFAULT(ADC_UNIT_1));
    adc_oneshot_ll_set_atten(ADC_UNIT_1, (adc_channel_t)channel, ADC_ATTEN_DB_12);
    adc_ll_set_controller(ADC_UNIT_1, ADC_LL_CTRL_RTC);
    adc_oneshot_ll_set_channel(ADC_UNIT_1, (int)channel);
}

#else // the ESP32-S3

// The SAR ADC1 conversion's registers: SENS_SAR_MEAS1_CTRL2 (soc/esp32s3/register/soc/sens_struct.h)
#define MEAS1 SENS.sar_meas1_ctrl2

#define FIRST_PIN 1       // GPIO1, ADC1's channel 0 (soc/esp32s3 adc_channel.h: channel n is GPIO n + 1)
#define LAST_PIN 20       // GPIO20, ADC2's channel 9
#define ADC2_FIRST_PIN 11 // GPIO11, ADC2's channel 0

static unsigned int inputs;          // bit n: GPIOn is an analog input
static unsigned int initial_code;    // ADC1's initial code at 12 dB from the eFuses, or 0 when they have none
static unsigned int sensor_on;       // the temperature sensor is powered

static unsigned int channel_of(chipsharp_i32 pin)
{
    if (pin < FIRST_PIN || pin > LAST_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the ESP32-S3 they are "
            "GPIO1 to GPIO10 (ADC1's channels 0 to 9) and GPIO11 to GPIO20 (ADC2's). (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (pin >= ADC2_FIRST_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is one of ADC2's, which the Wi-Fi radio has while "
            "Wi-Fi is on: in a program that uses Wifi the ESP32-S3's analog inputs are ADC1's, GPIO1 to GPIO10. "
            "(Parameter 'pin')", pin, 0, 0, 0);
    }

    return (unsigned int)(pin - FIRST_PIN);
}

static int is_input(chipsharp_i32 pin)
{
    return (inputs & (1u << pin)) != 0;
}

static void mark_input(chipsharp_i32 pin)
{
    inputs |= 1u << pin;
}

// count bits (at most 8) of the eFuses' BLOCK2 from bit first (esp_efuse_table.csv's numbering: EFUSE_RD_SYS_PART1_DATA0's
// bit 0 is bit 0), read from the eFuse controller's read registers as esp32s3_adc.c reads them
static unsigned int block2_bits(unsigned int first, unsigned int count)
{
    volatile uint32_t *words = (volatile uint32_t *)EFUSE_RD_SYS_PART1_DATA0_REG;
    unsigned int word = first / 32u, bit = first % 32u;
    unsigned int value = words[word] >> bit;
    if (bit + count > 32u)
    {
        value |= words[word + 1u] << (32u - bit);
    }

    return value & ((1u << count) - 1u);
}

// ADC1's initial code at 12 dB from the eFuses (esp_efuse_rtc_calib_get_init_code, version 1: esp32s3_adc.c's
// efuse_initial_code), or 0 when they hold no calibration (BLK_VERSION_MAJOR, BLOCK2's bits 128-129, not 1)
static unsigned int efuse_initial_code(void)
{
    if (block2_bits(128, 2) != 1u)
    {
        return 0;
    }

    return block2_bits(149, 8) + 1850u + block2_bits(157, 6) + 90u + block2_bits(163, 6) + block2_bits(169, 6) + 70u;
}

// The SAR's power (ESP-IDF's count, which also turns the SAR block's analog I2C on: regi2c_saradc_enable) and the SAR's
// I2C power (RTC_CNTL_ANA_CONF's SAR_I2C_PU, set after reset, as esp32s3_adc.c and adc_ll_calibration_prepare set it), once;
// the initial code read
static void power_up(void)
{
    sar_periph_ctrl_adc_oneshot_power_acquire();
    SET_PERI_REG_MASK(RTC_CNTL_ANA_CONF_REG, RTC_CNTL_SAR_I2C_PU_M);
    initial_code = efuse_initial_code();
}

// The reader's clock divider 1 and its data not inverted, the channel's attenuation (12 dB), ADC1 under the RTC
// controller, started and given its pad by software (esp32s3_adc.c's power_up and convert1), then the SAR's reference and
// initial code (its calibrate)
static void set_up(unsigned int channel)
{
    adc_ll_set_sar_clk_div(ADC_UNIT_1, ADC_LL_SAR_CLK_DIV_DEFAULT(ADC_UNIT_1));
    adc_oneshot_ll_output_invert(ADC_UNIT_1, ADC_LL_DATA_INVERT_DEFAULT(ADC_UNIT_1));
    adc_ll_set_controller(ADC_UNIT_1, ADC_LL_CTRL_RTC);
    adc_oneshot_ll_set_atten(ADC_UNIT_1, (adc_channel_t)channel, ADC_ATTEN_DB_12);
    adc_oneshot_ll_set_channel(ADC_UNIT_1, (adc_channel_t)channel);
    adc_ll_calibration_init(ADC_UNIT_1);
    if (initial_code != 0)
    {
        adc_ll_set_calibration_param(ADC_UNIT_1, initial_code);
    }
}

#endif

// ---- Both chips ---------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    channel_of(pin);
    unsigned int ps = espidf_analog_interrupts_off();
    // not driven, no pull, the GPIO's pad (an ESP32 RTC pad's MUX_SEL clear), then its digital input off: the pad is the
    // analog switch's (ESP-IDF's gpio_config_as_analog; esp32s3_adc.c's and esp32_adc.c's AdcInput)
    ChipSharp_Runtime_PinInput(pin);
    gpio_ll_input_disable(&GPIO, (uint32_t)pin);
    mark_input(pin);
    espidf_analog_interrupts_back(ps);
}

// Waits (at most WAIT_MICROSECONDS, esp_timer's) until ready() says so; true when it did
static int wait_for(int (*ready)(void))
{
    unsigned long long deadline = espidf_analog_microseconds() + WAIT_MICROSECONDS;
    while (!ready())
    {
        if (espidf_analog_microseconds() > deadline)
        {
            return 0;
        }
    }

    return 1;
}

static int controller_idle(void)
{
    return HAL_FORCE_READ_U32_REG_FIELD(SENS.sar_slave_addr1, meas_status) == 0;
}

static int conversion_done(void)
{
    return MEAS1.meas1_done_sar != 0;
}

// One conversion of ADC1's channel: set up, its controller idle, the start low then high, the result (12 bits)
static unsigned int convert(unsigned int channel)
{
    set_up(channel);
    wait_for(controller_idle);
    MEAS1.meas1_start_sar = 0;
    MEAS1.meas1_start_sar = 1;
    int done = wait_for(conversion_done);
#if CONFIG_IDF_TARGET_ESP32
    if (!done)
    {
        return 0; // esp32_adc.c's: a conversion that does not end within 2 ms reads 0
    }
#else
    (void)done;   // esp32s3_adc.c's: the register as it reads after 2 ms
#endif
    return (unsigned int)adc_oneshot_ll_get_raw_result(ADC_UNIT_1) & 0xfffu;
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    unsigned int channel = channel_of(pin);
    if (!is_input(pin))
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    if (!powered)
    {
        power_up();
        powered = 1;
    }

    unsigned int reading = convert(channel);
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    return (chipsharp_i32)reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

#if CONFIG_IDF_TARGET_ESP32

// The chip's Vref in millivolts: EFUSE_BLK0_RDATA4's ADC_VREF when burnt (sign and magnitude, 7 mV a step from 1100:
// ESP-IDF's read_efuse_vref, esp32_adc.c's vref_millivolts), else 1100
static int vref_millivolts(void)
{
    unsigned int bits = (REG_READ(EFUSE_BLK0_RDATA4_REG) & EFUSE_RD_ADC_VREF_M) >> EFUSE_RD_ADC_VREF_S;
    int steps = (int)(bits & 0x0fu);
    return VREF_DESIGN_MV + ((bits & 0x10u) != 0 ? -steps : steps) * VREF_STEP_MV;
}

// The volts a reading of 4096 is on ESP-IDF's line at 12 dB (esp32_adc.c): Vref * 196602 / 65536
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return (double)vref_millivolts() * (double)ADC1_SCALE_12_DB / 65536.0 / 1000.0;
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    chipsharp_hardware_failure("System.PlatformNotSupportedException: The ESP32 has no documented temperature sensor (its "
        "TRM gives none, and ESP-IDF's temperature sensor driver does not support the ESP32).", 0, 0, 0, 0);
}

#else // the ESP32-S3

// The nominal full scale at 12 dB (esp32s3_adc.c): 4095 is 3.1 V, so 4096 is a 4095th more
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 3.1 * 4096.0 / 4095.0;
}

static int sensor_ready(void)
{
    return SENS.sar_tctrl.tsens_ready != 0;
}

// The offset of the range the sensor is in: TSENS_DAC's value looked up in ESP-IDF's table (temperature_sensor_periph.c),
// 0 (offset 0's range, the one ESP-IDF and esp32s3_adc.c start it in) when it is none of them
static int sensor_offset(void)
{
    uint32_t dac = temperature_sensor_ll_get_offset();
    for (int i = 0; i < TEMPERATURE_SENSOR_ATTR_RANGE_NUM; i++)
    {
        if ((uint32_t)temperature_sensor_attributes[i].reg_val == dac)
        {
            return temperature_sensor_attributes[i].offset;
        }
    }

    return 0;
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    // the sensor's clock, reset, power and range (ESP-IDF's count, shared with the PHY), once, then a moment for it to
    // settle, as esp32s3_adc.c waits (ESP-IDF waits 200 us before its first reading: sar_tsens_ctrl.c), without the lock,
    // which the PHY may want meanwhile
    int first = 0;
    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    if (!sensor_on)
    {
        temperature_sensor_power_acquire();
        sensor_on = 1;
        first = 1;
    }

    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    if (first)
    {
        esp_rom_delay_us(300);
    }

    portENTER_CRITICAL_SAFE(&rtc_spinlock);
    // a reading (temperature_sensor_ll_get_raw_value, with esp32s3_adc.c's time limit): dump the result, wait until it is
    // ready, read its 8 bits
    SENS.sar_tctrl.tsens_dump_out = 1;
    wait_for(sensor_ready);
    SENS.sar_tctrl.tsens_dump_out = 0;
    unsigned int raw = HAL_FORCE_READ_U32_REG_FIELD(SENS.sar_tctrl, tsens_out);
    int offset = sensor_offset();
    portEXIT_CRITICAL_SAFE(&rtc_spinlock);
    return TEMPERATURE_SENSOR_LL_ADC_FACTOR * (double)raw - TEMPERATURE_SENSOR_LL_DAC_FACTOR * (double)offset
        - TEMPERATURE_SENSOR_LL_OFFSET_FACTOR;
}

#endif

#endif // the RISC-V chips, the ESP32-S3 and the ESP32
