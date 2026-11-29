// ChipSharp runtime for the Espressif ESP32: analog inputs, ChipSharp.Hardware.Adc, on the SAR ADCs' RTC controllers, one
// conversion at a time (ESP-IDF's adc_oneshot on the ESP32).
//
// Freestanding, like esp32_runtime.c. The ESP32 has two 12-bit SAR ADCs (TRM v5, 31.3; soc/esp32 adc_channel.h):
//   ADC1, 8 channels: GPIO36 (SENSOR_VP, channel 0), 37, 38, 39 (SENSOR_VN, 3), 32, 33, 34, 35 (7)
//   ADC2, 10 channels: GPIO4 (channel 0), 0, 2, 15, 13, 12, 14, 27, 25, 26 (9)
// ADC2 is Wi-Fi's while Wi-Fi runs (TRM 31.3.1: "If Wi-Fi module is using the SAR ADC2, users can not measure the analog
// signal from the pins using SAR ADC2"; ESP-IDF's adc_lock): ChipSharp runs no Wi-Fi, so both are the program's. GPIO0, 2,
// 12 and 15 are strapping pins, and GPIO37 and 38 are not on the DevKitC's headers (nor the WROOM-32's): the board's
// "pinFunctions.adc" leaves them out. A reading is 12 bits, 0 to 4095: AdcFullScale() is 4096.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (not driven, no pull, its digital input off)
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 3.0 times the chip's Vref, 3.3 with 1.1 V
//   ChipSharp_Runtime_AdcFullScale    4096
//   ChipSharp_Runtime_AdcTemperature  the ESP32 has no documented temperature sensor: the program stops, saying so
//
// The pad (ESP-IDF's gpio_config_as_analog): not driven, its pulls off, its IO MUX function the GPIO with FUN_IE off, an
// RTC pad's MUX_SEL clear (ESP-IDF v5.5 leaves the pad the digital side's: the analog switch reads it whatever MUX_SEL).
//
// A conversion, as ESP-IDF's adc_oneshot_hal_setup and adc_oneshot_hal_convert do it on the ESP32 (hal/esp32 adc_ll.h,
// sar_ctrl_ll.h; the registers of SENS, 0x3ff48800): the SAR powered by software (SENS_SAR_MEAS_WAIT2's FORCE_XPD_SAR 3,
// sar_periph_ctrl_adc_oneshot_power_acquire), the hall sensor and the amplifier off (adc_ll_hall_disable,
// adc_ll_amp_disable: "Currently the LNA is not open, close it by default"), the SAR's clock divider 1
// (ADC_LL_SAR_CLK_DIV_DEFAULT), the data inverted (SAR1_DATA_INV / SAR2_DATA_INV 1: ADC_LL_DATA_INVERT_DEFAULT is 1 on the
// ESP32, its RTC controllers' raw data is the complement), the attenuation of the channel (SENS_SAR_ATTEN1/2, two bits a
// channel), 12 bits (SAR1_BIT_WIDTH and SAR1_SAMPLE_BIT 3), the channel's pad (SAR1_EN_PAD, a bit each), the RTC
// controller started by software (adc_ll_set_controller ADC_LL_CTRL_RTC: SAR1_DIG_FORCE 0, MEAS1_START_FORCE 1,
// SAR1_EN_PAD_FORCE 1, and for ADC2 the PWDET controller's mux off, APB_CTRL's SARADC_SAR2_MUX 1, and the power
// detector's capacitance ADC_LL_PWDET_CCT_DEFAULT 4), then MEAS1_START_SAR 0 and 1 (ADC1 once its controller is idle,
// SENS_SAR_SLAVE_ADDR1's MEAS_STATUS 0), MEAS1_DONE_SAR, and the result in MEAS1_DATA_SAR (ADC2: MEAS2_...). With the
// interrupts masked, so that a handler never starts one in the middle of another; a conversion that does not end within
// 2 ms reads 0.
//
// Attenuation and range. Every input is read at 12 dB (ADC_ATTEN_DB_12, register value 3, the most the chip has). ESP-IDF
// characterises a reading at 12 dB as a line (esp_adc/esp32/adc_cali_line_fitting.c, characterize_using_vref): volts =
// raw * Vref * 196602 / (4096 * 65536) + 142 mV for ADC1 (adc1_vref_atten_scale[3], adc1_vref_atten_offset[3]), so a
// reading of 4096 is 196602 / 65536 = 3.0 times Vref above the offset: 3.3 V with the design's Vref of 1100 mV.
// AdcReference() is that scale, with the chip's own Vref when its eFuses have one: EFUSE_BLK0_RDATA4's ADC_VREF (5 bits,
// sign and magnitude, 7 mV a step from 1100 mV: read_efuse_vref, "ESP32 chips ... after 1st week of Mar 2018" have it),
// else 1100 mV. What it leaves out: the offset (about 142 mV: a reading of 0 is anything below it), the curve above
// readings of about 2880, where the chip reads less than the line (ESP-IDF's lookup table for 12 dB), the two-point eFuse
// calibration some chips have (EFUSE_BLK3), and ADC2's scale, 0.3% from ADC1's (adc2_vref_atten_scale[3] 197170). The
// datasheet's accurate range at 12 dB is 150 to 2450 mV.
//
// ESP32 errata GPIO-3.11: powering ADC1 or ADC2 up pulls GPIO36 and GPIO39 down for about 80 ns. The SAR is powered once,
// at the first Adc.Read, and stays on: a program that watches GPIO36 or 39 may see one short low pulse then.
//
// A pin that is not an analog input, or an input used before Adc.Input, stops the program with a message
// (chipsharp_hardware_failure, esp32_failures.c).

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define FULL_SCALE 4096
#define ATTENUATION_12_DB 3u
#define BITS_12 3u
#define PWDET_CCT_DEFAULT 4u          // ADC_LL_PWDET_CCT_DEFAULT
#define FORCE_PU 3u                   // SENS_FORCE_XPD_SAR_PU
#define FORCE_PD 2u                   // SENS_FORCE_XPD_AMP_PD
#define AMP_WAIT3_MASK 0xffffu        // SENS_SAR_MEAS_WAIT2's SAR_AMP_WAIT3 (the SVD gives bit 0 a second field too)
#define VREF_DESIGN_MV 1100           // ESP-IDF's VREF_OFFSET
#define VREF_STEP_MV 7                // VREF_STEP_SIZE
#define ADC1_SCALE_12_DB 196602u      // adc1_vref_atten_scale[3]

