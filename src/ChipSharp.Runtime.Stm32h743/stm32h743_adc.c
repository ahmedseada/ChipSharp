// ChipSharp runtime for the STM32H743VI: ChipSharp.Hardware.Adc, ADC1's fourteen external inputs on this package
// (DS12110 Table 9): INP16 and INP17 on PA0 and PA1 (pins 0, 1), INP14, INP15, INP18 and INP19 on PA2-PA5 (2-5), INP3
// and INP7 on PA6 and PA7 (6, 7), INP9 and INP5 on PB0 and PB1 (16, 17), INP10 and INP11 on PC0 and PC1 (32, 33), INP4
// and INP8 on PC4 and PC5 (36, 37); read in the chip's 16 bits, 0 to 65535 against VREF+, the board's 3.3 V; and its
// temperature sensor, ADC3's channel 18 (DS12110 3.18). PA0-PA3 are TIM2's PWM pins too, PA6, PA7, PB0 and PB1 TIM3's:
// an analog input there takes the pin from them. PC2_C and PC3_C (pins 34, 35: ADC3's INP0 and INP1) are not inputs
// here: the start-up joins them to PC2's and PC3's digital functions (SYSCFG_PMCR's analog switches closed), and ADC3
// reads them only with the switches open (DS12110 Table 9, notes 3 and 4). PA0 and PA1 are the pads whose own channels
// are INP16 and INP17; their analog twins PA0_C and PA1_C are not on the LQFP100 (Table 9), so SYSCFG_PMCR's PA0SO and
// PA1SO (their reset value on this package NOT CONFIRMED) change nothing here.
//
// And ChipSharp.Hardware.Dac, on DAC1: the second part of the file, below, here rather than in a file of its own so
// that a program that uses neither links exactly what it did before the DAC came, its ELF's symbol table too, which a
// C file more adds its name to.
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (MODER 11, no pull: its digital input and
//                                     output off); the first powers ADC1 up and calibrates it
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion of the pin's channel
//   ChipSharp_Runtime_AdcReference    the volts a reading of 65536 would be: 3.3, VREF+ on the WeAct board
//   ChipSharp_Runtime_AdcFullScale    65536
//   ChipSharp_Runtime_AdcTemperature  the sensor's reading (ADC3's channel 18, ADC3_COMMON CCR's TSEN on), as degrees
//                                     Celsius by RM0433 25.4.33's formula, from the chip's own calibration: TS_CAL1,
//                                     its reading at 30 C, and TS_CAL2, at 110 C on revision Y and 130 C on revision
//                                     V (DS12110 Tables 83 and 181)
//
// The clock (RM0433's RCC and ADC chapters; ST's HAL for the encodings): the ADCs' kernel clock is per_ck
// (RCC_D3CCIPR.ADCSEL 10, the SVD's ADCSRC), which is the HSI at 64 MHz (RCC_D1CCIPR.CKPERSEL 00, the SVD's CKPERSRC,
// its reset value; the start-up leaves the HSI on), asynchronous to the buses (the common CCR's CKMODE 00) and divided
// by 4 there (CCR.PRESC 0010): 16 MHz for ADC1 (ADC12_COMMON's CCR) and ADC3 (ADC3_COMMON's), written before either ADC
// of the block is on (RM0433 takes CKMODE and PRESC only then: NOT CONFIRMED). The two revisions run it differently.
// Revision Y converts at 16 MHz, within the 20 MHz it takes with BOOST 0 (DS12110 Table 77). Revision V divides the
// clock by 2 inside (ST's HAL, ADC_ConfigureBoostMode: "divider by 2 for Rev.V"; RM0433's own statement of it NOT
// CONFIRMED), so it converts at 8 MHz, which wants BOOST 01, up to 12.5 MHz (DS12110 Table 174; BOOST is two bits
// there, CR's 9-8, where ST's SVD and revision Y have bit 8 alone). So BOOST goes by DBGMCU_IDC's REV_ID, as HAL
// decides it: 0x1003 (revision Y) and below, else revision V. Divided by 4 rather than 2 (32 MHz, BOOST on revision Y):
// a reading is one conversion, which the sampling time below makes long anyway, and 16 MHz runs without the booster on
// revision Y.
//
// Each ADC is powered up once, in HAL_ADC_Init's order: out of deep power-down (CR.DEEPPWD 0: its reset value is 1 in
// RM0433 and 0 in ST's SVD, NOT CONFIRMED, so it is cleared whatever it is), its regulator on (ADVREGEN), then 10 us,
// t_ADCVREG_STUP's most (DS12110 Tables 77 and 174), then BOOST; then calibrated, offset and linearity, single-ended
// (CR's ADCAL with ADCALLIN, ADCALDIF 0: HAL's ADC_CALIB_OFFSET_LINEARITY), 165010 ADC clocks (t_CAL, DS12110 Tables 77
// and 174: 10.3 ms on revision Y, 20.6 ms on revision V), then 4 ADC clocks before ADEN (HAL's
// LL_ADC_DELAY_CALIB_ENABLE_ADC_CYCLES), ADEN, and ADEN again until ADRDY, as HAL's ADC_Enable does (the calibration's
// logic drops an ADEN set too soon after it). CR's ADCAL, JADSTP, ADSTP, JADSTART, ADSTART, ADDIS and ADEN are set-only
// (rs: a 1 written there starts something, a 0 does nothing), so every write of CR is CR as read with those seven bits
// 0 and the one wanted set (HAL's ADC_CR_BITS_PROPERTY_RS), which also keeps the linearity calibration's LINCALRDYW1-6
// as they read, as HAL's MODIFY_REG does (a write there moves a calibration factor to or from CALFACT2: RM0433's CR,
// NOT CONFIRMED).
//
// A reading (HAL's LL for each field): CFGR's RES 000, 16 bits on both revisions (HAL's ADC_RESOLUTION_16B); one
// regular conversion when the software says (EXTEN 00, then ADSTART); the channel preselected (PCSEL: the H743's ADCs
// convert only a channel set there, HAL's LL_ADC_SetChannelPreselection); right aligned in DR (CFGR2's LSHIFT 0; this
// ADC has no ALIGN bit); reading DR clears EOC. Every channel is sampled 387.5 ADC clocks (SMPR's 110): 24.2 us at 16
// MHz, 48.4 us at revision V's 8 MHz. Not 64.5: the temperature sensor needs 9 us at least (t_S_temp, DS12110 Tables 82
// and 180), which 64.5 clocks give on neither revision (4 us at 16 MHz, 8.1 us at 8 MHz); and for a pin the longer time
// is margin: a source of 50 kOhm, the most Table 77 allows, charges the 4 pF sampling capacitor (C_ADC, Tables 77 and
// 174) with a time constant of 0.2 us, to half a count of 16 bits (12 time constants) in 2.4 us, and the pin's and the
// board's own capacitance add to it. A reading takes 387.5 + 8.5 ADC clocks (t_CONV = t_S + 0.5 + N/2 for N bits,
// DS12110 Table 77), about 25 us on revision Y and 50 us on revision V, with the runtime's interrupts masked, so that a
// handler never starts one in the middle of another; and so conversions never overlap, on one ADC or on both, which
// ES0392 2.9.7 says costs accuracy on revision Y. ES0392 2.9.10: with VDDA above 3.3 V only 8 and 10 bits are useful on
// revision Y (the WeAct board's VDDA is 3.3 V).
//
// The first Adc.Input, and the first Adc.Temperature, mask the runtime's interrupts through the calibration's 10-21 ms:
// what comes meanwhile waits for it (bytes USART1 receives meanwhile may overrun it), and the wait reads the clock, so
// that SysTick's rounds (32.8 ms) go on being counted.
//
// The temperature: ADC3 (its own clock, RCC_AHB4ENR.ADC3EN, and its own common block) runs as ADC1 does, from the same
// per_ck / 4, with the sensor on from before its power-up (ADC3_COMMON CCR's TSEN, CMSIS's ADC_CCR_TSEN, which RM0433
// lets software write only while ADC3 is off), then its start-up, 25.2 us at most (t_start_run, DS12110 Tables 82 and
// 180; HAL's LL_ADC_DELAY_TEMPSENSOR_STAB_US waits 26). TS_CAL1 and TS_CAL2 are readings at VDDA = VREF+ = 3.3 V
// (DS12110 Tables 83 and 181) in 16 bits (HAL's note: NOT CONFIRMED by the datasheet), so a reading is scaled by
// VREF+ / 3.3 (1 on the WeAct board) and put in RM0433 25.4.33's formula (HAL's __LL_ADC_CALC_TEMPERATURE):
//
//   T = (TS_CAL2_TEMP - 30) / (TS_CAL2 - TS_CAL1) * (reading - TS_CAL1) + 30
//
// with TS_CAL2_TEMP 110 C on revision Y and 130 C on revision V (HAL's TEMPSENSOR_CAL2_TEMP, by REV_ID as above;
// DS12110 Rev 11's Table 181).

#include "stm32h743_chip.h"

#define FULL_SCALE 65536
#define REFERENCE 3.3 // VREF+, the board's 3.3 V
#define INPUTS 14u
#define TEMPERATURE_CHANNEL 18u

// An ADC's registers from its base: ADC1's and ADC3's are at the same offsets (CMSIS's ADC_TypeDef)
#define ADC1_BASE ADC1_ISR_ADDRESS
#define ADC3_BASE ADC3_ISR_ADDRESS
#define REG(base, offset) (*(volatile u32 *)((base) + (offset)))
#define ISR 0u
#define CR (ADC1_CR_ADDRESS - ADC1_ISR_ADDRESS)
#define CFGR (ADC1_CFGR_ADDRESS - ADC1_ISR_ADDRESS)
#define CFGR2 (ADC1_CFGR2_ADDRESS - ADC1_ISR_ADDRESS)
#define SMPR1 (ADC1_SMPR1_ADDRESS - ADC1_ISR_ADDRESS)
#define SMPR2 (ADC1_SMPR2_ADDRESS - ADC1_ISR_ADDRESS)
#define PCSEL (ADC1_PCSEL_ADDRESS - ADC1_ISR_ADDRESS)
#define SQR1 (ADC1_SQR1_ADDRESS - ADC1_ISR_ADDRESS)
#define DR (ADC1_DR_ADDRESS - ADC1_ISR_ADDRESS)

// CR's set-only bits (rs)
#define CR_RS (ADC1_CR_ADCAL_MASK | ADC1_CR_JADSTP_MASK | ADC1_CR_ADSTP_MASK | ADC1_CR_JADSTART_MASK \
    | ADC1_CR_ADSTART_MASK | ADC1_CR_ADDIS_MASK | ADC1_CR_ADEN_MASK)

