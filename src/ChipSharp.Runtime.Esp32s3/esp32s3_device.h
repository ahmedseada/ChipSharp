// ChipSharp runtime for the Espressif ESP32-S3: what espressif_spi_peripheral.c needs of this chip
// (espressif_spi_peripheral.h lists it): GP-SPI2 and GP-SPI3 as peripherals, with GDMA. Only a program that uses
// SpiPeripheral has this file. Sections are of the ESP32-S3 Technical Reference Manual, version 1.8.
//
// GDMA moves the bytes both ways, as many as the controller of the bus sends (30.5.6: "the data length is unlimited"), a
// channel a bus: 2 for SPI2, 1 for SPI3 (I2S has 4 and 3, esp32s3_i2s.h).
//
//   - Receiving, one descriptor with the program's own buffer: "If the length of configured GDMA RX buffer is shorter than
//     that of real transferred data, the extra data will be lost" (30.5.6.2), so nothing is written past it, and with no
//     second descriptor the bytes of a transfer that comes before the first was dealt with go nowhere: that one is safe.
//     The descriptor says how many came once the DMA has given it back (OWNER cleared, LENGTH: 3.4.1).
//   - Sending, the reply's bytes, then 32 bytes of filler whose descriptor is its own next: they never run out. What a
//     peripheral with nothing left to send does is not one thing in Espressif's documents (30.5.6.2: "the same as the last
//     transferred data"; the SVD's DMA_OUTFIFO_EMPTY_ERR: "send out all 0 in slave mode"), and does not come up here.
//   - With bursts off, any address and length in the internal RAM will do (3.4.8), 4095 bytes a descriptor at the most.
//     GDMA does not reach a PSRAM without more, so a buffer there (an array made as the program runs, on a board whose heap
//     is its PSRAM) stops the program at Open. A static readonly array of a length the compiler knows is never there.
//
// The clock: up to the APB's, "If fAPB_CLK < 60 MHz, fSPI_CLK <= fAPB_CLK" (30.7), 40 MHz with this runtime's. All four
// modes (table 30.7-2). Its TX lets go of the line while the chip is not selected (ESP-IDF's page of its SPI slave driver
// names the ESP32 alone as a chip that does not), and while the select is cut: the pin is an input then, its pull-up on.

#ifndef ESP32S3_DEVICE_H
#define ESP32S3_DEVICE_H

#include "espressif.h"
#include "espressif_spi_peripheral.h"

#define SPI_CHIP ESP_CHIP_NAME
#define SPI_PINS_TEXT ESP_PINS_TEXT
#define SPI_RX_PINS_TEXT ESP_PINS_TEXT
#define SPI_MOST 4095u

// The core's interrupt of the source GPIO_NMI (17): level 1, level-triggered (table 9.3-2). 17 is the TWAI's
// (esp32s3_twai.h)
#define LINE_SPI_PERIPHERAL 18
#define SPI_PERIPHERAL_HANDLER ESP_HANDLER(LINE_SPI_PERIPHERAL)

// GPIO_PINn's INT_ENA, bit 14 of the register: "CPU non-maskable interrupt enabled", and INT_TYPE 1, a rising edge (6.18)
#define NMI_ENABLE 2u
#define RISING_EDGE 1u

#define CONSTANT_ONE 0x38u // GPIO_FUNCn_IN_SEL_CFG's input that is always 1 (register 6.19)

// A bus's registers, from its base (GP-SPI2's and GP-SPI3's have the same layout), and its GDMA channel's, from channel 0's
#define SPI(bus, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(ESP_SPI_BASE(bus) + ((reg##_ADDRESS) - SPI2_CMD_ADDRESS)))
#define DMA_CHANNEL(bus) (2u - (u32)(bus))
#define DMA(bus, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)((reg##_ADDRESS) \
    + DMA_CHANNEL(bus) * (DMA_IN_CONF0_CH1_ADDRESS - DMA_IN_CONF0_CH0_ADDRESS)))
#define DMA_NO_PERIPHERAL 0x3fu // PERI_IN_SEL and PERI_OUT_SEL: 0 SPI2, 1 SPI3 (table 3.4-1), 63 none

