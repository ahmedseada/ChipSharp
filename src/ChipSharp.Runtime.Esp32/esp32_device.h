// ChipSharp runtime for the Espressif ESP32: what espressif_spi_peripheral.c needs of this chip (espressif_spi_peripheral.h
// lists it): SPI2 (HSPI) and SPI3 (VSPI) as peripherals. Only a program that uses SpiPeripheral has this file. Sections are
// of the ESP32 Technical Reference Manual, version 5.9.
//
// The controller sends from and receives into its 16 data registers, W0 to W15, 64 bytes, in full duplex (20.3.1): a byte
// that comes takes the place of the one that went out. It needs to be started for each transfer (CMD's USR, which "will be
// cleared once the operation is done"), so what comes after a transfer and before the next start changes nothing: the bytes
// of the transfer before are safe until this file takes them.
//
// Not its DMA, though it has one: "a Host should write lengths that are multiples of 4 bytes. The data with inappropriate
// lengths will be discarded" (ESP-IDF v6.1.1, api-reference/peripherals/spi_slave, "Restrictions and Known Issues"), and in
// modes 0 and 2 it sends half a clock early (table 20.4-2, and the same page). A transfer of 5 bytes must arrive here. So a
// transfer is 64 bytes at the most: with the lengths set to that (SLV_RDBUF_DLEN, SLV_WRBUF_DLEN), the ones after them do
// not come into the registers, whose addresses would start over (20.3.4).
//
// The clock: "if signals pass through GPIO matrix, the SPI slave clock frequency is up to fapb/12" (20.4.2), 3.3 MHz at the
// 40 MHz of this runtime's APB. All four lines go through the matrix, on any pin: the clock and the data "should be routed
// to the SPI controller via the same path".
//
// It drives its TX all the time, selected or not ("still outputs the level 0/1 on the MISO pin even when the CS line is not
// asserted": the same page), so it must be the only device on the bus's MISO. While the select is cut the pin is a plain
// output, high.
//
// The select's interrupts are level ones, as every pin's of this chip: an edge interrupt can be lost when another pin's
// status is cleared (errata v3.1, GPIO-3.14). So its interrupt is the level it is not at, turned round each time it comes
// (as esp32_interrupts.c does it): low at the start of a transfer, high at its end.

#ifndef ESP32_DEVICE_H
#define ESP32_DEVICE_H

#include "esp32_chip.h"
#include "esp32_bus.h"
#include "espressif_spi_peripheral.h"

#define SPI_CHIP "ESP32"
#define SPI_PINS_TEXT "GPIO 0-19, 21-23, 25-27, 32 or 33"
#define SPI_RX_PINS_TEXT "GPIO 0-19, 21-23, 25-27 or 32-39"
#define SPI_MOST 64u

// The core's interrupt of the source GPIO_NMI (23): level 1, level-triggered (table 8.3-2). 17 is the TWAI's (esp32_twai.h)
#define LINE_SPI_PERIPHERAL 8u
#define SPI_PERIPHERAL_HANDLER chipsharp_isr_irq8

// GPIO_PINn's INT_ENA, bit 3 of it: "PRO CPU non-maskable interrupt enable" (register 6.30), and INT_TYPE's levels
#define NMI_ENABLE 8u
#define LOW_LEVEL 4u
#define HIGH_LEVEL 5u
#define GPIO_NMI_PENDING(bank) (*(volatile uint32_t *)(GPIO_PCPU_NMI_INT_ADDRESS + 0x14u * (bank)))

#define CONSTANT_ONE 0x38u // GPIO_FUNCn_IN_SEL_CFG's input that is always 1 (register 6.31)

// A bus's registers, from its base (SPI2's and SPI3's have the same layout)
#define SPI(bus, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(((bus) == 0 ? SPI2_CMD_ADDRESS : SPI3_CMD_ADDRESS) \
    + ((reg##_ADDRESS) - SPI2_CMD_ADDRESS)))
#define SPI_DATA(bus, word) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(((bus) == 0 ? SPI2_W0_ADDRESS : SPI3_W0_ADDRESS) \
    + 4u * (word)))

#define SLAVE_ON (SPI2_SLAVE_MODE_MASK | SPI2_SLAVE_SLV_WR_RD_BUF_EN_MASK) // no interrupt of its own, TRANS_DONE clear

