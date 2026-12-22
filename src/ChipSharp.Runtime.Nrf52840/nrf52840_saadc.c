// ChipSharp runtime for the nRF52840: ChipSharp.Hardware.Adc, the SAADC's eight analog inputs (PS "SAADC", "Pin
// assignments"): AIN0-AIN3 on P0.02-P0.05 (pins 2-5), AIN4-AIN7 on P0.28-P0.31 (28-31); read in 12 bits, 0 to 4095
// against VDD (the nRF52840 SuperMini's 3.3 V); and the TEMP peripheral, the die's temperature (PS "TEMP").
//
//   ChipSharp_Runtime_AdcInput        Adc.Input: the pin an analog input (PIN_CNF: an input, its buffer disconnected,
//                                     no pull); the first enables the SAADC and calibrates its offset (CALIBRATEOFFSET)
//   ChipSharp_Runtime_AdcRead         Adc.Read: one conversion of the pin's input
//   ChipSharp_Runtime_AdcReference    the volts a reading of 4096 would be: 3.3, VDD on the SuperMini
//   ChipSharp_Runtime_AdcFullScale    4096
//   ChipSharp_Runtime_AdcTemperature  TEMP's measurement (START, then DATARDY), in its steps of 0.25 degrees Celsius;
//                                     FICR's calibration was loaded into TEMP at start-up (anomaly 66's workaround,
//                                     nrf52840_runtime.c). In a program that uses Ble (its build has nrf52840_ble.h),
//                                     once the SoftDevice is enabled, TEMP is its own (S140 SoftDevice Specification,
//                                     "Hardware peripherals": restricted): the measurement is sd_temp_get's then, in the
//                                     same steps (nrf52840_ble_temperature, nrf52840_ble.c). Bluetooth LE step 5
//
// One channel, CH[0], single-ended (MODE SE: the negative input is GND), its positive input the pin's AIN (PSELP), gain
// 1/4 against VDD/4 (GAIN 1/4, REFSEL VDD1_4: the input range is 0 to VDD), 10 us to sample (TACQ, enough for a source
// of up to 100 kohm: PS "SAADC"), RESOLUTION 12 bits, no oversampling; the result through EasyDMA into a 16-bit word in
// RAM (RESULT.PTR, MAXCNT 1): START, STARTED, SAMPLE, END, then STOP and STOPPED. A reading takes some 12 microseconds,
// with the runtime's interrupts masked, so that a handler never starts one in the middle of another. A single-ended
// reading can come out a little below 0 near 0 V (the offset's noise): it is 0 then.

#include "nrf52840_chip.h"

#if __has_include("nrf52840_ble.h")
// a program that uses Ble: TEMP through the SoftDevice once it is enabled
#include "nrf52840_ble.h"
#endif

#define FULL_SCALE 4096
#define CHANNELS 8u

// The pins of AIN0 to AIN7.
static const u8 channel_pins[CHANNELS] = {
    NRF52840_AIN0_PIN, NRF52840_AIN1_PIN, NRF52840_AIN2_PIN, NRF52840_AIN3_PIN,
    NRF52840_AIN4_PIN, NRF52840_AIN5_PIN, NRF52840_AIN6_PIN, NRF52840_AIN7_PIN,
};

static u32 inputs;          // bit n: AINn's pin is an analog input
static u8 enabled;          // the SAADC is on and calibrated
static volatile short result; // EasyDMA's word

// The AIN of an analog pin, else a failure.
static u32 channel_of(chipsharp_i32 pin)
{
    for (u32 channel = 0; channel < CHANNELS; channel++)
    {
        if (pin == channel_pins[channel])
        {
            return channel;
        }
    }

    chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not an analog input: on the nRF52840 they are 2-5 "
        "(P0.02-P0.05, AIN0-AIN3) and 28-31 (P0.28-P0.31, AIN4-AIN7). (Parameter 'pin')", pin, 0, 0, 0);
}

// Waits for an event of the SAADC, then clears it.
static void wait_for(volatile u32 *event)
{
    while (*event == 0)
    {
    }

    NRF_CLEAR(*event);
}

// The SAADC on, set up and its offset calibrated, once (the runtime's interrupts are masked).
static void enable(void)
{
    if (enabled)
    {
        return;
    }

    SAADC_INTENCLR = 0xffffffffu; // polled: no interrupt
    SAADC_RESOLUTION = SAADC_RESOLUTION_VAL__12bit;
    SAADC_OVERSAMPLE = 0;
    SAADC_SAMPLERATE = 0;         // each sample when the SAMPLE task says
    SAADC_CH0_PSELN = SAADC_CH0_PSELP_PSELP_NC;
    SAADC_CH0_CONFIG = SAADC_CH0_CONFIG_RESP_Bypass | SAADC_CH0_CONFIG_RESN_Bypass | SAADC_CH0_CONFIG_GAIN_Gain1_4
        | SAADC_CH0_CONFIG_REFSEL_VDD1_4 | SAADC_CH0_CONFIG_TACQ__10us | SAADC_CH0_CONFIG_MODE_SE
        | SAADC_CH0_CONFIG_BURST_Disabled;
    SAADC_ENABLE = SAADC_ENABLE_ENABLE_Enabled;
    NRF_CLEAR(SAADC_EVENTS_CALIBRATEDONE);
    NRF_TRIGGER(SAADC_TASKS_CALIBRATEOFFSET);
    wait_for(&SAADC_EVENTS_CALIBRATEDONE);
    enabled = 1;
}

// One conversion of AIN channel (the runtime's interrupts are masked).
static u32 convert(u32 channel)
{
    SAADC_CH0_PSELP = channel + 1u; // AnalogInput0 is 1
    SAADC_RESULT_PTR = (u32)(__UINTPTR_TYPE__)&result;
    SAADC_RESULT_MAXCNT = 1;
    NRF_CLEAR(SAADC_EVENTS_STARTED);
    NRF_CLEAR(SAADC_EVENTS_END);
    NRF_CLEAR(SAADC_EVENTS_STOPPED);
    NRF_TRIGGER(SAADC_TASKS_START);
    wait_for(&SAADC_EVENTS_STARTED);
    NRF_TRIGGER(SAADC_TASKS_SAMPLE);
    wait_for(&SAADC_EVENTS_END);
    NRF_TRIGGER(SAADC_TASKS_STOP);
    wait_for(&SAADC_EVENTS_STOPPED);
    short value = result;
    return value < 0 ? 0u : value > FULL_SCALE - 1 ? (u32)(FULL_SCALE - 1) : (u32)value;
}

void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    u32 channel = channel_of(pin);
    u32 mask = armv7m_mask();
    nrf_configure(pin, NRF_CNF_INPUT | NRF_CNF_DISCONNECT);
    enable();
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

// TEMP: START, DATARDY, the TEMP register (a signed count of 0.25 C), STOP.
chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
#if defined(NRF52840_BLE)
    __INT32_TYPE__ measured;
    if (nrf52840_ble_temperature(&measured))
    {
        return measured * 0.25;
    }
#endif
    u32 mask = armv7m_mask();
    TEMP_INTENCLR = 0xffffffffu;
    NRF_CLEAR(TEMP_EVENTS_DATARDY);
    NRF_TRIGGER(TEMP_TASKS_START);
    while (TEMP_EVENTS_DATARDY == 0)
    {
    }

    NRF_CLEAR(TEMP_EVENTS_DATARDY);
    int quarters = (int)TEMP_TEMP;
    NRF_TRIGGER(TEMP_TASKS_STOP);
    armv7m_unmask(mask);
    return quarters * 0.25;
}
