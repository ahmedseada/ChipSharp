// ChipSharp runtime for the Espressif ESP32-S3: analog inputs, ChipSharp.Hardware.Adc, on the SAR ADCs read one at a time
// through their RTC controllers, and the temperature sensor.
//
// Freestanding, like the shared layer's files. The S3 has two SAR ADCs of 10 channels each (soc_caps.h
// SOC_ADC_PERIPH_NUM 2, SOC_ADC_CHANNEL_NUM 10; ESP-IDF's adc_channel.h): ADC1's channel n is GPIO n + 1 (GPIO1 to
// GPIO10), ADC2's is GPIO n + 11 (GPIO11 to GPIO20; GPIO19 and GPIO20 are the board's USB, which its "pinFunctions.adc"
// leaves out). 12 bits (SOC_ADC_RTC_MAX_BITWIDTH): a reading is 0 to 4095, AdcFullScale() is 4096. Not the C5's: the S3's
// one-shot reads go through SENS, the RTC controllers of the SAR ADCs (SOC_ADC_RTC_CTRL_SUPPORTED), where the C5's go
// through APB_SARADC's digital controller, so this file is the S3's own.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (its digital input, output and pulls off)
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion
//   ChipSharp_Runtime_AdcTemperature  Adc.Temperature: the chip's temperature sensor, in degrees Celsius
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 3.1 * 4096 / 4095, the nominal (below)
//   ChipSharp_Runtime_AdcFullScale    4096
//
// A conversion is ESP-IDF's adc_oneshot_read for the S3 (adc_oneshot_hal_setup and _convert; hal/esp32s3 adc_ll.h): the
// SAR's clock and power on by software (sar_ctrl_ll_set_power_mode SAR_CTRL_LL_POWER_ON: SENS_SAR_PERI_CLK_GATE_CONF's
// SARADC_CLK_EN, SENS_SAR_POWER_XPD_SAR's FORCE_XPD_SAR 3), the analog I2C master's SAR interface on
// (regi2c_ctrl_ll_i2c_sar_periph_enable: ANA_CONFIG_REG's I2C_SAR bit cleared, ANA_CONFIG2_REG's ANA_SAR_CFG2 set), the
// reader's clock divider 1 and its data not inverted (ADC_LL_SAR_CLK_DIV_DEFAULT, ADC_LL_DATA_INVERT_DEFAULT), the unit
// under the RTC controller and started and given its channel by software (adc_ll_set_controller ADC_LL_CTRL_RTC: ADC1's
// SAR1_DIG_FORCE 0, MEAS1_START_FORCE 1, SAR1_EN_PAD_FORCE 1; ADC2's the same, its arbiter as ESP-IDF's
// ADC_ARBITER_CONFIG_DEFAULT leaves it: fixed priorities, RTC 1, APB 0, Wi-Fi 2), the channel's attenuation in
// SENS_SAR_ATTEN1 or 2 (two bits a channel), the channel the one bit of SAR1_EN_PAD (or SAR2's), then MEAS1_START_SAR low
// and high (after MEAS_STATUS reads idle, adc_oneshot_ll_start) and MEAS1_DONE_SAR says MEAS1_DATA_SAR holds the result.
// ADC2's data has two flag bits above its 13 (adc_ll_rtc_output_data_t): not 0 when the arbiter gave the SAR to another
// controller, and the conversion is then tried again (a few times; with no radio running nothing else asks for it).
//
// Attenuation and range. The input's attenuation is 12 dB (ADC_ATTEN_DB_12, the most the chip has), whose measurable range
// is 0 to 3100 mV, and a reading converts as Vout = Dout * Vmax / Dmax, Vmax that range's top and Dmax 4095 (ESP-IDF
// v4.4's ADC guide for the S3, "ADC Attenuation" and "ADC Conversion"): AdcReference() is that nominal scale.
// Uncalibrated: ESP-IDF writes the SAR's initial code over the analog I2C, from the eFuses or a self-calibration
// (adc_ll_calibration_init and adc_ll_set_calibration_param, through the ROM's regi2c functions, which this runtime does
// not call), and corrects the readings by curve fitting against eFuse values (esp_adc's adc_cali_curve_fitting.c); this
// runtime does neither, so a reading's scale may be some percent off the nominal, with an offset near 0 V. Not tried on
// hardware.
//
// The temperature sensor (in SENS too: soc_caps.h SOC_TEMP_SENSOR_SUPPORTED): its clock and power on by software, then
// its result dumped (TSENS_DUMP_OUT, then TSENS_READY) as hal/esp32s3 temperature_sensor_ll.h does, and the 8-bit raw
// value gives celsius = 0.4386 * raw - 27.88 * offset - 20.52 (TEMPERATURE_SENSOR_LL_ADC_FACTOR, DAC_FACTOR,
// OFFSET_FACTOR), with the offset of the range 0: ESP-IDF sets the sensor's range over the analog I2C (I2C_SARADC_TSENS_DAC,
// 15 for the range -10 to 80 degrees Celsius of offset 0: soc/esp32s3 temperature_sensor_periph.c), which this runtime
// leaves as the chip starts. Within a few degrees from -10 to 80 degrees Celsius, a degree or two above the air around
// the chip, which warms the sensor too; not tried on hardware.
//
// A pin that is not an analog input, or an input used before Adc.Input, stops the program with a message
// (chipsharp_hardware_failure, espressif_failures.c).