// The GPIO matrix's select inputs (ESP-IDF v6.1.1, soc/esp32s3 gpio_sig_map.h): FSPICS0_IN 110, SPI3_CS0_IN 71
#define SELECT_SIGNAL(bus) ((bus) == 0 ? 110u : 71u)

// Where GDMA reaches the internal RAM (3.4.8)
#define DMA_RAM_START 0x3fc88000u
#define DMA_RAM_END 0x3fd00000u

// A descriptor (3.4.1): SIZE 11-0, LENGTH 23-12, SUC_EOF 30, OWNER 31 (1: the DMA's); the buffer; the next
struct descriptor
{
    volatile uint32_t word;
    const volatile u8 *volatile buffer;
    struct descriptor *volatile next;
};

#define OWNER_DMA 0x80000000u
#define LENGTH(bytes) ((uint32_t)(bytes) << 12)
#define LENGTH_OF(word) (((word) >> 12) & 0xfffu)

static struct descriptor receive_descriptor[SPI_BUSES];
static struct descriptor reply_descriptor[SPI_BUSES];
static struct descriptor filler_descriptor[SPI_BUSES];

// In the RAM, where GDMA reads it (a program too big for the SRAM has its constants in the flash)
static uint32_t filler[8] = { 0xffffffffu, 0xffffffffu, 0xffffffffu, 0xffffffffu, 0xffffffffu, 0xffffffffu, 0xffffffffu,
    0xffffffffu };

static inline unsigned int device_interrupts_off(void)
{
    return esp_interrupts_off();
}

static inline void device_interrupts_back(unsigned int before)
{
    esp_interrupts_back(before);
}

static inline int device_drives(int pin)
{
    return esp_is_pin(pin);
}

static inline int device_reads(int pin)
{
    return esp_is_pin(pin);
}

static inline void device_check_buffer(const u8 *buffer)
{
    uint32_t address = (uint32_t)buffer;
    if (address < DMA_RAM_START || address >= DMA_RAM_END)
    {
        chipsharp_hardware_failure("System.ArgumentException: SpiPeripheral.Open's received and reply buffers must be in the "
            ESP_CHIP_NAME "'s own RAM, where its DMA reaches them: give it static readonly arrays of a constant length, "
            "new byte[32].", 0, 0, 0, 0);
    }
}

static inline void device_start(int bus, int mode)
{
    // the GDMA's clock on, and out of reset the first time only: its other channels may be I2S's (esp32s3_i2s.h)
    if ((SYSTEM_PERIP_CLK_EN1 & SYSTEM_PERIP_CLK_EN1_DMA_CLK_EN_MASK) == 0)
    {
        s3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_DMA_CLK_EN_MASK);
    }

    DMA_MISC_CONF |= DMA_MISC_CONF_CLK_EN_MASK;

    esp_spi_clock(bus); // through a reset
    SPI(bus, SPI2_SLAVE) = SPI2_SLAVE_MODE_MASK | (mode == 1 || mode == 3 ? SPI2_SLAVE_CLK_MODE_13_MASK : 0u);
    SPI(bus, SPI2_CLOCK) = 0; // "In slave mode, it must be 0" (30.13), as ESP-IDF's spi_ll_slave_init has all of it
    SPI(bus, SPI2_CTRL) = 0;  // the most significant bit first, on one line
    // full duplex; USR_MOSI and USR_MISO are for a master here (30.5.9.4 has neither), unlike the ESP32's
    SPI(bus, SPI2_USER) = SPI2_USER_DOUTDIN_MASK
        | (mode == 1 || mode == 2 ? SPI2_USER_TSCK_I_EDGE_MASK | SPI2_USER_RSCK_I_EDGE_MASK : 0u);
    SPI(bus, SPI2_MISC) = (SPI(bus, SPI2_MISC) & ~SPI2_MISC_CK_IDLE_EDGE_MASK) | (mode >= 2 ? SPI2_MISC_CK_IDLE_EDGE_MASK : 0u);

    DMA(bus, DMA_IN_CONF1_CH0) = 0;  // no owner check
    DMA(bus, DMA_OUT_CONF1_CH0) = 0;
    DMA(bus, DMA_IN_PERI_SEL_CH0) = (u32)bus;
    DMA(bus, DMA_OUT_PERI_SEL_CH0) = (u32)bus;
    filler_descriptor[bus].word = sizeof(filler) | LENGTH(sizeof(filler)) | OWNER_DMA;
    filler_descriptor[bus].buffer = (const volatile u8 *)filler;
    filler_descriptor[bus].next = &filler_descriptor[bus];
}

