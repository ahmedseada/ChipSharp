// ChipSharp runtime for the Espressif ESP32: its half of the Espressif layer's espressif_twai.c (ChipSharp.Hardware.Can on
// the TWAI controller), which a build writes as espressif_twai_chip.h for a program that uses Can (Esp32Runtime.Can);
// espressif_twai.c says what each definition is. The ESP32's runtime is not the layer's, so this maps its helpers
// (esp32_chip.h, esp32_bus.h) to what the layer's file calls.
//
// The ESP32 has one TWAI controller, bus 0, at 0x3ff6b000 (ESP32 TRM v5, chapter 21; soc_caps.h SOC_TWAI_CONTROLLER_NUM
// 1). Its clock is APB (ESP-IDF's twai_ll.h for the ESP32: TWAI_LL_SUPPORT_APB_CLK), the crystal's 40 MHz as the start-up
// leaves it (esp32_bus.h ESP32_APB_HZ); its clock and reset are DPORT_PERIP_CLK_EN's and DPORT_PERIP_RST_EN's bit 19
// (TWAI_CLK_EN, TWAI_RST: the SVD; twai_ll_enable_bus_clock, twai_ll_reset_register). BUS_TIMING_0's BAUD_PRESC is 6 bits
// (bits 5-0) and its jump width bits 7-6 (twai_struct.h for the ESP32), so the prescaler is 2 to 128, even: from revision
// 2 on, INT_ENA's bit 4 (BRP_DIV) would halve the clock first for prescalers up to 256 (twai_ll_set_bus_timing), but the
// runtime does not read the chip's revision, leaves BRP_DIV 0 and takes 128 at most, so 10 kbit/s (a prescaler of 160 or
// more) is not made. CLOCK_DIVIDER is the SJA1000's CDR: CD bits 2-0, CLOCK_OFF bit 3, and CM bit 7, which gives the
// registers their PeliCAN layout (twai_ll_enable_extended_reg_layout; the SVD names the register's bits as the newer
// chips have them, so the value is written as the number here): 0x88, CLKOUT off. TX and RX reach any pin through the
// GPIO matrix, TX a pin that can drive (GPIO 0-19, 21-23, 25-27, 32, 33), RX any (GPIO 34-39 too): the output signal
// TWAI_TX_IDX 123 and the input signal TWAI_RX_IDX 94 (gpio_sig_map.h); a released input reads the constant 1
// (soc/gpio_pins.h GPIO_MATRIX_CONST_ONE_INPUT, 0x38). Its interrupt source, TWAI (45: the SVD's TWAI0,
// ETS_TWAI_INTR_SOURCE), goes to the PRO CPU's level-1 interrupt 17, which the runtime leaves free (esp32_chip.h). The
// ESP32's errata workarounds are on (TWAI_ERRATA_RESET, TWAI_BUSOFF_FIX: espressif_twai.c).

#ifndef ESPRESSIF_TWAI_CHIP_H
#define ESPRESSIF_TWAI_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32_bus.h"

#define CAN_CHIP_NAME "ESP32"
#define CAN_BUSES_TEXT "one CAN bus, bus 0 (its TWAI controller)"
#define CAN_BITRATES_TEXT "20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"

#define TWAI_BUSES 1
#define TWAI_BASE(bus) TWAI0_MODE_ADDRESS
#define TWAI_CLOCK_HZ ESP32_APB_HZ
#define TWAI_PRESCALER_MAX 128u
#define TWAI_SJW_POS 6u
#define TWAI_CLOCK_DIVIDER 0x88u
#define TWAI_PINS_TEXT "GPIO 0-19, 21-23, 25-27, 32 and 33"
#define TWAI_ERRATA_RESET 1
#define TWAI_BUSOFF_FIX 1

#define TWAI_SIGNAL_TX 123u
#define TWAI_SIGNAL_RX 94u
#define TWAI_CONST_ONE 0x38u
#define TWAI_SOURCE ESP32_IRQ_TWAI0
#define TWAI_LINE 17u
#define TWAI_HANDLER chipsharp_isr_irq17

static inline int twai_tx_pin(chipsharp_i32 pin)
{
    return esp32_output_pin(pin);
}

static inline int twai_rx_pin(chipsharp_i32 pin)
{
    return chipsharp_esp32_pad(pin) != 0;
}

static inline unsigned int twai_interrupts_off(void)
{
    return esp32_interrupts_off();
}

static inline void twai_interrupts_back(unsigned int state)
{
    esp32_interrupts_back(state);
}

// The controller's clock on, through a reset
static inline void twai_clock_on(chipsharp_i32 bus)
{
    (void)bus;
    esp32_peripheral_reset(DPORT_PERIP_CLK_EN_TWAI_CLK_EN_MASK);
}

// Held in reset, its clock off (interrupts are off: DPORT's registers are the other peripherals' too)
static inline void twai_clock_off(chipsharp_i32 bus)
{
    (void)bus;
    DPORT_PERIP_RST_EN |= DPORT_PERIP_RST_EN_TWAI_RST_MASK;
    DPORT_PERIP_CLK_EN &= ~DPORT_PERIP_CLK_EN_TWAI_CLK_EN_MASK;
}

// TX driven by the controller (push-pull; esp32_connect_output sets GPIO_ENABLE's bit too), RX read with its pull-up on
// (none on GPIO 34-39; ESP-IDF's _node_config_io pulls RX up); in loopback the controller reads its own TX pin.
static inline void twai_connect(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    (void)bus;
    if (!loopback)
    {
        esp32_select(chipsharp_esp32_pad(rx), ESP32_IO_MUX_GPIO, 1);
    }

    esp32_select(chipsharp_esp32_pad(tx), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(tx, 0);
    esp32_connect_output(tx, TWAI_SIGNAL_TX);
    esp32_connect_input(loopback ? tx : rx, TWAI_SIGNAL_RX);
}

// The pins plain inputs again, as Pin.Input leaves them (TX's matrix output the simple GPIO output first, as esp32_uart.c
// releases a port's TX), the receive signal the constant 1
static inline void twai_release(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    (void)bus;
    ESP32_IN_SEL(TWAI_SIGNAL_RX) = TWAI_CONST_ONE | ESP32_IN_SEL_MATRIX;
    ESP32_GPIO_OUT_SEL(tx) = ESP32_SIMPLE_GPIO_OUTPUT;
    ChipSharp_Runtime_PinInput(tx);
    if (!loopback)
    {
        ChipSharp_Runtime_PinInput(rx);
    }
}

static inline void twai_interrupt(chipsharp_i32 bus, int on)
{
    (void)bus;
    esp32_route(TWAI_SOURCE, on ? TWAI_LINE : ESP32_CPU_NONE);
    esp32_cpu_interrupt(TWAI_LINE, on);
}

static inline unsigned long long twai_microseconds(void)
{
    return esp32_ticks() / ESP32_TICKS_PER_MICROSECOND;
}

#endif