#include "chipsharp_hardware.h"
#include "esp32s3_chip.h"
#include "espressif.h"

#define FIRST_PIN 1
#define LAST_PIN 20
#define ADC2_FIRST_PIN 11
#define FULL_SCALE 4096
#define ATTENUATION_12_DB 3u

// The analog I2C master's configuration registers, which the SVD does not have (ESP-IDF's soc/esp32s3 regi2c_defs.h:
// ANA_CONFIG_REG 0x6000E044, I2C_SAR_M bit 18; ANA_CONFIG2_REG 0x6000E048, ANA_SAR_CFG2_M bit 16)
#define ANA_CONFIG (*(volatile uint32_t *)0x6000E044u)
#define ANA_CONFIG_I2C_SAR (1u << 18)
#define ANA_CONFIG2 (*(volatile uint32_t *)0x6000E048u)
#define ANA_CONFIG2_SAR_CFG2 (1u << 16)

// ADC2's flag bits (adc_ll_rtc_output_data_t: 13 bits of data, a reserved one, two of flag)
#define ADC2_FLAG_MASK 0xc000u
#define ADC2_TRIES 4

static unsigned int powered;         // the ADCs are set up and powered
static unsigned int inputs;          // bit n: GPIOn is an analog input

static void spin_microseconds(unsigned int microseconds)
{
    unsigned long long until = chipsharp_esp_ticks() + (unsigned long long)microseconds * ESP_TICKS_PER_MICROSECOND;
    while (chipsharp_esp_ticks() < until)
    {
    }
}

static void check_pin(chipsharp_i32 pin)
{
    if (pin < FIRST_PIN || pin > LAST_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the ESP32-S3 they are "
            "GPIO1 to GPIO10 (ADC1's channels 0 to 9) and GPIO11 to GPIO20 (ADC2's). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    check_pin(pin);
    unsigned int enabled = esp_interrupts_off();
    // no output, no digital input, no pull, the GPIO's own function: the pad is the analog switch's (ESP-IDF's
    // gpio_config_as_analog; the pad's RTC side stays as the reset leaves it, not the RTC's)
    GPIO_ENABLE_W1TC = 1u << pin;
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~(IO_MUX_GPIO0_FUN_IE_MASK | IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK
        | IO_MUX_GPIO0_MCU_SEL_MASK)) | IO_MUX_GPIO0_MCU_SEL(ESP_IO_MUX_GPIO);
    inputs |= 1u << pin;
    esp_interrupts_back(enabled);
}