// A pin's ADC: (unit << 4) | channel, unit 1 or 2 (adc_channel.h); 0 for a pin that is none
static const unsigned char adc_of[ESP32_PIN_LIMIT] =
{
    0x21, 0, 0x22, 0, 0x20, 0, 0, 0, 0, 0,                          // GPIO0 ADC2_CH1, GPIO2 CH2, GPIO4 CH0
    0, 0, 0x25, 0x24, 0x26, 0x23, 0, 0, 0, 0,                       // GPIO12 CH5, 13 CH4, 14 CH6, 15 CH3
    0, 0, 0, 0, 0, 0x28, 0x29, 0x27, 0, 0,                          // GPIO25 CH8, 26 CH9, 27 CH7
    0, 0, 0x14, 0x15, 0x16, 0x17, 0x10, 0x11, 0x12, 0x13,           // GPIO32-35 ADC1_CH4-7, 36-39 ADC1_CH0-3
};

static unsigned int powered;     // the SAR is powered and set up
static unsigned long long inputs; // bit n: GPIOn is an analog input

static unsigned int check_pin(chipsharp_i32 pin)
{
    if (pin < 0 || pin >= ESP32_PIN_LIMIT || adc_of[pin] == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the ESP32 they are "
            "GPIO 32-39 (ADC1) and GPIO 0, 2, 4, 12-15 and 25-27 (ADC2). (Parameter 'pin')", pin, 0, 0, 0);
    }

    return adc_of[pin];
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    check_pin(pin);
    unsigned int ps = esp32_interrupts_off();
    ChipSharp_Runtime_PinInput(pin); // not driven, no pull, the GPIO's pad (an RTC pad's MUX_SEL clear)
    ESP32_IO_MUX(chipsharp_esp32_pad(pin)->iomux) &= ~IO_MUX_GPIO0_FUN_IE_MASK;
    inputs |= 1ull << pin;
    esp32_interrupts_back(ps);
}

