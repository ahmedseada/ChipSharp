// ChipSharp runtime for the Espressif ESP32-C3: analog inputs, ChipSharp.Hardware.Adc, on the SAR ADC1 in one-shot mode.
//
// Freestanding, like esp32c3_runtime.c. The C3 has two SAR ADCs: ADC1 with 5 channels on GPIO0 to GPIO4 (ESP-IDF's
// soc/adc_channel.h: channel n is GPIO n), and ADC2 with one, GPIO5, which ESP-IDF does not read on the C3 (adc_oneshot.c
// refuses unit 2 there unless CONFIG_ADC_ONESHOT_FORCE_USE_ADC2_ON_C3: SOC_ADC_DIG_SUPPORTED_UNIT is unit 1 alone), and
// this runtime neither. 12 bits: a reading is 0 to 4095, AdcFullScale() is 4096.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (its digital input and pulls off, not driven)
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion
//   ChipSharp_Runtime_AdcTemperature  Adc.Temperature: the chip's temperature sensor, in degrees Celsius
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 4.4 * 4096 / 4095, the nominal (below)
//   ChipSharp_Runtime_AdcFullScale    4096
//
// Attenuation and range. The input's attenuation is 12 dB (ADC_ATTEN_DB_12, ATTEN3, the most the chip has). The scale is
// the C5's and the C6's nominal one: the SAR's reference, 1100 mV by design, over k = 25% at 12 dB, 4.4 V at 4095, so the
// pins' supply, 3.3 V, reads about 3071. Uncalibrated: ESP-IDF calibrates the SAR's initial code from the eFuses through
// the analog I2C (adc_ll_set_calibration_param) and the readings by curve fitting against eFuse values; this runtime
// does neither, so a reading's scale may be some percent off the nominal, with an offset at 0 V that no source gives.
//
// A conversion follows ESP-IDF's adc_oneshot_hal_setup and _convert with the C3's adc_ll.h: the digital controller of
// APB_SARADC, its clock APB (CLKM_CONF's CLK_SEL 2: "Only support APB clock, should always set to 1 or 2"), 40 MHz as the
// start-up leaves the CPU, over 16 (CLKM_DIV_NUM 15, B 1, A 0: ADC_LL_CLKM_DIV_NUM_DEFAULT), and the SAR clock over 2
// (CTRL's SAR_CLK_DIV 1, ADC_LL_DIGI_SAR_CLK_DIV_DEFAULT), is told the channel and the attenuation in
// APB_SARADC_ONETIME_SAMPLE with unit 1's one-shot sampling on; the start bit goes high and low again, each for 3 us (the
// C3's ADC_LL_ONESHOT_START_PULSE: the start "should at least keep 3 ADC digital controller clock cycle", adc_hal's
// sample_delay_us, 3 us at 2.5 MHz), and APB_SARADC1_DONE in INT_RAW says the result is in SAR1DATA_STATUS; then the
// sampling goes off again (adc_oneshot_ll_disable_all_unit). The ADC is powered and clocked on the first use as ESP-IDF
// does it for the C3: the register clock and a reset (SYSTEM_PERIP_CLK_EN0's APB_SARADC_CLK_EN, PERIP_RST_EN0's
// APB_SARADC_RST: adc_ll_enable_bus_clock, adc_ll_reset_register), the function clock (CLKM_CONF's CLK_EN), and the SAR
// powered by software (CTRL's SAR_CLK_GATED and XPD_SAR_FORCE 3: adc_ll_digi_set_power_manage(ADC_LL_POWER_SW_ON), which
// sar_periph_ctrl_adc_oneshot_power_acquire calls). Not tried on hardware.
//
// The temperature sensor (TSENS, in the same block): its register clock and a reset (SYSTEM_PERIP_CLK_EN1's TSENS_CLK_EN,
// PERIP_RST_EN1's TSENS_RST: temperature_sensor_ll_bus_clk_enable, _reset_module), its clock the crystal (TSENS_CTRL2's
// TSENS_CLK_SEL 1: XTAL), its power on (APB_TSENS_CTRL's TSENS_PU), and the 8-bit result raw gives celsius = 0.4386 * raw
// - 27.88 * offset - 20.52 (ESP-IDF's temperature_sensor_ll.h for the C3: TEMPERATURE_SENSOR_LL_ADC_FACTOR, DAC_FACTOR,
// OFFSET_FACTOR, the C6's), with the offset of the sensor's range 0, the one it starts in.
//
// A pin that is not an analog input, or an input used before Adc.Input, stops the program with a message
// (chipsharp_hardware_failure, espressif_failures.c).

#include "chipsharp_hardware.h"
#include "esp32c3_chip.h"
#include "espressif.h"

#define FIRST_PIN 0
#define LAST_PIN 4
#define FULL_SCALE 4096
#define ATTENUATION_12_DB 3u