// Powers the SAR ADCs and gives both to the RTC controllers, once (adc_oneshot_hal_setup and sar_periph_ctrl's
// s_sar_power_acquire).
static void power_up(void)
{
    SENS_SAR_PERI_CLK_GATE_CONF |= SENS_SAR_PERI_CLK_GATE_CONF_SARADC_CLK_EN_MASK;
    SENS_SAR_POWER_XPD_SAR = (SENS_SAR_POWER_XPD_SAR & ~SENS_SAR_POWER_XPD_SAR_FORCE_XPD_SAR_MASK)
        | SENS_SAR_POWER_XPD_SAR_FORCE_XPD_SAR(3);
    ANA_CONFIG &= ~ANA_CONFIG_I2C_SAR;
    ANA_CONFIG2 |= ANA_CONFIG2_SAR_CFG2;

    SENS_SAR_READER1_CTRL = (SENS_SAR_READER1_CTRL & ~(SENS_SAR_READER1_CTRL_SAR_SAR1_CLK_DIV_MASK
            | SENS_SAR_READER1_CTRL_SAR_SAR1_DATA_INV_MASK))
        | SENS_SAR_READER1_CTRL_SAR_SAR1_CLK_DIV(1);
    SENS_SAR_READER2_CTRL = (SENS_SAR_READER2_CTRL & ~(SENS_SAR_READER2_CTRL_SAR_SAR2_CLK_DIV_MASK
            | SENS_SAR_READER2_CTRL_SAR_SAR2_DATA_INV_MASK))
        | SENS_SAR_READER2_CTRL_SAR_SAR2_CLK_DIV(1);
    SENS_SAR_MEAS1_MUX &= ~SENS_SAR_MEAS1_MUX_SAR1_DIG_FORCE_MASK;
    SENS_SAR_MEAS1_CTRL2 |= SENS_SAR_MEAS1_CTRL2_MEAS1_START_FORCE_MASK | SENS_SAR_MEAS1_CTRL2_SAR1_EN_PAD_FORCE_MASK;
    SENS_SAR_MEAS2_CTRL2 |= SENS_SAR_MEAS2_CTRL2_MEAS2_START_FORCE_MASK | SENS_SAR_MEAS2_CTRL2_SAR2_EN_PAD_FORCE_MASK;
    // ADC2's arbiter (adc_hal_arbiter_config with ADC_ARBITER_CONFIG_DEFAULT: adc_ll_set_arbiter_work_mode FIX,
    // adc_ll_set_arbiter_priority 1, 0, 2) and the power detector's capacitor tuning (adc_ll_pwdet_set_cct 4)
    APB_SARADC_ARB_CTRL = APB_SARADC_ARB_CTRL_ADC_ARB_FIX_PRIORITY_MASK | APB_SARADC_ARB_CTRL_ADC_ARB_RTC_PRIORITY(1)
        | APB_SARADC_ARB_CTRL_ADC_ARB_APB_PRIORITY(0) | APB_SARADC_ARB_CTRL_ADC_ARB_WIFI_PRIORITY(2)
        | APB_SARADC_ARB_CTRL_ADC_ARB_WIFI_FORCE_MASK;
    SENS_SAR_MEAS2_MUX = (SENS_SAR_MEAS2_MUX & ~SENS_SAR_MEAS2_MUX_SAR2_PWDET_CCT_MASK) | SENS_SAR_MEAS2_MUX_SAR2_PWDET_CCT(4);
    powered = 1;
}

// Waits (at most 2 ms) until bits of the register are set, or (want 0) clear.
static void wait_for(volatile uint32_t *reg, uint32_t bits, int want)
{
    unsigned long long deadline = chipsharp_esp_ticks() + 2000u * ESP_TICKS_PER_MICROSECOND;
    while ((((*reg & bits) != 0) != (want != 0)) && chipsharp_esp_ticks() < deadline)
    {
    }
}

// One conversion of ADC1's channel: its attenuation, its pad, the start low and then high, the result.
static unsigned int convert1(unsigned int channel)
{
    SENS_SAR_ATTEN1 = (SENS_SAR_ATTEN1 & ~(3u << (2u * channel))) | (ATTENUATION_12_DB << (2u * channel));
    SENS_SAR_MEAS1_CTRL2 = (SENS_SAR_MEAS1_CTRL2 & ~SENS_SAR_MEAS1_CTRL2_SAR1_EN_PAD_MASK)
        | SENS_SAR_MEAS1_CTRL2_SAR1_EN_PAD(1u << channel);
    wait_for(&SENS_SAR_SLAVE_ADDR1, SENS_SAR_SLAVE_ADDR1_SAR_SARADC_MEAS_STATUS_MASK, 0);
    SENS_SAR_MEAS1_CTRL2 &= ~SENS_SAR_MEAS1_CTRL2_MEAS1_START_SAR_MASK;
    SENS_SAR_MEAS1_CTRL2 |= SENS_SAR_MEAS1_CTRL2_MEAS1_START_SAR_MASK;
    wait_for(&SENS_SAR_MEAS1_CTRL2, SENS_SAR_MEAS1_CTRL2_MEAS1_DONE_SAR_MASK, 1);
    return SENS_SAR_MEAS1_CTRL2 & 0xfffu;
}