// CR.BOOST: bits 9-8 on revision V (DS12110 Table 174: 00 up to 6.25 MHz, 01 12.5, 10 25, 11 50; CMSIS's ADC_CR_BOOST
// 0x300), bit 8 alone on revision Y (1 above 20 MHz, Table 77), the only one ST's SVD has; revision V's 01 for 8 MHz
#define BOOST_FIELD (3u << ADC1_CR_BOOST_POS)
#define BOOST_12_5_MHZ (1u << ADC1_CR_BOOST_POS)

// RCC_D3CCIPR.ADCSEL 10: the ADCs' kernel clock is per_ck (HAL's RCC_ADCCLKSOURCE_CLKP); the common CCR's PRESC 0010:
// that clock / 4 (HAL's ADC_CLOCK_ASYNC_DIV4)
#define ADCSEL_PER_CK 2u
#define PRESC_DIV4 2u

// SMPR1's and SMPR2's 3 bits of channels 0-9 and 10-19, each 110: 387.5 ADC clocks
#define SAMPLE_387_5 0x36db6db6u

// The temperature sensor's calibration, 16-bit readings in the system memory (DS12110 Tables 83 and 181), taken at
// 30 C and at 110 C (revision Y) or 130 C (revision V), with VDDA = VREF+ = 3.3 V
#define TS_CAL1 (*(const volatile u16 *)0x1ff1e820u)
#define TS_CAL2 (*(const volatile u16 *)0x1ff1e840u)
#define TS_CAL1_CELSIUS 30.0
#define TS_CAL2_CELSIUS_Y 110.0
#define TS_CAL2_CELSIUS_V 130.0
#define TS_CAL_VOLTS 3.3

