// ChipSharp runtime for Espressif's chips: the general-purpose SPI controllers (GP-SPI2, and the ESP32-S3's GP-SPI3),
// ChipSharp.Hardware.Spi, as controllers (masters): 8 bits a word, most significant bit first, mode 0 to 3, the chip
// select the program's own pin. Shared by the ESP32-C5 and the ESP32-S3.
//
// Freestanding, like the layer's other files. SPI0 and SPI1 are the flash's on both chips; the C5's SPI2 (GPSPI2 at
// 0x60081000, "FSPI" in the pin names) is its one SPI bus for programs, bus 0; the S3's SPI2 (0x60024000, FSPI) is bus 0
// and its SPI3 (0x60025000) bus 1 (soc_caps.h SOC_SPI_PERIPH_NUM 3). Their pins go through the GPIO matrix, so SCK, TX
// (MOSI) and RX (MISO) can be any GPIOs (the target's "spi" table says which a program may use); RX may be -1, no pin.
//
//   ChipSharp_Runtime_SpiOpen       Spi.Open: the controller reset, its clock from the crystal at the frequency asked for
//                                   (the nearest at or below), the mode, and SCK, MOSI and MISO connected
//   ChipSharp_Runtime_SpiWrite      Spi.Write: the bytes out, what comes back dropped
//   ChipSharp_Runtime_SpiRead       Spi.Read: the bytes in, zeros out
//   ChipSharp_Runtime_SpiTransfer   Spi.Transfer: the bytes out and in at once
//
// The controllers are the same, register for register: the C5's SPI2, the S3's SPI2 and its SPI3 (the SVDs compared field
// by field: every register at the same offset with the same fields; the C5's SVD calls them SPI_CMD, SPI_CLOCK, ..., the
// S3's CMD, CLOCK, ...), so this file names them by their offsets and bits below, the same for all three, from the
// controller's base (the chip's ESP_SPI_BASE; a test holds each offset and bit to both chips' SVDs). What differs is the
// chip's data (espressif.h): its buses and bases, their GPIO matrix signals (the C5's FSPICLK 56, FSPIQ 57, FSPID 58; the
// S3's FSPICLK 101, FSPIQ 102, FSPID 103 and SPI3_CLK 66, SPI3_Q 67, SPI3_D 68: gpio_sig_map.h), and their clocks (the C5's
// PCR_SPI2_CONF and PCR_SPI2_CLKM_CONF, the crystal; the S3's SYSTEM_PERIP_CLK_EN0 and _RST_EN0 and the controller's own
// CLK_GATE, MST_CLK_SEL 0: the crystal, so that the bus's speed does not depend on APB).
//
// How it works (the C5's TRM 29, the S3's TRM 30; ESP-IDF's spi_ll.h and spi_hal.c, CPU transfers, no DMA): a "user"
// transaction of up to 64 bytes (the 16 data registers W0-W15, byte 0 the lowest byte of W0) in full duplex with no
// command, address or dummy phase, MS_DLEN the number of bits less one; CMD's UPDATE takes the settings over, USR starts
// it, and DMA_INT_RAW's TRANS_DONE says it ended (polled; no interrupt). A longer transfer is several transactions in a
// row. Every byte is sent and received (a write drops what comes in, a read sends zeros), so a transfer takes the same
// time whatever it is for.
//
// The clock is the crystal over CLOCK's CLKDIV_PRE (1 to 16) times CLKCNT_N (2 to 64): ESP-IDF's
// spi_ll_master_cal_clock, which rounds to the nearest where this runtime picks the nearest at or below, as the contract
// has it. The highest is the crystal over 2 (24 MHz on the C5, 20 MHz on the S3; a faster bus would take the PLL's
// clock, which this runtime does not use): on the C5 the GPIO matrix goes no faster than about 26 MHz anyway, and on the
// S3 the matrix behaves as the IO MUX pins do at 40 MHz or lower (ESP-IDF's SPI master guide for the S3: "When an SPI
// Host is set to 40 MHz or lower frequencies, routing SPI pins via the GPIO matrix will behave the same compared to
// routing them via IOMUX"), so every pin goes through the matrix. The lowest is the crystal over 1024 (46875 Hz on the C5, 39062 Hz on the S3).
//
// A bus, pin, frequency or mode the chip does not have, or a bus used before Spi.Open stops the program with a message
// (chipsharp_hardware_failure, espressif_failures.c).