// The GPIO matrix's signals (ESP-IDF v6.1.1, soc/esp32 gpio_sig_map.h): HSPICLK_IN 8, HSPIQ_OUT 9, HSPID_IN 10,
// HSPICS0_IN 11; VSPICLK_IN 63, VSPIQ_OUT 64, VSPID_IN 65, VSPICS0_IN 68
static const u8 sck_signal[SPI_BUSES] = { 8, 63 };
static const u8 tx_signal[SPI_BUSES] = { 9, 64 };
static const u8 rx_signal[SPI_BUSES] = { 10, 65 };
static const u8 select_signal[SPI_BUSES] = { 11, 68 };

static inline unsigned int device_interrupts_off(void)
{
    return esp32_interrupts_off();
}

static inline void device_interrupts_back(unsigned int before)
{
    esp32_interrupts_back(before);
}

static inline int device_drives(int pin)
{
    return esp32_output_pin(pin);
}

static inline int device_reads(int pin)
{
    return chipsharp_esp32_pad(pin) != 0;
}

static inline void device_check_buffer(const u8 *buffer)
{
    (void)buffer; // copied by the core: any memory will do
}

// The mode's clock edges and delays: table 20.4-2, "SPI Slave", its non-DMA columns for modes 0 and 2.
static inline void device_start(int bus, int mode)
{
    esp32_peripheral_reset(bus == 0 ? DPORT_PERIP_CLK_EN_SPI2_CLK_EN_MASK : DPORT_PERIP_CLK_EN_SPI3_CLK_EN_MASK);
    SPI(bus, SPI2_SLAVE) = SLAVE_ON;
    SPI(bus, SPI2_CLOCK) = 0; // "In slave mode ... should all be 0" (20.4)
    SPI(bus, SPI2_CTRL) = 0;  // the most significant bit first
    SPI(bus, SPI2_CTRL2) = mode == 0 ? SPI2_CTRL2_MOSI_DELAY_MODE(2) | SPI2_CTRL2_MOSI_DELAY_NUM(2)
        : mode == 1 ? SPI2_CTRL2_MISO_DELAY_MODE(2)
        : mode == 2 ? SPI2_CTRL2_MOSI_DELAY_MODE(1) | SPI2_CTRL2_MOSI_DELAY_NUM(2)
        : SPI2_CTRL2_MISO_DELAY_MODE(1);
    SPI(bus, SPI2_PIN) = SPI2_PIN_CS1_DIS_MASK | SPI2_PIN_CS2_DIS_MASK | (mode < 2 ? SPI2_PIN_CK_IDLE_EDGE_MASK : 0u);
    SPI(bus, SPI2_USER) = SPI2_USER_DOUTDIN_MASK | SPI2_USER_USR_MOSI_MASK | SPI2_USER_USR_MISO_MASK
        | (mode == 1 || mode == 2 ? SPI2_USER_CK_I_EDGE_MASK : 0u);
    SPI(bus, SPI2_SLV_RDBUF_DLEN) = SPI_MOST * 8u - 1u;
    SPI(bus, SPI2_SLV_WRBUF_DLEN) = SPI_MOST * 8u - 1u;
}

static inline void device_cut(int bus, const struct spi_peripheral *peripheral)
{
    ESP32_GPIO_OUT_SEL(peripheral->tx) = ESP32_SIMPLE_GPIO_OUTPUT;
    ESP32_IN_SEL(select_signal[bus]) = CONSTANT_ONE | ESP32_IN_SEL_MATRIX;
}

static inline void device_join(int bus, const struct spi_peripheral *peripheral)
{
    esp32_connect_input(peripheral->select, select_signal[bus]);
}

static inline void device_talk(int bus, const struct spi_peripheral *peripheral)
{
    ESP32_GPIO_OUT_SEL(peripheral->tx) = tx_signal[bus];
}

static inline void device_connect(int bus, const struct spi_peripheral *peripheral)
{
    esp32_connect_input(peripheral->sck, sck_signal[bus]);
    esp32_connect_input(peripheral->rx, rx_signal[bus]);
    ESP32_GPIO_OUT_SET(ESP32_BANK(peripheral->tx)) = ESP32_BIT(peripheral->tx);
    esp32_select(chipsharp_esp32_pad(peripheral->tx), ESP32_IO_MUX_GPIO, 0);
    esp32_open_drain(peripheral->tx, 0);
    esp32_connect_output(peripheral->tx, ESP32_SIMPLE_GPIO_OUTPUT);
}

static inline void device_stop(int bus)
{
    (void)bus; // the reply went into the data registers when the controller was armed
}

static inline void device_end(int bus)
{
    esp32_peripheral_reset(bus == 0 ? DPORT_PERIP_CLK_EN_SPI2_CLK_EN_MASK : DPORT_PERIP_CLK_EN_SPI3_CLK_EN_MASK);
}

