// ChipSharp runtime for the Espressif ESP32-C6: its half of the Espressif layer's espressif_twai.c (ChipSharp.Hardware.Can
// on the TWAI controllers), which a build writes as espressif_twai_chip.h for a program that uses Can (Esp32c6Runtime.Can);
// espressif_twai.c says what each definition is.
//
// The C6 has two TWAI controllers, buses 0 and 1, TWAI0 at 0x6000b000 and TWAI1 at 0x6000d000 (ESP32-C6 TRM v1.1, chapter
// 31; soc_caps.h SOC_TWAI_CONTROLLER_NUM 2), the S3's controller. Each has its own clocks in PCR: PCR_TWAIn_CONF's CLK_EN
// (bit 0, the bus clock) and RST_EN (bit 1: 1 holds it in reset, as ESP-IDF's twai_ll_reset_register sets it and clears
// it), PCR_TWAIn_FUNC_CLK_CONF's FUNC_CLK_EN (bit 22) and FUNC_CLK_SEL (bit 20: 0 the crystal, the reset value, which this
// keeps), TWAI1's registers 8 bytes after TWAI0's (the SVD; twai_ll_enable_bus_clock, twai_ll_enable_clock,
// twai_ll_set_clock_source). The function clock is the 40 MHz crystal, whatever the CPU runs at. The prescaler is 2 to
// 32768, even (TWAI_LL_BRP_MAX), the jump width at bits 15-14; CLOCK_DIVIDER's CLOCK_OFF is bit 8. TX and RX reach any pin
// through the GPIO matrix: TWAI0's signal 73, TWAI1's 77, each the output and the input (gpio_sig_map.h TWAI0_TX_IDX,
// TWAI0_RX_IDX, TWAI1_TX_IDX, TWAI1_RX_IDX); a released input reads the constant 1 (soc/gpio_pins.h
// GPIO_MATRIX_CONST_ONE_INPUT, 0x38). The interrupt sources TWAI0 (46) and TWAI1 (47) both go to CPU line 23, after the
// runtime's 16 to 21 (esp32c6_chip.h; the target's "vectors" 32 dispatch it), whose handler serves both.

#ifndef ESPRESSIF_TWAI_CHIP_H
#define ESPRESSIF_TWAI_CHIP_H

#include "chipsharp_hardware.h"
#include "espressif.h"

#define CAN_CHIP_NAME ESP_CHIP_NAME
#define CAN_BUSES_TEXT "two CAN buses, bus 0 (TWAI0) and bus 1 (TWAI1)"
#define CAN_BITRATES_TEXT "10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"

#define TWAI_BUSES 2
#define TWAI_BASE(bus) ((bus) == 0 ? TWAI0_MODE_ADDRESS : TWAI1_MODE_ADDRESS)
#define TWAI_CLOCK_HZ 40000000u
#define TWAI_PRESCALER_MAX 32768u
#define TWAI_SJW_POS 14u
#define TWAI_CLOCK_DIVIDER 0x100u
#define TWAI_PINS_TEXT ESP_PINS_TEXT
#define TWAI_ERRATA_RESET 0
#define TWAI_BUSOFF_FIX 0

#define TWAI_SIGNAL(bus) ((bus) == 0 ? 73u : 77u)
#define TWAI_CONST_ONE 0x38u
#define TWAI_SOURCE(bus) ((bus) == 0 ? ESP32C6_IRQ_TWAI0 : ESP32C6_IRQ_TWAI1)
#define TWAI_LINE 23u
#define TWAI_LINE_NONE 0u
#define TWAI_HANDLER chipsharp_isr_irq23

// A controller's two PCR registers: TWAI1's 8 bytes after TWAI0's
#define TWAI_PCR_CONF(bus) (*(volatile uint32_t *)(PCR_TWAI0_CONF_ADDRESS + 8u * (unsigned int)(bus)))
#define TWAI_PCR_FUNC_CLK(bus) (*(volatile uint32_t *)(PCR_TWAI0_FUNC_CLK_CONF_ADDRESS + 8u * (unsigned int)(bus)))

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
    TWAI_PCR_CONF(bus) |= PCR_TWAI0_CONF_TWAI0_CLK_EN_MASK;
    TWAI_PCR_CONF(bus) |= PCR_TWAI0_CONF_TWAI0_RST_EN_MASK;
    TWAI_PCR_CONF(bus) &= ~PCR_TWAI0_CONF_TWAI0_RST_EN_MASK;
    TWAI_PCR_FUNC_CLK(bus) = (TWAI_PCR_FUNC_CLK(bus) & ~PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_SEL_MASK)
        | PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_EN_MASK;
}

static inline void twai_clock_off(chipsharp_i32 bus)
{
    TWAI_PCR_FUNC_CLK(bus) &= ~PCR_TWAI0_FUNC_CLK_CONF_TWAI0_FUNC_CLK_EN_MASK;
    TWAI_PCR_CONF(bus) |= PCR_TWAI0_CONF_TWAI0_RST_EN_MASK;
    TWAI_PCR_CONF(bus) &= ~PCR_TWAI0_CONF_TWAI0_CLK_EN_MASK;
}

// TX driven by the controller (push-pull, GPIO_ENABLE's bit set as ESP-IDF's gpio_matrix_output does), RX read with its
// pull-up on (ESP-IDF's _node_config_io: "pullup to avoid noise if no connection to transceiver"); in loopback the
// controller reads its own TX pin.
static inline void twai_connect(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    if (!loopback)
    {
        esp_pad(rx, 1);
    }

    esp_pad(tx, 0);
    esp_open_drain(tx, 0);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, tx) = ESP_GPIO_BIT(tx);
    esp_connect_output(tx, TWAI_SIGNAL(bus));
    esp_connect_input(loopback ? tx : rx, TWAI_SIGNAL(bus));
}

static inline void twai_release(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    ESP_IN_SEL(TWAI_SIGNAL(bus)) = TWAI_CONST_ONE | ESP_IN_SEL_MATRIX;
    ChipSharp_Runtime_PinInput(tx);
    if (!loopback)
    {
        ChipSharp_Runtime_PinInput(rx);
    }
}

static inline void twai_interrupt(chipsharp_i32 bus, int on)
{
    esp_route(TWAI_SOURCE(bus), on ? TWAI_LINE : TWAI_LINE_NONE);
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