// The SAR powered and the parts it would share off, once (interrupts are masked).
static void power_up(void)
{
    SENS_SAR_MEAS_WAIT2 = (SENS_SAR_MEAS_WAIT2 & ~(SENS_SAR_MEAS_WAIT2_FORCE_XPD_SAR_MASK
        | SENS_SAR_MEAS_WAIT2_FORCE_XPD_AMP_MASK | AMP_WAIT3_MASK))
        | SENS_SAR_MEAS_WAIT2_FORCE_XPD_SAR(FORCE_PU) | SENS_SAR_MEAS_WAIT2_FORCE_XPD_AMP(FORCE_PD) | 1u;
    SENS_SAR_MEAS_CTRL &= ~(SENS_SAR_MEAS_CTRL_AMP_RST_FB_FSM_MASK | SENS_SAR_MEAS_CTRL_AMP_SHORT_REF_FSM_MASK
        | SENS_SAR_MEAS_CTRL_AMP_SHORT_REF_GND_FSM_MASK);
    SENS_SAR_MEAS_WAIT1 = SENS_SAR_MEAS_WAIT1_SAR_AMP_WAIT1(1) | SENS_SAR_MEAS_WAIT1_SAR_AMP_WAIT2(1);
    RTC_IO_HALL_SENS &= ~(RTC_IO_HALL_SENS_XPD_HALL_MASK | RTC_IO_HALL_SENS_HALL_PHASE_MASK);
    SENS_SAR_TOUCH_CTRL1 |= SENS_SAR_TOUCH_CTRL1_XPD_HALL_FORCE_MASK | SENS_SAR_TOUCH_CTRL1_HALL_PHASE_FORCE_MASK;
    powered = 1;
}

// Waits for a done bit, 2 ms at most; 1 when it came.
static unsigned int wait_done(volatile uint32_t *reg, uint32_t done)
{
    unsigned long long deadline = esp32_ticks() + 2000u * ESP32_TICKS_PER_MICROSECOND;
    while ((*reg & done) == 0)
    {
        if (esp32_ticks() > deadline)
        {
            return 0;
        }
    }

    return 1;
}

static unsigned int convert1(unsigned int channel)
{
    SENS_SAR_READ_CTRL = (SENS_SAR_READ_CTRL & ~(SENS_SAR_READ_CTRL_SAR1_CLK_DIV_MASK
        | SENS_SAR_READ_CTRL_SAR1_SAMPLE_BIT_MASK | SENS_SAR_READ_CTRL_SAR1_DIG_FORCE_MASK))
        | SENS_SAR_READ_CTRL_SAR1_CLK_DIV(1) | SENS_SAR_READ_CTRL_SAR1_SAMPLE_BIT(BITS_12) | SENS_SAR_READ_CTRL_SAR1_DATA_INV_MASK;
    SENS_SAR_START_FORCE = (SENS_SAR_START_FORCE & ~SENS_SAR_START_FORCE_SAR1_BIT_WIDTH_MASK)
        | SENS_SAR_START_FORCE_SAR1_BIT_WIDTH(BITS_12);
    SENS_SAR_ATTEN1 = (SENS_SAR_ATTEN1 & ~(3u << (2u * channel))) | (ATTENUATION_12_DB << (2u * channel));
    uint32_t start = SENS_SAR_MEAS_START1_MEAS1_START_FORCE_MASK | SENS_SAR_MEAS_START1_SAR1_EN_PAD_FORCE_MASK
        | SENS_SAR_MEAS_START1_SAR1_EN_PAD(1u << channel);
    unsigned long long deadline = esp32_ticks() + 2000u * ESP32_TICKS_PER_MICROSECOND;
    while ((SENS_SAR_SLAVE_ADDR1 & SENS_SAR_SLAVE_ADDR1_MEAS_STATUS_MASK) != 0 && esp32_ticks() <= deadline)
    {
    }

    SENS_SAR_MEAS_START1 = start;
    SENS_SAR_MEAS_START1 = start | SENS_SAR_MEAS_START1_MEAS1_START_SAR_MASK;
    if (!wait_done(&SENS_SAR_MEAS_START1, SENS_SAR_MEAS_START1_MEAS1_DONE_SAR_MASK))
    {
        return 0;
    }

    return SENS_SAR_MEAS_START1 & 0xfffu;
}