static inline void device_arm(int bus, const struct spi_peripheral *peripheral)
{
    SPI(bus, SPI2_SLAVE) = SLAVE_ON | SPI2_SLAVE_SYNC_RESET_MASK;
    SPI(bus, SPI2_SLAVE) = SLAVE_ON;
    u32 word = 0;
    for (u32 sent = 0; sent < peripheral->reply_count; word++)
    {
        u32 value = 0xffffffffu; // filler
        for (u32 shift = 0; shift < 32u && sent < peripheral->reply_count; shift += 8u, sent++)
        {
            value ^= (FILLER ^ (u32)peripheral->reply[sent]) << shift;
        }

        SPI_DATA(bus, word) = value; // byte 0 the lowest of W0 (20.3.4)
    }

    for (; word < SPI_MOST / 4u; word++)
    {
        SPI_DATA(bus, word) = 0xffffffffu;
    }

    SPI(bus, SPI2_SLV_RD_BIT) = 0;
    SPI(bus, SPI2_CMD) = SPI2_CMD_USR_MASK;
}

// SLV_RD_BIT is how many bits the transfer had, but one less when it had every bit of the lengths set above: ESP-IDF
// v6.1.1, spi_slave_hal_iram.c, spi_slave_hal_store_result ("slv_rdata_bit will be the length sent-1 ... otherwise the
// length sent"). The register list says no more than "minus one".
static inline u32 device_came(int bus, struct spi_peripheral *peripheral, u32 *lost)
{
    // TRANS_DONE is a few cycles behind the pin (the controller samples the select with the APB); it need not come at all
    // when the select went low and high with no clock, and SLV_RD_BIT is then the 0 it was armed with
    for (u32 turn = 0; turn < 16u && (SPI(bus, SPI2_SLAVE) & SPI2_SLAVE_TRANS_DONE_MASK) == 0; turn++)
    {
    }

    (void)lost;
    u32 bits = SPI(bus, SPI2_SLV_RD_BIT) & SPI2_SLV_RD_BIT_SLV_RDATA_BIT_MASK;
    u32 bytes = bits >= SPI_MOST * 8u - 1u ? SPI_MOST : bits / 8u;
    if (bytes > peripheral->received_size)
    {
        bytes = peripheral->received_size; // the rest is dropped
    }

    u32 value = 0;
    for (u32 i = 0; i < bytes; i++)
    {
        value = (i & 3u) == 0 ? SPI_DATA(bus, i / 4u) : value >> 8;
        peripheral->received[i] = (u8)value;
    }

    return bytes;
}

// ---- The select pin -----------------------------------------------------------------------------------------------

static inline u32 device_select_low(int select)
{
    return (ESP32_GPIO_IN(ESP32_BANK(select)) & ESP32_BIT(select)) == 0;
}

// Waiting for the high level: a transfer has begun, and its end is still to come.
static inline u32 waits_for_high(int select)
{
    return (ESP32_GPIO_PIN(select) & GPIO_PIN0_INT_TYPE_MASK) == GPIO_PIN0_INT_TYPE(HIGH_LEVEL);
}

static inline u32 device_select_pending(int select)
{
    return waits_for_high(select) || (GPIO_NMI_PENDING(ESP32_BANK(select)) & ESP32_BIT(select)) != 0;
}

static inline void set_level(int select, u32 level)
{
    uint32_t config = ESP32_GPIO_PIN(select) & ~(GPIO_PIN0_INT_TYPE_MASK | GPIO_PIN0_INT_ENA_MASK);
    ESP32_GPIO_PIN(select) = level == 0 ? config : config | GPIO_PIN0_INT_TYPE(level) | GPIO_PIN0_INT_ENA(NMI_ENABLE);
    ESP32_GPIO_STATUS_CLEAR(ESP32_BANK(select)) = ESP32_BIT(select); // a level that holds sets it again
}

static inline void device_watch(int select)
{
    set_level(select, LOW_LEVEL);
    esp32_route(ESP32_IRQ_GPIO_NMI, LINE_SPI_PERIPHERAL);
    esp32_cpu_interrupt(LINE_SPI_PERIPHERAL, 1);
}

static inline void device_unwatch(int select)
{
    set_level(select, 0);
}

static inline u32 device_select_rose(int select)
{
    if ((GPIO_NMI_PENDING(ESP32_BANK(select)) & ESP32_BIT(select)) == 0)
    {
        return 0;
    }

    u32 rose = waits_for_high(select);
    set_level(select, rose ? LOW_LEVEL : HIGH_LEVEL);
    return rose;
}

#endif
