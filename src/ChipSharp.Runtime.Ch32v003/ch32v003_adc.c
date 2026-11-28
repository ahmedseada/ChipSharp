// ChipSharp runtime for the WCH CH32V003: ChipSharp.Hardware.Adc, ADC1's eight inputs (DS Table 2-2): A0 on PA2 (pin 2),
// A1 PA1 (1), A2 PC4 (20), A3 PD2 (26), A4 PD3 (27), A5 PD5 (29), A6 PD6 (30), A7 PD4 (28); read in the chip's 10 bits,
// 0 to 1023 against VDD, the analog supply (RM 9: no reference pin of its own). PA1 and PA2 are the evaluation board's
// crystal, and PD5 and PD6 USART1's TX and RX, the console: an analog input there takes the pin from it.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (CFGLR's 0000: its digital input and output
//                                     off); the first powers ADC1 up and calibrates it
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion of the pin's channel
//   ChipSharp_Runtime_AdcReference    the volts a reading of 1024 would be: 3.3, VDD as the WCH-LinkE powers the board
//   ChipSharp_Runtime_AdcFullScale    1024
//   ChipSharp_Runtime_AdcTemperature  the CH32V003 has no temperature sensor (ADC1's two inner channels are its 1.2 V
//                                     reference and its calibration voltage, WCH's ADC_Channel_Vrefint and _Vcalint):
//                                     the program stops, saying so
//
// As WCH's ADC examples set it up (EVT/EXAM/ADC): ADC1's clock HCLK / 8, 6 MHz (RCC_CFGR0's ADCPRE 11000, WCH's
// RCC_PCLK2_Div8), one regular channel converted when the software says (CTLR2's EXTSEL 111 and EXTTRIG, then SWSTART),
// right aligned, every channel sampled 241 ADC clocks (SAMPTR2's 111), the calibration voltage half of VDD (CTLR1's
// CALVOL 01, ADC_CALVOL_50PERCENT); powered up (ADON), then its calibration reset (RSTCAL) and run (CAL). A reading takes
// 241 + 11 ADC clocks, 42 microseconds, with interrupts off, so that a handler never starts one in the middle of
// another; reading RDATAR clears EOC.

#include "chipsharp_hardware.h"
#include "ch32v003_chip.h"

#define FULL_SCALE 1024
#define CHANNELS 8u

// ADCPRE 11000: HCLK / 8 (WCH's RCC_PCLK2_Div8, 0x0000C000)
#define ADCPRE_DIV8 0x18u

// SAMPTR2's 3 bits of channels 0 to 7, each 111: 241 cycles
#define SAMPLE_241 0x00ffffffu

// The pins of channels 0 to 7.
static const u8 channel_pins[CHANNELS] = {
    CH32V003_ADC_A0_PIN, CH32V003_ADC_A1_PIN, CH32V003_ADC_A2_PIN, CH32V003_ADC_A3_PIN,
    CH32V003_ADC_A4_PIN, CH32V003_ADC_A5_PIN, CH32V003_ADC_A6_PIN, CH32V003_ADC_A7_PIN,
};

static u8 inputs; // bit n: channel n's pin is an analog input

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

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not an analog input: on the CH32V003 they are 2 "
        "(PA2, A0), 1 (PA1, A1), 20 (PC4, A2), 26 (PD2, A3), 27 (PD3, A4), 29 (PD5, A5), 30 (PD6, A6) and 28 (PD4, A7). "
        "(Parameter 'pin')", pin, 0, 0, 0);
}

// ADC1 powered up and calibrated, once (interrupts are off).
static void power_up(void)
{
    RCC_APB2PCENR |= RCC_APB2PCENR_ADC1EN_MASK;
    RCC_CFGR0 = (RCC_CFGR0 & ~RCC_CFGR0_ADCPRE_MASK) | RCC_CFGR0_ADCPRE(ADCPRE_DIV8);
    ADC1_CTLR1 = ADC1_CTLR1_CALVOL(1u);
    ADC1_CTLR2 = ADC1_CTLR2_EXTSEL(7u) | ADC1_CTLR2_EXTTRIG_MASK;
    ADC1_SAMPTR2 = SAMPLE_241;
    ADC1_RSQR1 = 0; // one conversion in the sequence
    ADC1_CTLR2 |= ADC1_CTLR2_ADON_MASK;
    ADC1_CTLR2 |= ADC1_CTLR2_RSTCAL_MASK;
    while ((ADC1_CTLR2 & ADC1_CTLR2_RSTCAL_MASK) != 0)
    {
    }

    ADC1_CTLR2 |= ADC1_CTLR2_CAL_MASK;
    while ((ADC1_CTLR2 & ADC1_CTLR2_CAL_MASK) != 0)
    {
    }
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    u32 enabled = ch32_interrupts_off();
    ch32_configure(pin, CH32_CFG_ANALOG);
    if (inputs == 0)
    {
        power_up();
    }

    inputs |= (u8)(1u << channel);
    ch32_interrupts_back(enabled);
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    if ((inputs & (1u << channel)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    u32 enabled = ch32_interrupts_off();
    ADC1_RSQR3 = channel; // SQ1
    ADC1_CTLR2 |= ADC1_CTLR2_SWSTART_MASK;
    while ((ADC1_STATR & ADC1_STATR_EOC_MASK) == 0)
    {
    }

    u32 reading = ADC1_RDATAR & 0x3ffu;
    ch32_interrupts_back(enabled);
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

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    chipsharp_hardware_failure("System.PlatformNotSupportedException: The CH32V003 has no temperature sensor: ADC1's "
        "inner channels are its 1.2 V reference and its calibration voltage.", 0, 0, 0, 0);
}