static inline void device_cut(int bus, const struct spi_peripheral *peripheral)
{
    esp_connect_output(peripheral->tx, ESP_SIMPLE_GPIO_OUTPUT);
    ESP_IN_SEL(SELECT_SIGNAL(bus)) = CONSTANT_ONE | ESP_IN_SEL_MATRIX;
}

static inline void device_join(int bus, const struct spi_peripheral *peripheral)
{
    esp_connect_input(peripheral->select, SELECT_SIGNAL(bus));
}

// The controller drives the pin while it is selected, whatever GPIO_ENABLE says (register 6.20, OEN_SEL 0: "Use output
// enable signal from peripheral")
static inline void device_talk(int bus, const struct spi_peripheral *peripheral)
{
    esp_connect_output(peripheral->tx, ESP_SPI_SIGNAL_MISO(bus));
}

static inline void device_connect(int bus, const struct spi_peripheral *peripheral)
{
    esp_connect_input(peripheral->sck, ESP_SPI_SIGNAL_SCK(bus));
    esp_connect_input(peripheral->rx, ESP_SPI_SIGNAL_MOSI(bus));
    ChipSharp_Runtime_PinInputPull(peripheral->tx, 1);
    esp_open_drain(peripheral->tx, 0);
}

// Both halves of the channel through a reset, which stops them where they are (3.6.2, 3.6.3).
static inline void device_stop(int bus)
{
    DMA(bus, DMA_IN_CONF0_CH0) = DMA_IN_CONF0_CH0_IN_RST_MASK;
    DMA(bus, DMA_IN_CONF0_CH0) = 0; // no bursts
    DMA(bus, DMA_OUT_CONF0_CH0) = DMA_OUT_CONF0_CH0_OUT_RST_MASK | DMA_OUT_CONF0_CH0_OUT_EOF_MODE_MASK;
    DMA(bus, DMA_OUT_CONF0_CH0) = DMA_OUT_CONF0_CH0_OUT_EOF_MODE_MASK;
}

static inline void device_end(int bus)
{
    DMA(bus, DMA_IN_PERI_SEL_CH0) = DMA_NO_PERIPHERAL;
    DMA(bus, DMA_OUT_PERI_SEL_CH0) = DMA_NO_PERIPHERAL;
    esp_spi_clock(bus); // at rest, as after a reset
}