#include "chipsharp_hardware.h"
#include "espressif.h"

#define BUS_COUNT ESP_SPI_BUSES
#define FREQUENCY_MAX ESP_SPI_FREQUENCY_MAX
#define BLOCK_BYTES 64u

// The bus a state or register is of: always 0 on a chip with one (bus is then 0 once it is checked)
#define BUS(bus) (ESP_SPI_BUSES == 1 ? 0 : (int)(bus))

// The controller's registers by offset from its base, and their bits (the same on the C5's SPI2 and the S3's SPI2 and
// SPI3: their SVDs, e.g. the C5's SPI2_SPI_CLOCK_SPI_CLKCNT_N and the S3's SPI2_CLOCK_CLKCNT_N)
#define SPI(bus, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(ESP_SPI_BASE(BUS(bus)) + (offset)))
#define SPI_CMD 0x00u
#define SPI_CTRL 0x08u
#define SPI_CLOCK 0x0cu
#define SPI_USER 0x10u
#define SPI_USER1 0x14u
#define SPI_MS_DLEN 0x1cu
#define SPI_MISC 0x20u
#define SPI_DMA_CONF 0x30u
#define SPI_DMA_INT_ENA 0x34u
#define SPI_DMA_INT_CLR 0x38u
#define SPI_DMA_INT_RAW 0x3cu
#define SPI_W0 0x98u
#define SPI_SLAVE 0xe0u
#define SPI_CMD_UPDATE (1u << 23)
#define SPI_CMD_USR (1u << 24)
#define SPI_CLOCK_CLKCNT_L(value) ((unsigned int)(value) & 0x3fu)
#define SPI_CLOCK_CLKCNT_H(value) (((unsigned int)(value) & 0x3fu) << 6)
#define SPI_CLOCK_CLKCNT_N(value) (((unsigned int)(value) & 0x3fu) << 12)
#define SPI_CLOCK_CLKDIV_PRE(value) (((unsigned int)(value) & 0xfu) << 18)
#define SPI_USER_DOUTDIN (1u << 0)
#define SPI_USER_CK_OUT_EDGE (1u << 9)
#define SPI_USER_USR_MOSI (1u << 27)
#define SPI_USER_USR_MISO (1u << 28)
#define SPI_MISC_CS_DIS 0x3fu // CS0_DIS to CS5_DIS
#define SPI_MISC_CK_IDLE_EDGE (1u << 29)
#define SPI_DMA_CONF_RX_AFIFO_RST (1u << 29)
#define SPI_DMA_CONF_BUF_AFIFO_RST (1u << 30)
#define SPI_TRANS_DONE (1u << 12)