static unsigned int powered;         // the ADC is set up and powered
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
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the ESP32-C3 they are "
            "GPIO0 to GPIO4 (ADC1's channels 0 to 4). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    check_pin(pin);
    unsigned int enabled = esp_interrupts_off();
    // no output, no digital input, no pull: the pad is the analog switch's
    GPIO_ENABLE_W1TC = 1u << pin;
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
    ESP_IO_MUX(pin) &= ~(IO_MUX_GPIO0_FUN_IE_MASK | IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK);
    inputs |= 1u << pin;
    esp_interrupts_back(enabled);
}

// Powers the ADC and sets its clocks, once. Interrupts are off.
static void power_up(void)
{
    // the register clock, a reset of the ADC and its registers; the function clock: APB over 16 (div_num 15, b 1, a 0)
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_APB_SARADC_CLK_EN_MASK);
    APB_SARADC_CLKM_CONF = APB_SARADC_CLKM_CONF_CLKM_DIV_NUM(15) | APB_SARADC_CLKM_CONF_CLKM_DIV_B(1)
        | APB_SARADC_CLKM_CONF_CLKM_DIV_A(0) | APB_SARADC_CLKM_CONF_CLK_SEL(2) | APB_SARADC_CLKM_CONF_CLK_EN_MASK;

    // the SAR clock's divider, its clock on, the SAR powered by software (adc_ll_digi_set_power_manage ADC_LL_POWER_SW_ON)
    APB_SARADC_CTRL = (APB_SARADC_CTRL & ~(APB_SARADC_CTRL_SARADC_XPD_SAR_FORCE_MASK | APB_SARADC_CTRL_SARADC_SAR_CLK_DIV_MASK))
        | APB_SARADC_CTRL_SARADC_SAR_CLK_DIV(1) | APB_SARADC_CTRL_SARADC_SAR_CLK_GATED_MASK
        | APB_SARADC_CTRL_SARADC_XPD_SAR_FORCE(3);
    spin_microseconds(10);
    powered = 1;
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

    // channel n of unit 1 is (0 << 3) | n; the unit's one-shot sampling on, the start high and then low
    unsigned int channel = (unsigned int)pin - FIRST_PIN;
    unsigned int sample = APB_SARADC_ONETIME_SAMPLE_SARADC1_ONETIME_SAMPLE_MASK
        | APB_SARADC_ONETIME_SAMPLE_SARADC_ONETIME_ATTEN(ATTENUATION_12_DB)
        | APB_SARADC_ONETIME_SAMPLE_SARADC_ONETIME_CHANNEL(channel);
    APB_SARADC_INT_CLR = APB_SARADC_INT_CLR_APB_SARADC1_DONE_INT_CLR_MASK;
    APB_SARADC_ONETIME_SAMPLE = sample;
    APB_SARADC_ONETIME_SAMPLE = sample | APB_SARADC_ONETIME_SAMPLE_SARADC_ONETIME_START_MASK;
    spin_microseconds(3); // the start must last 3 cycles of the digital controller's clock to be seen
    APB_SARADC_ONETIME_SAMPLE = sample;
    spin_microseconds(3);
    unsigned long long deadline = chipsharp_esp_ticks() + 2000u * ESP_TICKS_PER_MICROSECOND;
    while ((APB_SARADC_INT_RAW & APB_SARADC_INT_RAW_APB_SARADC1_DONE_INT_RAW_MASK) == 0 && chipsharp_esp_ticks() < deadline)
    {
    }

    unsigned int reading = APB_SARADC_SAR1DATA_STATUS & 0xfffu;
    APB_SARADC_ONETIME_SAMPLE = 0; // the sampling off again (adc_oneshot_ll_disable_all_unit)
    esp_interrupts_back(enabled);
    return (chipsharp_i32)reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// The nominal full scale at 12 dB: Vref 1.1 V over k 0.25 is 4095, so 4096 is a 4095th more.
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 1.1 / 0.25 * 4096.0 / 4095.0;
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    unsigned int enabled = esp_interrupts_off();
    if (!powered)
    {
        power_up();
    }

    // the sensor's register clock and a reset, its clock the crystal (TSENS_CLK_SEL 1), then its power; it converts on
    // its own, and the result is the last
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_TSENS_CLK_EN_MASK);
    APB_SARADC_TSENS_CTRL2 |= APB_SARADC_TSENS_CTRL2_TSENS_CLK_SEL_MASK;
    APB_SARADC_APB_TSENS_CTRL = (APB_SARADC_APB_TSENS_CTRL & ~APB_SARADC_APB_TSENS_CTRL_TSENS_CLK_DIV_MASK)
        | APB_SARADC_APB_TSENS_CTRL_TSENS_CLK_DIV(6) | APB_SARADC_APB_TSENS_CTRL_TSENS_PU_MASK;
    spin_microseconds(300);
    unsigned int raw = APB_SARADC_APB_TSENS_CTRL & APB_SARADC_APB_TSENS_CTRL_TSENS_OUT_MASK;
    esp_interrupts_back(enabled);
    return 0.4386 * (double)raw - 20.52;
}