// One conversion of ADC2's channel, tried again while the arbiter gave the SAR to another controller.
static unsigned int convert2(unsigned int channel)
{
    SENS_SAR_ATTEN2 = (SENS_SAR_ATTEN2 & ~(3u << (2u * channel))) | (ATTENUATION_12_DB << (2u * channel));
    SENS_SAR_MEAS2_CTRL2 = (SENS_SAR_MEAS2_CTRL2 & ~SENS_SAR_MEAS2_CTRL2_SAR2_EN_PAD_MASK)
        | SENS_SAR_MEAS2_CTRL2_SAR2_EN_PAD(1u << channel);
    unsigned int raw = 0;
    for (int tries = 0; tries < ADC2_TRIES; tries++)
    {
        SENS_SAR_MEAS2_CTRL2 &= ~SENS_SAR_MEAS2_CTRL2_MEAS2_START_SAR_MASK;
        SENS_SAR_MEAS2_CTRL2 |= SENS_SAR_MEAS2_CTRL2_MEAS2_START_SAR_MASK;
        wait_for(&SENS_SAR_MEAS2_CTRL2, SENS_SAR_MEAS2_CTRL2_MEAS2_DONE_SAR_MASK, 1);
        raw = SENS_SAR_MEAS2_CTRL2 & 0xffffu;
        if ((raw & ADC2_FLAG_MASK) == 0)
        {
            break;
        }
    }

    return raw & 0xfffu;
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    check_pin(pin);
    if ((inputs & (1u << pin)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    unsigned int enabled = esp_interrupts_off();
    if (!powered)
    {
        power_up();
    }

    unsigned int reading = pin < ADC2_FIRST_PIN ? convert1((unsigned int)pin - FIRST_PIN)
        : convert2((unsigned int)pin - ADC2_FIRST_PIN);
    esp_interrupts_back(enabled);
    return (chipsharp_i32)reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// The nominal full scale at 12 dB (above): 4095 is 3.1 V, so 4096 is a 4095th more.
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 3.1 * 4096.0 / 4095.0;
}

static unsigned int sensor_on; // the temperature sensor is powered

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    unsigned int enabled = esp_interrupts_off();
    if (!sensor_on)
    {
        // its clock, a reset, then its power by software (temperature_sensor_ll_bus_clk_enable, _reset_module, _enable),
        // and a moment for it to settle (ESP-IDF waits for its first reading)
        SENS_SAR_PERI_CLK_GATE_CONF |= SENS_SAR_PERI_CLK_GATE_CONF_TSENS_CLK_EN_MASK;
        SENS_SAR_PERI_RESET_CONF |= SENS_SAR_PERI_RESET_CONF_SAR_TSENS_RESET_MASK;
        SENS_SAR_PERI_RESET_CONF &= ~SENS_SAR_PERI_RESET_CONF_SAR_TSENS_RESET_MASK;
        SENS_SAR_TSENS_CTRL |= SENS_SAR_TSENS_CTRL_SAR_TSENS_POWER_UP_FORCE_MASK;
        SENS_SAR_TSENS_CTRL2 |= SENS_SAR_TSENS_CTRL2_SAR_TSENS_XPD_FORCE_MASK;
        SENS_SAR_TSENS_CTRL |= SENS_SAR_TSENS_CTRL_SAR_TSENS_POWER_UP_MASK;
        spin_microseconds(300);
        sensor_on = 1;
    }

    // a reading (temperature_sensor_ll_get_raw_value): dump the result, wait until it is ready, read its 8 bits
    SENS_SAR_TSENS_CTRL |= SENS_SAR_TSENS_CTRL_SAR_TSENS_DUMP_OUT_MASK;
    wait_for(&SENS_SAR_TSENS_CTRL, SENS_SAR_TSENS_CTRL_SAR_TSENS_READY_MASK, 1);
    SENS_SAR_TSENS_CTRL &= ~SENS_SAR_TSENS_CTRL_SAR_TSENS_DUMP_OUT_MASK;
    unsigned int raw = SENS_SAR_TSENS_CTRL & SENS_SAR_TSENS_CTRL_SAR_TSENS_OUT_MASK;
    esp_interrupts_back(enabled);
    return 0.4386 * (double)raw - 20.52;
}