static unsigned int frequency_of[BUS_COUNT]; // the clock the bus runs at, once it is open, else 0
static unsigned int clock_value[BUS_COUNT];  // SPI_CLOCK's value for it
static unsigned int user_value[BUS_COUNT];   // SPI_USER's, with the mode's clock phase
static unsigned int misc_value[BUS_COUNT];   // SPI_MISC's, with the mode's idle level of the clock

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the " ESP_CHIP_NAME " has "
            ESP_SPI_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, int role)
{
    if (pin >= -1 && pin < ESP_PIN_COUNT && (pin >= 0 || role == 2) && (pin < 0 || esp_is_pin(pin)))
    {
        return;
    }

    // role 0 is SCK, 1 TX (MOSI), 2 RX (MISO), which alone may be -1 (none)
    chipsharp_hardware_failure(role == 0
        ? "System.ArgumentException: GPIO {0} is not an SCK pin: " ESP_SPI_NAME(1) " can use " ESP_PINS_TEXT ". "
            "(Parameter 'sck')"
        : role == 1
        ? "System.ArgumentException: GPIO {0} is not a TX pin: " ESP_SPI_NAME(1) " can use " ESP_PINS_TEXT ". "
            "(Parameter 'tx')"
        : "System.ArgumentException: GPIO {0} is not an RX pin: " ESP_SPI_NAME(1) " can use " ESP_PINS_TEXT
            ", or -1 for none. (Parameter 'rx')",
        pin, ESP_SPI_CONTROLLER(BUS(bus)), 0, 0);
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (frequency_of[BUS(bus)] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: " ESP_SPI_BUS_NAME(0) " is not open: call Spi.Open("
            ESP_SPI_NUMBER(0) ", sck, tx, rx, frequency, mode) first.", BUS(bus), 0, 0, 0);
    }
}

// ---- The controller ---------------------------------------------------------------------------------------------------

