// ChipSharp runtime for the Espressif ESP32: what the files of its serial ports, buses, analog inputs and PWM outputs share
// (esp32_uart.c, esp32_i2c.c, esp32_spi.c, esp32_adc.c, esp32_pwm.c): a peripheral's clock and reset, how a pin is
// connected to a peripheral's signal through the GPIO matrix or the IO MUX, the AHB addresses of the FIFOs, and a wait in
// microseconds.
//
// The GPIO matrix (TRM v5, chapter 4 IO_MUX and GPIO Matrix, 4.2 and 4.3; ESP-IDF's esp_rom_gpio_connect_out_signal and
// _in_signal, gpio_ll.h). A peripheral's output signal n (soc/esp32 gpio_sig_map.h: U1TXD_OUT_IDX 17, LEDC_HS_SIG_OUT0_IDX
// 71, ...) goes to a pin when the pin's GPIO_FUNCn_OUT_SEL_CFG holds n, with OEN_SEL 0 so that the peripheral says when the
// pin is driven, and the pad's IO MUX function is the GPIO's (function 2 on the ESP32: PIN_FUNC_GPIO); its input signal n
// reads a pin when GPIO_FUNCn_IN_SEL_CFG (one register a signal, 0x3ff44130 + 4 * n) holds the pin and SIG_IN_SEL (bit 7)
// is set, the pad's input on (IO MUX FUN_IE). SIG_IN_SEL clear connects the signal to the pad of its own IO MUX function
// instead (the IO MUX "direct" path, which the SPI buses use on their own pins: esp32_spi.c). An RTC pad (esp32_chip.h's
// table) is the IO MUX's only while its RTCIO MUX_SEL is clear, and its pulls are RTCIO's (ESP32 errata GPIO-3.6), as for
// the plain pins (esp32_runtime.c).
//
// Peripheral clocks. A peripheral's registers work once DPORT_PERIP_CLK_EN has its bit; DPORT_PERIP_RST_EN's bit, set and
// cleared, resets it (TRM v5, 5.3 "Peripheral Clock Gating and Reset"; ESP-IDF's periph_ll_enable_clk_clear_rst and each
// peripheral's *_ll_enable_bus_clock and *_ll_reset_register). The bits are the same in both registers.
//
// FIFOs. A FIFO is written through its AHB address, 0x60000000 + (its DPORT address - 0x3ff40000), not the DPORT one: on
// chip revision 0 consecutive writes of one DPORT address may be lost (ESP32 errata CPU-3.3, whose table names the UARTs'
// FIFOs; ESP-IDF writes the UARTs' and the I2C controllers' FIFOs that way, uart_ll_write_txfifo, i2c_ll_write_txfifo). A
// FIFO is read through its DPORT address ("Software cannot use AHB addresses to read FIFO", the same erratum), with the
// interrupts masked: a read of a UART's FIFO that an interrupt cuts short halts every later access of the APB peripherals
// (CPU-3.21). Every function of these files that reads a FIFO runs in a handler or with the interrupts masked.
//
// None of the buses and outputs polls an interrupt of its own but the serial ports (esp32_uart.c): they wait for their
// peripheral's flags, with a time limit.

#ifndef ESP32_BUS_H
#define ESP32_BUS_H

#include "esp32_chip.h"

// The APB's clock, the crystal's 40 MHz once chipsharp_chip_init has put the CPU on it (esp32_runtime.c): every peripheral
// here counts it (APB_CLK is CPU_CLK on the crystal: TRM v5, 7.2.3)
#define ESP32_APB_HZ 40000000u

// A peripheral register's AHB address, for its FIFO's writes (errata CPU-3.3)
#define ESP32_AHB(dport_address) (0x60000000u + ((uint32_t)(dport_address) - 0x3ff40000u))

// A peripheral input signal's GPIO_FUNCn_IN_SEL_CFG, and its SIG_IN_SEL: the signal comes through the GPIO matrix
#define ESP32_IN_SEL(signal) (*(volatile uint32_t *)(GPIO_FUNC0_IN_SEL_CFG_ADDRESS + 4u * (unsigned int)(signal)))
#define ESP32_IN_SEL_MATRIX GPIO_FUNC0_IN_SEL_CFG_SEL_MASK

