// ChipSharp runtime for the Espressif ESP32-C5: what the files of its buses and analog parts share (esp32c5_i2c.c,
// esp32c5_spi.c, esp32c5_adc.c, esp32c5_pwm.c): the crystal's speed. How a pin is connected to a peripheral's signal
// through the GPIO matrix is the shared Espressif layer's (espressif.h: esp_pad, esp_connect_output, esp_connect_input,
// esp_open_drain; the same GPIO matrix as the ESP32-S3's). None of the buses and outputs of this runtime uses an
// interrupt of its own: they poll.

#ifndef ESP32C5_BUS_H
#define ESP32C5_BUS_H

#include "esp32c5_chip.h"
#include "espressif.h"

// The crystal's speed in hertz: PCR_SYSCLK_CONF's CLK_XTAL_FREQ, in MHz (48 on the devkit; 40 on a board with the other
// crystal the chip takes). The clock sources of I2C, SPI, LEDC and the ADC are the crystal, so a bus's speed does not
// depend on the CPU's clock or the PLL.
static inline unsigned int c5_xtal_hz(void)
{
    unsigned int mhz = (PCR_SYSCLK_CONF & PCR_SYSCLK_CONF_CLK_XTAL_FREQ_MASK) >> PCR_SYSCLK_CONF_CLK_XTAL_FREQ_POS;
    return (mhz == 40u ? 40u : 48u) * 1000000u;
}

#endif