// The pins of the inputs and their channels, in the target's order ("pinFunctions" adc).
static const u8 input_pins[INPUTS] = {
    STM32H743VI_ADC1_INP16_PIN, STM32H743VI_ADC1_INP17_PIN, STM32H743VI_ADC12_INP14_PIN, STM32H743VI_ADC12_INP15_PIN,
    STM32H743VI_ADC12_INP18_PIN, STM32H743VI_ADC12_INP19_PIN, STM32H743VI_ADC12_INP3_PIN, STM32H743VI_ADC12_INP7_PIN,
    STM32H743VI_ADC12_INP9_PIN, STM32H743VI_ADC12_INP5_PIN, STM32H743VI_ADC123_INP10_PIN, STM32H743VI_ADC123_INP11_PIN,
    STM32H743VI_ADC12_INP4_PIN, STM32H743VI_ADC12_INP8_PIN,
};

static const u8 input_channels[INPUTS] = { 16, 17, 14, 15, 18, 19, 3, 7, 9, 5, 10, 11, 4, 8 };

#define ADC1_ON 1u // ADC1 is on and calibrated
#define ADC3_ON 2u // ADC3 is, with the temperature sensor on

static u32 inputs;  // bit n: channel n's pin is an analog input
static u8 powered;  // ADC1_ON, ADC3_ON

