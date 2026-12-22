// ChipSharp runtime for the Espressif ESP32: the chip's 320 MHz PLL (the BBPLL) started, for the peripherals whose clock
// comes from it alone: the I2S modules, for audio (esp32_i2s.h) and for a camera (esp32_camera.h). The CPU, the APB and
// every other peripheral stay on the 40 MHz crystal.
//
// PLL_F160M_CLK, 160 MHz whatever the PLL's own speed (ESP32 TRM v5.9, 7.2.4.5; PLL_D2_CLK in ESP-IDF's older names), needs
// the BBPLL, which ESP-IDF's bootloader starts but the ROM, which starts a program flashed at 0x1000 (this runtime's usual
// image), may not. The first bus that needs it brings it up as ESP-IDF v6.1.1's rtc_clk_bbpll_enable and
// rtc_clk_bbpll_configure(40, 320) do (esp_hw_support/port/esp32/rtc_clk.c; esp_hal_clock/esp32/include/hal/clk_tree_ll.h,
// clk_ll_i2c_pu, clk_ll_bbpll_enable and clk_ll_bbpll_set_config for a 40 MHz crystal): the analog I2C bus and the BBPLL
// powered (RTC_CNTL_OPTIONS0's BIAS_I2C_FORCE_PD, BB_I2C_FORCE_PD, BBPLL_FORCE_PD and BBPLL_I2C_FORCE_PD cleared), the
// bus's access to the BBPLL on (ANA_CONFIG_REG 0x6000e044's bit 17 cleared: regi2c_ctrl_ll_i2c_bbpll_enable, soc/esp32
// regi2c_defs.h), then its registers through the ROM's regi2c write (_regi2c_impl_write at 0x400041a4:
// esp_hal_regi2c/esp32/rom.regi2c.ld; block I2C_BBPLL 0x66, host 4: soc/esp32 regi2c_bbpll.h): the calibration's reset
// values (IR_CAL_DELAY 0x18, IR_CAL_EXT_CAP 0x20, OC_ENB_FCAL 0x9a, OC_ENB_VCON 0, BBADC_CAL_7_0 0), then 320 MHz
// (ENDIV5 0x43, BBADC_DSMP 0x84, OC_LREF 0, OC_DIV_7_0 32, OC_DCUR 0xc6), then 160 us for it to lock
// (SOC_DELAY_PLL_ENABLE_WITH_32K, the longer of the two). The core's voltage needs no change: 320 MHz takes
// DIG_DBIAS_80M_160M, which is RTC_CNTL_DBIAS_1V10, the crystal's (esp32_runtime.c). The TRM does not describe the PLL's own
// registers (block 0x66): ESP-IDF's source is where they are from. Not yet tried on a real board, and QEMU has no model of
// it: examples/esp32cam-i2s-probe is the program that shows whether it runs.
//
// The names start with i2s_ and I2S_, and the code is compiled in the I2S buses' object (esp32_pwm.c's: esp32_i2s.h says
// why), because the ESP image carries the SHA-256 of the whole ELF file, whose symbol table has them: with other names, or
// in a file of its own, a program with I2S audio would not have the image it had when this was part of esp32_i2s.h.
#ifndef ESP32_PLL_H
#define ESP32_PLL_H

#include "esp32_bus.h"

// The BBPLL through the analog I2C bus (above)
#define I2S_ANA_CONFIG_REG (*(volatile uint32_t *)0x6000e044u)
#define I2S_ANA_CONFIG_I2C_BBPLL (1u << 17)
typedef void (*i2s_rom_regi2c_write)(unsigned char block, unsigned char host, unsigned char reg, unsigned char data);
#define I2S_ROM_REGI2C_WRITE ((i2s_rom_regi2c_write)0x400041a4u)
#define I2S_I2C_BBPLL 0x66u
#define I2S_I2C_BBPLL_HOST 4u

static unsigned char i2s_pll_started;

// The BBPLL powered and at 320 MHz, so that PLL_F160M_CLK is 160 MHz (above); the caller checks i2s_pll_started first
static void i2s_start_pll(void)
{
    unsigned int ps = esp32_interrupts_off();
    RTC_CNTL_OPTIONS0 &= ~(RTC_CNTL_OPTIONS0_BIAS_I2C_FORCE_PD_MASK | RTC_CNTL_OPTIONS0_BB_I2C_FORCE_PD_MASK
        | RTC_CNTL_OPTIONS0_BBPLL_FORCE_PD_MASK | RTC_CNTL_OPTIONS0_BBPLL_I2C_FORCE_PD_MASK);
    I2S_ANA_CONFIG_REG &= ~I2S_ANA_CONFIG_I2C_BBPLL;
    static const unsigned char writes[][2] =
    {
        { 0, 0x18 },   // I2C_BBPLL_IR_CAL_DELAY
        { 1, 0x20 },   // I2C_BBPLL_IR_CAL_EXT_CAP
        { 4, 0x9a },   // I2C_BBPLL_OC_ENB_FCAL
        { 10, 0x00 },  // I2C_BBPLL_OC_ENB_VCON
        { 12, 0x00 },  // I2C_BBPLL_BBADC_CAL_7_0
        { 11, 0x43 },  // I2C_BBPLL_ENDIV5: 320 MHz
        { 9, 0x84 },   // I2C_BBPLL_BBADC_DSMP: 320 MHz
        { 2, 0x00 },   // I2C_BBPLL_OC_LREF: lref 0, div10_8 0, div_ref 0 (40 MHz crystal)
        { 3, 32 },     // I2C_BBPLL_OC_DIV_7_0
        { 5, 0xc6 },   // I2C_BBPLL_OC_DCUR: bw 3, dcur 6
    };
    for (unsigned int i = 0; i < sizeof writes / sizeof writes[0]; i++)
    {
        I2S_ROM_REGI2C_WRITE(I2S_I2C_BBPLL, I2S_I2C_BBPLL_HOST, writes[i][0], writes[i][1]);
    }

    esp32_interrupts_back(ps);
    esp32_spin_microseconds(160);
    i2s_pll_started = 1;
}

#endif
