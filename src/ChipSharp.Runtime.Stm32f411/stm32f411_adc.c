// ChipSharp runtime for the STM32F411CE: ChipSharp.Hardware.Adc, ADC1's ten external inputs (DS10314 Table 8): IN0-IN7
// on PA0-PA7 (pins 0-7), IN8 and IN9 on PB0 and PB1 (16, 17); read in the chip's 12 bits, 0 to 4095 against VDDA (on
// the UFQFPN48, VREF+ is VDDA's pin: DS10314 Table 8), the Black Pill's 3.3 V; and its temperature sensor, channel 18.
// PA5-PA7 are SPI1's pins too, PA0-PA3 TIM2's PWM and PA6, PA7, PB0, PB1 TIM3's: an analog input there takes the pin
// from them.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (MODER's 11, no pull: RM0383 8.3.12); the first
//                                     powers ADC1 up
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion of the pin's channel
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 3.3, VDDA on the Black Pill
//   ChipSharp_Runtime_AdcFullScale    4096
//   ChipSharp_Runtime_AdcTemperature  the sensor's reading (channel 18, ADC_CCR's TSVREFE on: RM0383 11.9), as degrees
//                                     Celsius by the chip's own two readings of it, at 30 and 110 degrees (TS_CAL1 and
//                                     TS_CAL2, taken at VDDA 3.3 V: DS10314 Table 72), a line through them; a chip
//                                     without them (both read the same) by the datasheet's typical V25 (0.76 V) and
//                                     Avg_Slope (2.5 mV/C, DS10314 Table 71), whose offset may be 45 degrees off (RM0383
//                                     11.9)
//
// As RM0383 11 has it: ADC1's clock PCLK2 / 4, 24 MHz (ADC_CCR's ADCPRE 01: RM0383 11.12.15; 36 MHz at most, DS10314
// Table 65), one regular channel converted when the software says (CR2's SWSTART, the external triggers off: RM0383
// 11.12.3), right aligned, 12 bits, every channel sampled 480 ADC clocks (SMPR's 111, 20 us: the sensor needs 10 us at
// least, DS10314 Table 71), powered up (ADON, then tSTAB, 3 us at most, DS10314 Table 65). The STM32F411's ADC needs no
// calibration (the STM32F103's does). A reading takes 480 + 12 ADC clocks, 20.5 microseconds, with the runtime's
// interrupts masked, so that a handler never starts one in the middle of another; reading DR clears EOC (RM0383
// 11.12.1).

#include "stm32f411_chip.h"

#define FULL_SCALE 4096
#define CHANNELS 10u

// SMPR2's 3 bits of channels 0 to 9, each 111: 480 cycles; SMPR1's of channel 18 (bits 26-24: RM0383 11.12.4, 11.12.5)
#define SAMPLE_480 0x3fffffffu
#define SAMPLE_480_CHANNEL_18 (7u << 24)

// The factory's readings of the sensor (DS10314 Table 72), half-words in the system memory
#define TS_CAL1 (*(volatile unsigned short *)STM32F411_TS_CAL1_ADDRESS)
#define TS_CAL2 (*(volatile unsigned short *)STM32F411_TS_CAL2_ADDRESS)

// The pins of channels 0 to 9.
static const u8 channel_pins[CHANNELS] = {
    STM32F411CE_PIN_PA0, STM32F411CE_PIN_PA1, STM32F411CE_PIN_PA2, STM32F411CE_PIN_PA3, STM32F411CE_PIN_PA4,
    STM32F411CE_PIN_PA5, STM32F411CE_PIN_PA6, STM32F411CE_PIN_PA7, STM32F411CE_PIN_PB0, STM32F411CE_PIN_PB1,
};

static u32 inputs;   // bit n: channel n's pin is an analog input
static u8 powered;   // ADC1 is on

// The channel of an analog pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (pin == channel_pins[channel])
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not an analog input: on the STM32F411CE they are "
        "0-7 (PA0-PA7, IN0-IN7), 16 (PB0, IN8) and 17 (PB1, IN9). (Parameter 'pin')", pin, 0, 0, 0);
}

// Waits a few microseconds (the base's clock: the delays would sleep with the interrupts masked).
static void pause(u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds;
    while (armv7m_microseconds() < end)
    {
    }
}

// ADC1 powered up, once (the runtime's interrupts are masked).
static void power_up(void)
{
    if (powered)
    {
        return;
    }

    stm32_clock_on(&RCC_APB2ENR, RCC_APB2ENR_ADC1EN_MASK);
    ADC_Common_CCR = (ADC_Common_CCR & ~ADC_Common_CCR_ADCPRE_MASK) | ADC_Common_CCR_ADCPRE(STM32F411_ADCPRE_DIV4);
    ADC1_CR1 = 0;  // 12 bits, no scan
    ADC1_CR2 = 0;  // right aligned, single conversions, the external triggers off
    ADC1_SMPR2 = SAMPLE_480;
    ADC1_SMPR1 = SAMPLE_480_CHANNEL_18;
    ADC1_SQR1 = 0; // one conversion in the sequence
    ADC1_CR2 = ADC1_CR2_ADON_MASK;
    pause(3);
    powered = 1;
}

// One conversion of a channel (the runtime's interrupts are masked).
static u32 convert(u32 channel)
{
    ADC1_SQR3 = channel; // SQ1
    ADC1_CR2 |= ADC1_CR2_SWSTART_MASK;
    while ((ADC1_SR & ADC1_SR_EOC_MASK) == 0)
    {
    }

    return ADC1_DR & 0xfffu;
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    u32 mask = armv7m_mask();
    stm32_pull(pin, STM32_PULL_NONE);
    stm32_mode(pin, STM32_MODE_ANALOG);
    power_up();
    inputs |= 1u << channel;
    armv7m_unmask(mask);
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    if ((inputs & (1u << channel)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    u32 mask = armv7m_mask();
    u32 reading = convert(channel);
    armv7m_unmask(mask);
    return (chipsharp_i32)reading;
}

chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 3.3;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// The sensor on (TSVREFE, then its start-up time, 10 us at most: DS10314 Table 71), one conversion of channel 18, and
// the line through the factory's two readings (VBATE off: with both on, the channel reads VBAT, RM0383 11.12.15).
chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    u32 mask = armv7m_mask();
    power_up();
    if ((ADC_Common_CCR & ADC_Common_CCR_TSVREFE_MASK) == 0)
    {
        ADC_Common_CCR = (ADC_Common_CCR & ~ADC_Common_CCR_VBATE_MASK) | ADC_Common_CCR_TSVREFE_MASK;
        pause(10);
    }

    u32 reading = convert(STM32F411_TEMPERATURE_CHANNEL);
    armv7m_unmask(mask);
    chipsharp_i32 cold = TS_CAL1;
    chipsharp_i32 hot = TS_CAL2;
    if (hot > cold)
    {
        return 30.0 + (chipsharp_f64)((chipsharp_i32)reading - cold) * 80.0 / (chipsharp_f64)(hot - cold);
    }

    chipsharp_f64 volts = reading * (3.3 / FULL_SCALE);
    return (volts - 0.76) / 0.0025 + 25.0;
}