// The channel of an analog pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
    for (u32 input = 0; input < INPUTS; input++)
    {
        if (pin == input_pins[input])
        {
            return input_channels[input];
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not an analog input: on the STM32H743VI they are "
        "0-7 (PA0-PA7), 16 (PB0), 17 (PB1), 32 (PC0), 33 (PC1), 36 (PC4) and 37 (PC5). (Parameter 'pin')",
        pin, 0, 0, 0);
}

// Waits at least a few microseconds (the base's clock: the delays would sleep with the interrupts masked).
static void pause(u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds + 1u;
    while (armv7m_microseconds() < end)
    {
    }
}

// CR as it reads, with its set-only bits 0 and those of clear 0, and the bits of set 1.
static void control(u32 base, u32 clear, u32 set)
{
    REG(base, CR) = (REG(base, CR) & ~(CR_RS | clear)) | set;
}

// BOOST for the 16 MHz clock: 0 on revision Y (16 MHz), 01 on revision V (8 MHz inside).
static u32 boost(void)
{
    return STM32_REVISION() <= STM32H743_REV_ID_Y ? 0u : BOOST_12_5_MHZ;
}

// per_ck the ADCs' kernel clock (ADCSEL is ADC1's, ADC2's and ADC3's: each ADC's power-up writes the same), before
// their bus clocks are on.
static void kernel_clock(void)
{
    RCC_D3CCIPR = (RCC_D3CCIPR & ~RCC_D3CCIPR_ADCSRC_MASK) | RCC_D3CCIPR_ADCSRC(ADCSEL_PER_CK);
}

// An ADC, its clock and its common block's set up, powered up, calibrated and enabled, sampling every channel 387.5
// ADC clocks in 16 bits (the runtime's interrupts are masked).
static void power_up(u32 base)
{
    control(base, ADC1_CR_DEEPPWD_MASK, 0);
    control(base, 0, ADC1_CR_ADVREGEN_MASK);
    pause(10);
    control(base, BOOST_FIELD, boost());
    REG(base, CFGR) = ADC1_CFGR_JQDIS_MASK | ADC1_CFGR_OVRMOD_MASK; // 16 bits, single, software start, DR only
    REG(base, CFGR2) = 0;                                          // no oversampling, no shift
    REG(base, SMPR1) = SAMPLE_387_5;
    REG(base, SMPR2) = SAMPLE_387_5;
    REG(base, SQR1) = 0;                                           // one conversion in the sequence
    control(base, ADC1_CR_ADCALDIF_MASK | ADC1_CR_ADCALLIN_MASK, ADC1_CR_ADCAL_MASK | ADC1_CR_ADCALLIN_MASK);
    while ((REG(base, CR) & ADC1_CR_ADCAL_MASK) != 0)
    {
        (void)armv7m_microseconds(); // SysTick's rounds counted while the interrupts are masked
    }

    pause(1); // 4 ADC clocks: 0.5 us at 8 MHz
    REG(base, ISR) = ADC1_ISR_ADRDY_MASK; // rc_w1: cleared
    control(base, 0, ADC1_CR_ADEN_MASK);
    while ((REG(base, ISR) & ADC1_ISR_ADRDY_MASK) == 0)
    {
        if ((REG(base, CR) & ADC1_CR_ADEN_MASK) == 0)
        {
            control(base, 0, ADC1_CR_ADEN_MASK);
        }
    }
}