// The clock's registers for the highest frequency at or below hertz, and that frequency; 0 when none (below the lowest).
// From the crystal over pre * n (pre 1 to 16, n 2 to 64: more n, a finer duty cycle, wins a tie).
static unsigned int find_clock(unsigned int hertz, unsigned int *value)
{
    unsigned int source = esp_spi_source_hz();
    unsigned int best = 0, best_pre = 0, best_n = 0;
    for (unsigned int n = 2; n <= 64; n++)
    {
        unsigned int pre = (source + n * hertz - 1u) / (n * hertz); // the smallest pre whose clock is not above hertz
        if (pre < 1u)
        {
            pre = 1u;
        }

        if (pre > 16u || source / (pre * n) > hertz)
        {
            continue;
        }

        unsigned int clock = source / (pre * n);
        if (clock >= best)
        {
            best = clock;
            best_pre = pre;
            best_n = n;
        }
    }

    if (best == 0)
    {
        return 0;
    }

    unsigned int high = (128u * best_n + 127u) / 256u; // an even duty cycle: the clock high for half of n
    *value = SPI_CLOCK_CLKCNT_L(best_n - 1u) | SPI_CLOCK_CLKCNT_H(high - 1u) | SPI_CLOCK_CLKCNT_N(best_n - 1u)
        | SPI_CLOCK_CLKDIV_PRE(best_pre - 1u);
    return best;
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 frequency, chipsharp_i32 mode)
{
    check_bus(bus);
    check_pin(bus, sck, 0);
    check_pin(bus, tx, 1);
    check_pin(bus, rx, 2);
    unsigned int value;
    unsigned int actual = frequency > 0 && (unsigned int)frequency <= FREQUENCY_MAX ? find_clock((unsigned int)frequency, &value) : 0;
    if (actual == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the " ESP_CHIP_NAME " makes: "
            "it is " ESP_SPI_FREQUENCIES_TEXT ". (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // the controller's clocks (ESP-IDF's spi_ll_enable_bus_clock, spi_ll_reset_register, spi_ll_set_clk_source,
    // spi_ll_enable_clock): the register bus, a reset, the crystal as the source, no divider (the chip's: espressif.h)
    esp_spi_clock(BUS(bus));

    frequency_of[BUS(bus)] = actual;
    clock_value[BUS(bus)] = value;
    // CK_OUT_EDGE: the data changes on the second edge (modes 1 and 3 here: CPHA 1); CK_IDLE_EDGE: the clock idles high
    // (modes 2 and 3: CPOL 1) (spi_ll_master_set_mode)
    user_value[BUS(bus)] = SPI_USER_DOUTDIN | SPI_USER_USR_MOSI | SPI_USER_USR_MISO
        | ((mode == 1 || mode == 2) ? SPI_USER_CK_OUT_EDGE : 0u);
    misc_value[BUS(bus)] = SPI_MISC_CS_DIS | (mode >= 2 ? SPI_MISC_CK_IDLE_EDGE : 0u);

    // a controller (SLAVE's MODE 0), CPU transfers (no DMA), MSB first, no command, address or dummy phase
    SPI(bus, SPI_SLAVE) = 0;
    SPI(bus, SPI_USER1) = 0;
    SPI(bus, SPI_CTRL) = 0;
    SPI(bus, SPI_DMA_CONF) = SPI_DMA_CONF_BUF_AFIFO_RST | SPI_DMA_CONF_RX_AFIFO_RST;
    SPI(bus, SPI_DMA_CONF) = 0;
    SPI(bus, SPI_CLOCK) = clock_value[BUS(bus)];
    SPI(bus, SPI_USER) = user_value[BUS(bus)];
    SPI(bus, SPI_MISC) = misc_value[BUS(bus)];
    SPI(bus, SPI_DMA_INT_ENA) = 0;

    // the pins: SCK and MOSI driven (push-pull), MISO read; the idle level of SCK is the mode's (the pin is low until the
    // controller drives it, which is the idle level for modes 0 and 1; modes 2 and 3 raise it at once)
    esp_pad(sck, 0);
    esp_open_drain(sck, 0);
    esp_connect_output(sck, ESP_SPI_SIGNAL_SCK(BUS(bus)));
    esp_pad(tx, 0);
    esp_open_drain(tx, 0);
    esp_connect_output(tx, ESP_SPI_SIGNAL_MOSI(BUS(bus)));
    if (rx >= 0)
    {
        esp_pad(rx, 0);
        esp_connect_input(rx, ESP_SPI_SIGNAL_MISO(BUS(bus)));
    }
}

// One transaction of count bytes (1 to 64): the bytes to send (zeros when send is 0), and the bytes that came in (when
// receive is not 0).
static void transact(chipsharp_i32 bus, const chipsharp_u8 *send, chipsharp_u8 *receive, unsigned int count)
{
    for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
    {
        unsigned int value = 0;
        for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
        {
            value |= (send != 0 ? (unsigned int)send[word * 4u + i] : 0u) << (8u * i);
        }

        SPI(bus, SPI_W0 + 4u * word) = value;
    }

    SPI(bus, SPI_MS_DLEN) = count * 8u - 1u;
    SPI(bus, SPI_DMA_INT_CLR) = SPI_TRANS_DONE;
    SPI(bus, SPI_CMD) = SPI_CMD_UPDATE; // the settings take effect, and the bit clears
    while ((SPI(bus, SPI_CMD) & SPI_CMD_UPDATE) != 0)
    {
    }

    SPI(bus, SPI_CMD) = SPI_CMD_USR;
    while ((SPI(bus, SPI_DMA_INT_RAW) & SPI_TRANS_DONE) == 0)
    {
    }

    if (receive != 0)
    {
        for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
        {
            unsigned int value = SPI(bus, SPI_W0 + 4u * word);
            for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
            {
                receive[word * 4u + i] = (chipsharp_u8)(value >> (8u * i));
            }
        }
    }
}

static void run(chipsharp_i32 bus, const chipsharp_u8 *send, chipsharp_u8 *receive, chipsharp_i32 count)
{
    for (chipsharp_i32 done = 0; done < count;)
    {
        unsigned int block = (unsigned int)(count - done) < BLOCK_BYTES ? (unsigned int)(count - done) : BLOCK_BYTES;
        transact(bus, send != 0 ? send + done : 0, receive != 0 ? receive + done : 0, block);
        done += (chipsharp_i32)block;
    }
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    run(bus, data, 0, count);
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    run(bus, 0, data, count);
}

void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count,
    chipsharp_u8 *read, chipsharp_i32 read_count)
{
    check_open(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure("System.ArgumentException: Spi.Transfer sends and receives the same number of bytes: "
            "the data to write has {0} and the buffer to read into {1}. (Parameter 'read')", write_count, read_count, 0, 0);
    }

    run(bus, write, read, write_count);
}