static inline void device_arm(int bus, const struct spi_peripheral *peripheral)
{
    uint32_t slave = SPI(bus, SPI2_SLAVE) & ~SPI2_SLAVE_SOFT_RESET_MASK;
    SPI(bus, SPI2_SLAVE) = slave | SPI2_SLAVE_SOFT_RESET_MASK;
    SPI(bus, SPI2_SLAVE) = slave; // it clears itself (WT, register 30.11); ESP-IDF writes the 0 too
    device_stop(bus);
    SPI(bus, SPI2_DMA_CONF) = SPI2_DMA_CONF_RX_AFIFO_RST_MASK | SPI2_DMA_CONF_BUF_AFIFO_RST_MASK
        | SPI2_DMA_CONF_DMA_AFIFO_RST_MASK;
    SPI(bus, SPI2_DMA_CONF) = SPI2_DMA_CONF_DMA_TX_ENA_MASK | (peripheral->receiving ? SPI2_DMA_CONF_DMA_RX_ENA_MASK : 0u);
    SPI(bus, SPI2_DMA_INT_CLR) = SPI2_DMA_INT_CLR_DMA_INFIFO_FULL_ERR_INT_CLR_MASK
        | SPI2_DMA_INT_CLR_DMA_OUTFIFO_EMPTY_ERR_INT_CLR_MASK | SPI2_DMA_INT_CLR_TRANS_DONE_INT_CLR_MASK;
    SPI(bus, SPI2_SLAVE1) = 0;

    if (peripheral->receiving)
    {
        receive_descriptor[bus].word = peripheral->received_size | OWNER_DMA;
        receive_descriptor[bus].buffer = peripheral->received;
        receive_descriptor[bus].next = 0;
        __asm__ volatile("memw" : : : "memory");
        DMA(bus, DMA_IN_LINK_CH0) = ((uint32_t)&receive_descriptor[bus] & DMA_IN_LINK_CH0_INLINK_ADDR_MASK)
            | DMA_IN_LINK_CH0_INLINK_AUTO_RET_MASK | DMA_IN_LINK_CH0_INLINK_START_MASK;
    }

    struct descriptor *first = &filler_descriptor[bus];
    if (peripheral->reply_count != 0)
    {
        first = &reply_descriptor[bus];
        first->word = peripheral->reply_count | LENGTH(peripheral->reply_count) | OWNER_DMA;
        first->buffer = peripheral->reply;
        first->next = &filler_descriptor[bus];
    }

    __asm__ volatile("memw" : : : "memory");
    DMA(bus, DMA_OUT_LINK_CH0) = ((uint32_t)first & DMA_OUT_LINK_CH0_OUTLINK_ADDR_MASK) | DMA_OUT_LINK_CH0_OUTLINK_START_MASK;
    SPI(bus, SPI2_CMD) = SPI2_CMD_USR_MASK;
}

static inline u32 device_came(int bus, struct spi_peripheral *peripheral, u32 *lost)
{
    (void)peripheral;
    // the end reaches the DMA a little after the pin (RX_EOF_EN 0: by the controller's TRANS_DONE), and the last bytes the
    // buffer; the descriptor is given back after them. Never, when the select went low and high with no clock
    uint32_t word = receive_descriptor[bus].word;
    for (u32 turn = 0; turn < 64u && (word & OWNER_DMA) != 0; turn++)
    {
        word = receive_descriptor[bus].word;
    }

    if ((word & OWNER_DMA) == 0)
    {
        return LENGTH_OF(word);
    }

    *lost = (SPI(bus, SPI2_SLAVE1) & SPI2_SLAVE1_SLV_DATA_BITLEN_MASK) >= 8u;
    return 0;
}

// ---- The select pin -----------------------------------------------------------------------------------------------

static inline u32 device_select_low(int select)
{
    return (ESP_GPIO(GPIO_IN, GPIO_IN1, select) & ESP_GPIO_BIT(select)) == 0;
}

static inline u32 device_select_pending(int select)
{
    return (ESP_GPIO(GPIO_PCPU_NMI_INT, GPIO_PCPU_NMI_INT1, select) & ESP_GPIO_BIT(select)) != 0;
}

static inline void device_unwatch(int select)
{
    ESP_GPIO_PIN(select) &= ~(GPIO_PIN0_INT_TYPE_MASK | GPIO_PIN0_INT_ENA_MASK);
    ESP_GPIO(GPIO_STATUS_W1TC, GPIO_STATUS1_W1TC, select) = ESP_GPIO_BIT(select);
}

static inline void device_watch(int select)
{
    device_unwatch(select);
    ESP_GPIO_PIN(select) |= GPIO_PIN0_INT_TYPE(RISING_EDGE) | GPIO_PIN0_INT_ENA(NMI_ENABLE);
    esp_route(ESP32S3_IRQ_GPIO_NMI, LINE_SPI_PERIPHERAL);
    esp_enable(LINE_SPI_PERIPHERAL);
}

static inline u32 device_select_rose(int select)
{
    if (!device_select_pending(select))
    {
        return 0;
    }

    ESP_GPIO(GPIO_STATUS_W1TC, GPIO_STATUS1_W1TC, select) = ESP_GPIO_BIT(select);
    return 1;
}

#endif