// ADC1 on, once (the runtime's interrupts are masked): CKMODE 00 (asynchronous), PRESC / 4, DUAL 0 (independent).
static void adc1_on(void)
{
    if ((powered & ADC1_ON) != 0)
    {
        return;
    }

    kernel_clock();
    RCC_AHB1ENR |= RCC_AHB1ENR_ADC12EN_MASK;
    (void)RCC_AHB1ENR; // read back: the clock is on before ADC1's registers are written
    ADC12_Common_CCR = ADC12_Common_CCR_PRESC(PRESC_DIV4);
    power_up(ADC1_BASE);
    powered |= ADC1_ON;
}

// ADC3 on with the temperature sensor, once (the runtime's interrupts are masked): as ADC1, and TSEN.
static void adc3_on(void)
{
    if ((powered & ADC3_ON) != 0)
    {
        return;
    }

    kernel_clock();
    RCC_AHB4ENR |= RCC_AHB4ENR_ADC3EN_MASK;
    (void)RCC_AHB4ENR;
    ADC3_Common_CCR = ADC3_Common_CCR_PRESC(PRESC_DIV4) | ADC3_Common_CCR_TSEN_MASK;
    pause(26); // the sensor's start-up
    power_up(ADC3_BASE);
    powered |= ADC3_ON;
}

// One conversion of a channel (the runtime's interrupts are masked).
static u32 convert(u32 base, u32 channel)
{
    REG(base, PCSEL) = 1u << channel;
    REG(base, SQR1) = ADC1_SQR1_SQ1(channel); // SQ1, L 0
    control(base, 0, ADC1_CR_ADSTART_MASK);
    while ((REG(base, ISR) & ADC1_ISR_EOC_MASK) == 0)
    {
    }

    return REG(base, DR) & 0xffffu;
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    u32 mask = armv7m_mask();
    stm32_mode(pin, STM32_MODE_ANALOG);
    stm32_pull(pin, STM32_PULL_NONE);
    adc1_on();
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
    u32 reading = convert(ADC1_BASE, channel);
    armv7m_unmask(mask);
    return (chipsharp_i32)reading;
}

chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return REFERENCE;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return FULL_SCALE;
}

// ADC3 and the sensor on (once), one conversion of channel 18, and RM0433's formula with the chip's calibration.
chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    u32 mask = armv7m_mask();
    adc3_on();
    u32 reading = convert(ADC3_BASE, TEMPERATURE_CHANNEL);
    armv7m_unmask(mask);
    chipsharp_f64 hot = STM32_REVISION() <= STM32H743_REV_ID_Y ? TS_CAL2_CELSIUS_Y : TS_CAL2_CELSIUS_V;
    chipsharp_f64 cal1 = TS_CAL1;
    chipsharp_f64 cal2 = TS_CAL2;
    chipsharp_f64 data = reading * (REFERENCE / TS_CAL_VOLTS);
    return (hot - TS_CAL1_CELSIUS) / (cal2 - cal1) * (data - cal1) + TS_CAL1_CELSIUS;
}

