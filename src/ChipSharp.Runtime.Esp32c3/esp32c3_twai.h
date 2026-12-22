// ChipSharp runtime for the Espressif ESP32-C3: its half of the Espressif layer's espressif_twai.c (ChipSharp.Hardware.Can
// on the TWAI controller), which a build writes as espressif_twai_chip.h for a program that uses Can (Esp32c3Runtime.Can);
// espressif_twai.c says what each definition is.
//
// The C3 has one TWAI controller, bus 0, at 0x6002b000 (ESP32-C3 TRM v1.1, chapter 29; soc_caps.h
// SOC_TWAI_CONTROLLER_NUM 1), the S3's: its clock is APB (ESP-IDF's twai_ll.h for the C3: TWAI_LL_SUPPORT_APB_CLK), 40 MHz
// while the CPU runs from the crystal, undivided, as esp32c3_boot.c keeps it; its bus clock and reset are
// SYSTEM_PERIP_CLK_EN0's and SYSTEM_PERIP_RST_EN0's bit 19 (TWAI_CLK_EN, TWAI_RST: the SVD; twai_ll_enable_bus_clock and
// twai_ll_reset_register, reg_can_clk_en and reg_can_rst). Its prescaler is 2 to 16384, even (TWAI_LL_BRP_MAX), its jump
// width at bits 15-14; CLOCK_DIVIDER's CLOCK_OFF is bit 8. Its TX and RX reach any pin through the GPIO matrix:
// TWAI_TX_IDX and TWAI_RX_IDX, both 74 (gpio_sig_map.h); a released input reads the constant 1 (soc/gpio_pins.h
// GPIO_MATRIX_CONST_ONE_INPUT, 0x1E). Its interrupt source, TWAI (25: the SVD's TWAI0, ETS_TWAI_INTR_SOURCE), goes to CPU
// line 23, after the runtime's 16 to 22 (esp32c3_chip.h; the target's "vectors" 32 dispatch it).

#ifndef ESPRESSIF_TWAI_CHIP_H
#define ESPRESSIF_TWAI_CHIP_H

#include "chipsharp_hardware.h"
#include "espressif.h"

#define CAN_CHIP_NAME ESP_CHIP_NAME
#define CAN_BUSES_TEXT "one CAN bus, bus 0 (its TWAI controller)"
#define CAN_BITRATES_TEXT "10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"

#define TWAI_BUSES 1
#define TWAI_BASE(bus) TWAI0_MODE_ADDRESS
#define TWAI_CLOCK_HZ 40000000u
#define TWAI_PRESCALER_MAX 16384u
#define TWAI_SJW_POS 14u
#define TWAI_CLOCK_DIVIDER 0x100u
#define TWAI_PINS_TEXT ESP_PINS_TEXT
#define TWAI_ERRATA_RESET 0
#define TWAI_BUSOFF_FIX 0

#define TWAI_SIGNAL 74u
#define TWAI_CONST_ONE 0x1eu
#define TWAI_SOURCE ESP32C3_IRQ_TWAI0
#define TWAI_LINE 23u
#define TWAI_LINE_NONE 0u
#define TWAI_HANDLER chipsharp_isr_irq23

static inline int twai_tx_pin(chipsharp_i32 pin)
{
    return esp_is_pin(pin);
}

static inline int twai_rx_pin(chipsharp_i32 pin)
{
    return esp_is_pin(pin);
}

static inline unsigned int twai_interrupts_off(void)
{
    return esp_interrupts_off();
}

static inline void twai_interrupts_back(unsigned int state)
{
    esp_interrupts_back(state);
}

// The controller's bus clock on, through a reset (interrupts are off: the registers are the other peripherals' too)
static inline void twai_clock_on(chipsharp_i32 bus)
{
    (void)bus;
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_TWAI_CLK_EN_MASK);
}

static inline void twai_clock_off(chipsharp_i32 bus)
{
    (void)bus;
    SYSTEM_PERIP_RST_EN0 |= SYSTEM_PERIP_RST_EN0_TWAI_RST_MASK;
    SYSTEM_PERIP_CLK_EN0 &= ~SYSTEM_PERIP_CLK_EN0_TWAI_CLK_EN_MASK;
}

// TX driven by the controller (push-pull, GPIO_ENABLE's bit set as ESP-IDF's gpio_matrix_output does), RX read with its
// pull-up on (ESP-IDF's _node_config_io: "pullup to avoid noise if no connection to transceiver"); in loopback the
// controller reads its own TX pin.
static inline void twai_connect(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    (void)bus;
    if (!loopback)
    {
        esp_pad(rx, 1);
    }

    esp_pad(tx, 0);
    esp_open_drain(tx, 0);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, tx) = ESP_GPIO_BIT(tx);
    esp_connect_output(tx, TWAI_SIGNAL);
    esp_connect_input(loopback ? tx : rx, TWAI_SIGNAL);
}

static inline void twai_release(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    (void)bus;
    ESP_IN_SEL(TWAI_SIGNAL) = TWAI_CONST_ONE | ESP_IN_SEL_MATRIX;
    ChipSharp_Runtime_PinInput(tx);
    if (!loopback)
    {
        ChipSharp_Runtime_PinInput(rx);
    }
}

static inline void twai_interrupt(chipsharp_i32 bus, int on)
{
    (void)bus;
    esp_route(TWAI_SOURCE, on ? TWAI_LINE : TWAI_LINE_NONE);
    if (on)
    {
        esp_enable(TWAI_LINE);
    }
}

static inline unsigned long long twai_microseconds(void)
{
    return chipsharp_esp_ticks() / ESP_TICKS_PER_MICROSECOND;
}

#endif