// The peripheral's clock on and its registers reset (masks of DPORT_PERIP_CLK_EN, the same bits as DPORT_PERIP_RST_EN's).
// DPORT's registers are the other peripherals' too: changed with the interrupts masked.
static inline void esp32_peripheral_reset(uint32_t mask)
{
    unsigned int ps = esp32_interrupts_off();
    DPORT_PERIP_CLK_EN |= mask;
    DPORT_PERIP_RST_EN |= mask;
    DPORT_PERIP_RST_EN &= ~mask;
    esp32_interrupts_back(ps);
}

// The peripheral's clock on, without a reset (UART0, whose port is the console's too).
static inline void esp32_peripheral_clock(uint32_t mask)
{
    unsigned int ps = esp32_interrupts_off();
    DPORT_PERIP_CLK_EN |= mask;
    esp32_interrupts_back(ps);
}

// The pad given to the IO MUX's function `function` (ESP32_IO_MUX_GPIO for the GPIO matrix), its input on and, with
// pull_up, its pull-up on: an RTC pad's MUX_SEL cleared and its pulls RTCIO's (RUE; RDE off), any other pad's IO MUX's
// FUN_WPU (FUN_WPD off) (errata GPIO-3.6, as esp32_runtime.c's select_gpio). GPIO 34-39 have no pulls.
static inline void esp32_select(const struct esp32_pad *pad, unsigned int function, int pull_up)
{
    if (pad->rtc != 0)
    {
        uint32_t clear = 1u << pad->mux;
        uint32_t set = 0;
        if (pad->pull != 0)
        {
            clear |= 3u << pad->pull;
            set = pull_up ? 1u << pad->pull : 0u;
        }

        ESP32_RTCIO(pad->rtc) = (ESP32_RTCIO(pad->rtc) & ~clear) | set;
    }

    uint32_t mux = ESP32_IO_MUX(pad->iomux)
        & ~(IO_MUX_GPIO0_MCU_SEL_MASK | IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK);
    ESP32_IO_MUX(pad->iomux) = mux | IO_MUX_GPIO0_MCU_SEL(function) | IO_MUX_GPIO0_FUN_IE_MASK
        | (pull_up && pad->rtc == 0 ? IO_MUX_GPIO0_FUN_WPU_MASK : 0u);
}

// The pin drives the peripheral's output signal (OEN_SEL 0: the peripheral's output enable), its GPIO_ENABLE bit set too,
// as ESP-IDF's esp_rom_gpio_connect_out_signal leaves it. The pad must be the GPIO matrix's (esp32_select).
static inline void esp32_connect_output(int pin, unsigned int signal)
{
    ESP32_GPIO_OUT_SEL(pin) = signal;
    ESP32_GPIO_ENABLE_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
}

// The peripheral's input signal reads the pin through the GPIO matrix.
static inline void esp32_connect_input(int pin, unsigned int signal)
{
    ESP32_IN_SEL(signal) = (unsigned int)pin | ESP32_IN_SEL_MATRIX;
}

// The pin's output open-drain (it only pulls low: GPIO_PINn's PAD_DRIVER), or push-pull. GPIO_PINn has the pin event's
// interrupt type too (esp32_interrupts.c): changed with the interrupts masked.
static inline void esp32_open_drain(int pin, int open_drain)
{
    unsigned int ps = esp32_interrupts_off();
    if (open_drain)
    {
        ESP32_GPIO_PIN(pin) |= GPIO_PIN0_PAD_DRIVER_MASK;
    }
    else
    {
        ESP32_GPIO_PIN(pin) &= ~GPIO_PIN0_PAD_DRIVER_MASK;
    }

    esp32_interrupts_back(ps);
}

// True when the pin is one the chip has and can drive (GPIO 34-39 have no output driver).
static inline int esp32_output_pin(chipsharp_i32 pin)
{
    return chipsharp_esp32_pad(pin) != 0 && pin < ESP32_FIRST_INPUT_ONLY;
}

// TIMG0's timer 0, the program's time (esp32_runtime.c), in its ticks: 8 a microsecond.
static inline unsigned long long esp32_ticks(void)
{
    return chipsharp_esp32_count(0);
}

// Waits microseconds, polling the count (a few microseconds: no sleep, so with the interrupts masked too).
static inline void esp32_spin_microseconds(unsigned int microseconds)
{
    unsigned long long until = esp32_ticks() + (unsigned long long)microseconds * ESP32_TICKS_PER_MICROSECOND;
    while (esp32_ticks() < until)
    {
    }
}

#endif