// ---- Analog outputs: ChipSharp.Hardware.Dac, on DAC1 ----------------------------------------------------------------
//
// DAC1's two 12-bit channels: OUT1 on PA4 (pin 4) and OUT2 on PA5 (pin 5) (DS12110 3.20 and Table 9; both TT pins: 4 V
// at most on them).
//
//   ChipSharp_Runtime_DacOutput   Dac.Output: the pin a DAC output at step 0
//   ChipSharp_Runtime_DacWrite    Dac.Write: the step, 0 to 4095
//   ChipSharp_Runtime_DacVolts    Dac.Volts: the step nearest volts * 4096 / 3.3
//   ChipSharp_Runtime_DacStop     Dac.Stop: step 0 for 10 us, then the channel off and the pin analog, as after reset
//   chipsharp_outputs_off         the program has failed (only in the build of a program that uses Pwm or Dac, whose
//                                 failure stop and fault handlers call it with interrupts off): the PWM outputs low
//                                 (stm32h743_pwm.c), then every DAC output as Stop leaves it
//
// The output is VREF+ * DOR / 4096 (RM0433's DAC chapter, "DAC output voltage"; ST's HAL __HAL_DAC_DIGITAL_SCALE),
// VREF+ the WeAct board's 3.3 V, as the ADC's reference (stm32h743_adc.c). Each channel runs in normal mode with its
// output buffer, on its pin (DAC_MCR's MODEx 000, its reset value, written while the channel is off, the only time the
// DAC takes it), as ST's HAL sets a channel up by default (DAC_OUTPUTBUFFER_ENABLE, DAC_CHIPCONNECT_EXTERNAL): it
// drives a load of 5 kOhm or more (DS12110 Table 79's RL). With the buffer the output follows the steps from 0.2 V to
// VREF+ - 0.2 V (Table 79's VDAC_OUT; how near 0 V and 3.3 V it gets outside that is not given); without it the output
// would go from 0 to VREF+ but through 16 kOhm. The chip's offset trimming is left as it is (DAC_CCR; no calibration:
// ST's HAL_DACEx_SelfCalibrate is not run). No trigger (DAC_CR's TENx 0), no wave, no DMA: a value written to the
// 12-bit right-aligned holding register (DAC_DHR12Rx) reaches the output register (DAC_DORx) one APB1 cycle later, in
// one step.
//
// Output: the bus clock on (RCC_APB1LENR's DAC12EN, read back), the pin analog with no pull (RM0433: the pin "should
// first be configured to analog" before the channel is on), step 0 written while the channel is off, its mode, then
// DAC_CR's ENx; then 10 us, for the channel's start (t_WAKEUP, 7.5 us at most, Table 79), so the pin is at step 0 when
// Output returns. Table 79's note 3: "In buffered mode, the output can overshoot above the final value for low input
// code (starting from the minimum value)": by how much is not given. A new step is one write of DHR12Rx: the channel is
// never off on the way. Stop writes step 0, waits 10 us with the channel still on (t_SETTLING, a full-scale change, is
// 2 us at most, Table 79), then turns the channel off (ENx 0) and leaves the pin analog with no pull, as the chip's
// reset leaves it (not driven, its input off: it reads 0 until Pin.Input).
//
// A pin that is not a DAC pin, a step outside 0-4095, a volts that is not a number, and a pin used before Dac.Output
// stop the program with a message (chipsharp_hardware_failure).

#define DAC_FIRST_PIN STM32H743VI_PIN_PA4 // OUT1; PA5 is OUT2
#define DAC_HIGHEST 4095                  // the highest step: 12 bits
#define DAC_STEPS 4096                    // the steps VREF+ is
#define DAC_REFERENCE 3.3                 // VREF+, the board's 3.3 V
#define DAC_HOLD_US 10u                   // Output's wait for the start, Stop's at step 0

// A channel's half of DAC_CR and DAC_MCR: channel 1's in bits 0-15, channel 2's in 16-31 (the same fields)
#define DAC_HALF(channel) ((channel) == 0 ? 0u : 16u)
#define DAC_CR_HALF 0xffffu

static u8 dac_started;  // the DAC's bus clock is on
static u32 dac_outputs; // bit c: channel c (0 OUT1, 1 OUT2) is an output

static volatile u32 *dac_holding(u32 channel)
{
    return channel == 0 ? &DAC_DHR12R1 : &DAC_DHR12R2;
}

// The channel of a DAC pin, 0 or 1.
static u32 dac_channel_of(chipsharp_i32 pin)
{
    if (pin != DAC_FIRST_PIN && pin != DAC_FIRST_PIN + 1)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not a DAC output: on the STM32H743VI they are "
            "4 (PA4, DAC1_OUT1) and 5 (PA5, DAC1_OUT2). (Parameter 'pin')", pin, 0, 0, 0);
    }

    return (u32)(pin - DAC_FIRST_PIN);
}

// The channel of a DAC output, after checking that Dac.Output made it one.
static u32 dac_output_of(chipsharp_i32 pin)
{
    u32 channel = dac_channel_of(pin);
    if ((dac_outputs & (1u << channel)) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} is not a DAC output yet: call "
            "Dac.Output({0}) first.", pin, 0, 0, 0);
    }

    return channel;
}

// Waits at least a few microseconds (the base's clock).
static void dac_pause(u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds + 1u;
    while (armv7m_microseconds() < end)
    {
    }
}

