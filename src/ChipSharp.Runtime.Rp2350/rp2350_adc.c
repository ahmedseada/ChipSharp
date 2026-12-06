// ChipSharp runtime for the Raspberry Pi RP2350: the analog inputs (ChipSharp.Hardware.Adc). rp2040_adc.c at the
// RP2350's addresses, resets and clock dividers.
//
// The RP2350A's ADC has five inputs (datasheet 12.4.2.1, QFN-60): 0 to 3 on GPIO 26 to 29, 4 the temperature sensor
// (the RP2350B's has eight on GPIO 40-47, and the sensor at 8). It converts one at a time, in 96 cycles of clk_adc: 2
// microseconds at 48 MHz, which PLL_USB makes from the crystal (12 MHz * 40 / 5 / 2), as pico-sdk sets it up (12.4.3:
// clk_adc must be 48 MHz); the runtime starts both with the first analog input.
//
//   ChipSharp_Runtime_AdcInput         Adc.Input: a pin of GPIO 26-29 made an analog input (no digital input, no
//                                      output, no pull-up or pull-down, no function: as pico-sdk's adc_gpio_init)
//   ChipSharp_Runtime_AdcRead          Adc.Read and Volts: one conversion of the pin's input, 0 to 4095
//   ChipSharp_Runtime_AdcTemperature   Adc.Temperature: one conversion of the temperature sensor's input, in degrees
//                                      Celsius by the datasheet's formula (12.4.6, the RP2040's): the sensor gives 0.706 V
//                                      at 27 C, 1.721 mV less a degree
//   ChipSharp_Runtime_AdcReference     the voltage that reads as 4096: 3.3 V (ADC_AVDD, the board's 3.3 V supply)
//   ChipSharp_Runtime_AdcFullScale     4096, for Adc.Volts: reading * 3.3 / 4096
//
// A pin that is not an analog input, or one read before Adc.Input, stops the program (chipsharp_hardware_failure) with a
// message that says what to do.

#include "rp2350_chip.h"

#if __has_include("rp2350_usb_console.h")
#define RP2350_USB_CONSOLE 1 // the build's marker of the USB console (Rp2350Runtime adds it for such a board alone)
void rp2350_usb_pll_start(void);
#endif

#define ADC_CS_EN (1u << 0)
#define ADC_CS_TS_EN (1u << 1)
#define ADC_CS_START_ONCE (1u << 2)
#define ADC_CS_READY (1u << 8)
#define ADC_CS_AINSEL_SHIFT 12 // AINSEL is bits 15-12 (the RP2040's, 14-12)
#define ADC_FIRST_PIN 26
#define ADC_PIN_COUNT 4
#define ADC_TEMPERATURE 4u

static u32 adc_started;
static u32 analog_pins; // bit n: GPIO 26 + n is an analog input
static u32 adc_flags;   // ADC_CS_EN, and ADC_CS_TS_EN once the temperature has been read

// PLL_USB at 48 MHz for clk_adc, then the ADC itself (rp2350_runtime.c starts the crystal and PLL_SYS).
static void start_adc(void)
{
    if (adc_started)
    {
        return;
    }

#if defined(RP2350_USB_CONSOLE)
    rp2350_usb_pll_start(); // the USB console's 48 MHz (rp2350_usb.c), which must not go through a reset under it
#else
    rp2350_reset(RESET_PLL_USB);
    REG(PLL_USB_CS) = 1u;          // REFDIV
    REG(PLL_USB_FBDIV_INT) = 40u;  // 12 MHz * 40 = 480 MHz
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while ((REG(PLL_USB_CS) & PLL_LOCK) == 0)
    {
    }

    REG(PLL_USB_PRIM) = PLL_POSTDIVS(5u, 2u); // 480 MHz / 10 = 48 MHz
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_POSTDIVPD;
#endif

    REG(CLOCKS_CLK_ADC_CTRL) = 0; // stopped while its source changes
    REG(CLOCKS_CLK_ADC_DIV) = CLK_DIV_1;
    REG(CLOCKS_CLK_ADC_CTRL) = CLK_ADC_AUXSRC_PLL_USB;
    REG(CLOCKS_CLK_ADC_CTRL) = CLK_ADC_AUXSRC_PLL_USB | CLK_ENABLE;

    rp2350_reset(RESET_ADC);
    adc_flags = ADC_CS_EN;
    REG(ADC_CS) = adc_flags;
    while ((REG(ADC_CS) & ADC_CS_READY) == 0)
    {
    }

    adc_started = 1;
}

// One conversion of input (0-4), with the runtime's interrupts masked for its 2 microseconds: a handler that reads an
// input of its own meanwhile would change the input this one converts.
static chipsharp_i32 convert(u32 input)
{
    u32 mask = armv7m_mask();
    u32 select = adc_flags | (input << ADC_CS_AINSEL_SHIFT);
    REG(ADC_CS) = select;
    REG(ADC_CS) = select | ADC_CS_START_ONCE;
    while ((REG(ADC_CS) & ADC_CS_READY) == 0)
    {
    }

    chipsharp_i32 value = (chipsharp_i32)(REG(ADC_RESULT) & 0xfffu);
    armv7m_unmask(mask);
    return value;
}

static void check_pin(chipsharp_i32 pin)
{
    if (pin < ADC_FIRST_PIN || pin >= ADC_FIRST_PIN + ADC_PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an analog input: on the RP2350A they are "
            "GPIO 26, 27, 28 and 29. (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The pad's digital input off and its output disabled (datasheet 12.4: "always disable the pin's digital functions by
// setting IE low and OD high"; on an RP2350 A2 the input buffer would also hold a pin between the logic levels near
// 2.2 V, erratum RP2350-E9), its pulls off, no function, the isolation off, as pico-sdk's adc_gpio_init leaves it.
void ChipSharp_Runtime_AdcInput(chipsharp_i32 pin)
{
    check_pin(pin);
    start_adc();
    u32 pad = REG(PADS_BANK0_GPIO(pin));
    REG(PADS_BANK0_GPIO(pin)) = (pad & ~(PAD_INPUT_ENABLE | PAD_PULL_UP | PAD_PULL_DOWN)) | PAD_OUTPUT_DISABLE;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_NONE;
    REG(PADS_BANK0_GPIO(pin) + ALIAS_CLEAR) = PAD_ISOLATION;
    analog_pins |= 1u << (pin - ADC_FIRST_PIN);
}

chipsharp_i32 ChipSharp_Runtime_AdcRead(chipsharp_i32 pin)
{
    check_pin(pin);
    if ((analog_pins & (1u << (pin - ADC_FIRST_PIN))) == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not an analog input yet: call "
            "Adc.Input({0}) first.", pin, 0, 0, 0);
    }

    return convert((u32)(pin - ADC_FIRST_PIN));
}

chipsharp_f64 ChipSharp_Runtime_AdcTemperature(void)
{
    start_adc();
    adc_flags |= ADC_CS_TS_EN;
    return 27.0 - ((double)convert(ADC_TEMPERATURE) * 3.3 / 4096.0 - 0.706) / 0.001721;
}

chipsharp_f64 ChipSharp_Runtime_AdcReference(void)
{
    return 3.3;
}

chipsharp_i32 ChipSharp_Runtime_AdcFullScale(void)
{
    return 4096;
}