static unsigned int convert2(unsigned int channel)
{
    SENS_SAR_READ_CTRL2 = (SENS_SAR_READ_CTRL2 & ~(SENS_SAR_READ_CTRL2_SAR2_CLK_DIV_MASK
        | SENS_SAR_READ_CTRL2_SAR2_SAMPLE_BIT_MASK | SENS_SAR_READ_CTRL2_SAR2_DIG_FORCE_MASK
        | SENS_SAR_READ_CTRL2_SAR2_PWDET_FORCE_MASK))
        | SENS_SAR_READ_CTRL2_SAR2_CLK_DIV(1) | SENS_SAR_READ_CTRL2_SAR2_SAMPLE_BIT(BITS_12) | SENS_SAR_READ_CTRL2_SAR2_DATA_INV_MASK;
    SENS_SAR_START_FORCE = (SENS_SAR_START_FORCE & ~(SENS_SAR_START_FORCE_SAR2_BIT_WIDTH_MASK
        | SENS_SAR_START_FORCE_SAR2_PWDET_CCT_MASK))
        | SENS_SAR_START_FORCE_SAR2_BIT_WIDTH(BITS_12) | SENS_SAR_START_FORCE_SAR2_PWDET_CCT(PWDET_CCT_DEFAULT);
    SENS_SAR_ATTEN2 = (SENS_SAR_ATTEN2 & ~(3u << (2u * channel))) | (ATTENUATION_12_DB << (2u * channel));
    APB_CTRL_APB_SARADC_CTRL |= APB_CTRL_APB_SARADC_CTRL_SARADC_SAR2_MUX_MASK;
    uint32_t start = SENS_SAR_MEAS_START2_MEAS2_START_FORCE_MASK | SENS_SAR_MEAS_START2_SAR2_EN_PAD_FORCE_MASK
        | SENS_SAR_MEAS_START2_SAR2_EN_PAD(1u << channel);
    SENS_SAR_MEAS_START2 = start;
    SENS_SAR_MEAS_START2 = start | SENS_SAR_MEAS_START2_MEAS2_START_SAR_MASK;
    if (!wait_done(&SENS_SAR_MEAS_START2, SENS_SAR_MEAS_START2_MEAS2_DONE_SAR_MASK))
    {
        return 0;
    }

    return SENS_SAR_MEAS_START2 & 0xfffu;
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    unsigned int adc = check_pin(pin);
    if ((inputs & (1ull << pin)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    unsigned int ps = esp32_interrupts_off();
    if (!powered)
    {
        power_up();
    }

    unsigned int reading = (adc >> 4) == 1 ? convert1(adc & 15u) : convert2(adc & 15u);
    esp32_interrupts_back(ps);
    return (chipsharp_i32)reading;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// The chip's Vref in millivolts: EFUSE_BLK0_RDATA4's ADC_VREF when burnt (sign and magnitude, 7 mV a step from 1100: ESP-IDF's
// read_efuse_vref and decode_bits with VREF_FORMAT 0), else 1100.
static int vref_millivolts(void)
{
    unsigned int bits = (EFUSE_BLK0_RDATA4 & EFUSE_BLK0_RDATA4_RD_ADC_VREF_MASK) >> EFUSE_BLK0_RDATA4_RD_ADC_VREF_POS;
    int steps = (int)(bits & 0x0fu);
    return VREF_DESIGN_MV + ((bits & 0x10u) != 0 ? -steps : steps) * VREF_STEP_MV;
}

// The volts a reading of 4096 is on ESP-IDF's line at 12 dB (above): Vref * 196602 / 65536.
chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return (double)vref_millivolts() * (double)ADC1_SCALE_12_DB / 65536.0 / 1000.0;
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    chipsharp_hardware_failure("System.PlatformNotSupportedException: The ESP32 has no documented temperature sensor (its "
        "TRM gives none, and ESP-IDF's temperature sensor driver does not support the ESP32).", 0, 0, 0, 0);
}