void ChipSharp_Runtime_DacOutput(chipsharp_i32 pin)
{
    u32 channel = dac_channel_of(pin);
    u32 mask = armv7m_mask();
    if (!dac_started)
    {
        RCC_APB1LENR |= RCC_APB1LENR_DAC12EN_MASK;
        (void)RCC_APB1LENR;
        dac_started = 1;
    }

    if ((dac_outputs & (1u << channel)) != 0)
    {
        *dac_holding(channel) = 0; // an output already: back to 0 V
        armv7m_unmask(mask);
        return;
    }

    u32 half = DAC_HALF(channel);
    DAC_CR &= ~(DAC_CR_HALF << half); // the channel off (as reset leaves it), so its mode can be written
    armv7m_unmask(mask);
    stm32_pull(pin, STM32_PULL_NONE);
    stm32_mode(pin, STM32_MODE_ANALOG);

    mask = armv7m_mask();
    *dac_holding(channel) = 0;
    DAC_MCR &= ~(DAC_MCR_MODE1_MASK << half); // normal mode, the buffer on, the pin's
    DAC_CR |= DAC_CR_EN1_MASK << half;
    dac_outputs |= 1u << channel;
    armv7m_unmask(mask);
    dac_pause(DAC_HOLD_US);
}

void ChipSharp_Runtime_DacWrite(chipsharp_i32 pin, chipsharp_i32 value)
{
    u32 channel = dac_output_of(pin);
    if (value < 0 || value > DAC_HIGHEST)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32H743VI's DAC has no step {0}: its "
            "steps are 0 (0 V) to 4095 (3.3 V). (Parameter 'value')", value, 0, 0, 0);
    }

    *dac_holding(channel) = (u32)value;
}

// The step nearest volts, a half step up: volts * 4096 / 3.3 + 0.5, its whole part, 0 below 0 V and 4095 above the top.
void ChipSharp_Runtime_DacVolts(chipsharp_i32 pin, chipsharp_f64 volts)
{
    u32 channel = dac_output_of(pin);
    if (volts != volts)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A voltage is a number of volts, not NaN. "
            "(Parameter 'volts')", 0, 0, 0, 0);
    }

    double step = volts * DAC_STEPS / DAC_REFERENCE + 0.5;
    *dac_holding(channel) = step <= 0.0 ? 0u : step >= DAC_HIGHEST ? (u32)DAC_HIGHEST : (u32)step;
}

void ChipSharp_Runtime_DacStop(chipsharp_i32 pin)
{
    u32 channel = dac_channel_of(pin);
    if ((dac_outputs & (1u << channel)) != 0)
    {
        *dac_holding(channel) = 0;
        dac_pause(DAC_HOLD_US);
        u32 mask = armv7m_mask();
        DAC_CR &= ~(DAC_CR_HALF << DAC_HALF(channel));
        dac_outputs &= ~(1u << channel);
        armv7m_unmask(mask);
    }

    stm32_pull(pin, STM32_PULL_NONE);
    stm32_mode(pin, STM32_MODE_ANALOG);
}

#if __has_include("chipsharp_outputs_off.h")
void stm32h743_pwm_off(void);

// The program has failed (the failure stop and the fault handlers call this, with interrupts off, in the build of a
// program that uses Pwm or Dac: only it has chipsharp_outputs_off.h): the PWM outputs low first (stm32h743_pwm.c), then
// each DAC output as Stop leaves it: step 0 on both channels at once, held 10 us (the clock is polled with interrupts
// off), then the channels off and their pins analog with no pull. A second call finds nothing left on.
void chipsharp_outputs_off(void)
{
    stm32h743_pwm_off();
    u32 outputs = dac_outputs;
    if (outputs == 0)
    {
        return;
    }

    for (u32 channel = 0; channel < 2u; channel++)
    {
        if ((outputs & (1u << channel)) != 0)
        {
            *dac_holding(channel) = 0;
        }
    }

    dac_pause(DAC_HOLD_US);
    for (u32 channel = 0; channel < 2u; channel++)
    {
        if ((outputs & (1u << channel)) != 0)
        {
            chipsharp_i32 pin = DAC_FIRST_PIN + (chipsharp_i32)channel;
            DAC_CR &= ~(DAC_CR_HALF << DAC_HALF(channel));
            stm32_pull(pin, STM32_PULL_NONE);
            stm32_mode(pin, STM32_MODE_ANALOG);
        }
    }

    dac_outputs = 0;
}
#endif
