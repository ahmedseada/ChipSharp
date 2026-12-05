// ChipSharp runtime for the STM32F103C8: ChipSharp.Hardware.Adc, ADC1's ten external inputs (DS5319 Table 5): IN0-IN7 on
// PA0-PA7 (pins 0-7), IN8 and IN9 on PB0 and PB1 (16, 17); read in the chip's 12 bits, 0 to 4095 against VDDA (on the
// C8T6, VREF+ is VDDA: DS5319 Table 5, 5.3.18), the Blue Pill's 3.3 V; and its temperature sensor, channel 16. PA5-PA7
// are SPI1's pins too and PA0-PA3 TIM2's PWM: an analog input there takes the pin from them.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (CRL's 0000: its digital input and output off);
//                                     the first powers ADC1 up and calibrates it
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion of the pin's channel
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 3.3, VDDA on the Blue Pill
//   ChipSharp_Runtime_AdcFullScale    4096
//   ChipSharp_Runtime_AdcTemperature  the sensor's reading (channel 16, CR2's TSVREFE on: RM0008 11.10), as degrees
//                                     Celsius by the datasheet's formula, (V25 - VSENSE) / Avg_Slope + 25, its typical
//                                     V25 1.43 V and Avg_Slope 4.3 mV/C (DS5319 Table 50): a chip's own offset may be
//                                     45 degrees off (RM0008 11.10), so it tells changes better than the temperature
//
// As RM0008 11 has it: ADC1's clock PCLK2 / 6, 12 MHz (the start-up's ADCPRE, 14 MHz at most), one regular channel
// converted when the software says (CR2's EXTSEL 111 and EXTTRIG, then SWSTART: RM0008 11.12.3), right aligned, every
// channel sampled 239.5 ADC clocks (SMPR's 111; the sensor needs 17.1 us at least, RM0008 11.10: 20 us); powered up
// (ADON, then tSTAB, 1 us, DS5319 Table 46), then its calibration reset (RSTCAL) and run (CAL: RM0008 11.4). A reading
// takes 239.5 + 12.5 ADC clocks, 21 microseconds, with the runtime's interrupts masked, so that a handler never starts
// one in the middle of another; reading DR clears EOC.

#include "stm32f103_chip.h"

#define FULL_SCALE 4096
#define CHANNELS 10u
#define TEMPERATURE_CHANNEL 16u

// SMPR2's 3 bits of channels 0 to 9, each 111: 239.5 cycles; SMPR1's of channel 16 (bits 20-18)
#define SAMPLE_239_5 0x3fffffffu
#define SAMPLE_239_5_CHANNEL_16 (7u << 18)

// The pins of channels 0 to 9.
static const u8 channel_pins[CHANNELS] = {
    STM32F103C8_ADC12_IN0_PIN, STM32F103C8_ADC12_IN1_PIN, STM32F103C8_ADC12_IN2_PIN, STM32F103C8_ADC12_IN3_PIN,
    STM32F103C8_ADC12_IN4_PIN, STM32F103C8_ADC12_IN5_PIN, STM32F103C8_ADC12_IN6_PIN, STM32F103C8_ADC12_IN7_PIN,
    STM32F103C8_ADC12_IN8_PIN, STM32F103C8_ADC12_IN9_PIN,
};

static u32 inputs;   // bit n: channel n's pin is an analog input
static u8 powered;   // ADC1 is on and calibrated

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

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not an analog input: on the STM32F103C8 they are "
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

// ADC1 powered up and calibrated, once (the runtime's interrupts are masked).
static void power_up(void)
{
    if (powered)
    {
        return;
    }

    RCC_APB2ENR |= RCC_APB2ENR_ADC1EN_MASK;
    ADC1_CR1 = 0;
    ADC1_CR2 = ADC1_CR2_EXTSEL(7u) | ADC1_CR2_EXTTRIG_MASK;
    ADC1_SMPR2 = SAMPLE_239_5;
    ADC1_SMPR1 = SAMPLE_239_5_CHANNEL_16;
    ADC1_SQR1 = 0; // one conversion in the sequence
    ADC1_CR2 |= ADC1_CR2_ADON_MASK;
    pause(2);
    ADC1_CR2 |= ADC1_CR2_RSTCAL_MASK;
    while ((ADC1_CR2 & ADC1_CR2_RSTCAL_MASK) != 0)
    {
    }

    ADC1_CR2 |= ADC1_CR2_CAL_MASK;
    while ((ADC1_CR2 & ADC1_CR2_CAL_MASK) != 0)
    {
    }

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
    stm32_configure(pin, STM32_CFG_ANALOG);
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

// The sensor on (TSVREFE, then its start-up time, 10 us at most: DS5319 Table 50), one conversion of channel 16, and the
// datasheet's formula.
chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    u32 mask = armv7m_mask();
    power_up();
    if ((ADC1_CR2 & ADC1_CR2_TSVREFE_MASK) == 0)
    {
        ADC1_CR2 |= ADC1_CR2_TSVREFE_MASK;
        pause(10);
    }

    u32 reading = convert(TEMPERATURE_CHANNEL);
    armv7m_unmask(mask);
    chipsharp_f64 volts = reading * (3.3 / FULL_SCALE);
    return (1.43 - volts) / 0.0043 + 25.0;
}
