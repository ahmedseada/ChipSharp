// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 (the runtime "espidf-xtensa"): the general-purpose SPI
// controllers GP-SPI2 and GP-SPI3, ChipSharp.Hardware.Spi, as controllers (masters): 8 bits a word, most significant bit
// first, mode 0 to 3, the chip select the program's own pin, in a program that uses Wifi (Wi-Fi wave 2, piece E1). The
// freestanding layer's espressif_spi.c with the S3's data (esp32s3_chip.h), on ESP-IDF: the same behaviour, clocks and
// messages; why not ESP-IDF's SPI master driver, and what stays ESP-IDF's: espidf_peripherals.h.
//
//   ChipSharp_Runtime_SpiOpen       Spi.Open: the controller reset, its clock from the crystal at the frequency asked for
//                                   (the nearest at or below), the mode, and SCK, MOSI and MISO connected
//   ChipSharp_Runtime_SpiWrite      Spi.Write: the bytes out, what comes back dropped
//   ChipSharp_Runtime_SpiRead       Spi.Read: the bytes in, zeros out
//   ChipSharp_Runtime_SpiTransfer   Spi.Transfer: the bytes out and in at once
//
// SPI0 and SPI1 are the flash's (and the PSRAM's), ESP-IDF's; SPI2 (GP-SPI2 at 0x60024000, FSPI) is bus 0 and SPI3
// (0x60025000) bus 1 (soc/esp32s3/include/soc/soc.h REG_SPI_BASE(2) and (3); soc_caps.h SOC_SPI_PERIPH_NUM 3). Their pins
// go through the GPIO matrix (FSPICLK 101, FSPIQ 102, FSPID 103; SPI3_CLK 66, SPI3_Q 67, SPI3_D 68: gpio_sig_map.h), every
// pin, as the freestanding build (ESP-IDF's spi_bus_initialize would take FSPI's own IO MUX pins around it); RX may be -1,
// no pin. The registers and bits are soc/esp32s3/register/soc/spi_reg.h's; the clocks and reset under ESP-IDF's lock
// (hal/spi_ll.h spi_ll_enable_bus_clock and spi_ll_reset_register in PERIPH_RCC_ATOMIC), and the controller's own CLK_GATE:
// the register clock (CLK_EN), the module's clock (MST_CLK_ACTIVE), the crystal (MST_CLK_SEL 0: spi_ll_set_clk_source).
//
// How it works (the S3's TRM 30; ESP-IDF's spi_ll.h and spi_hal.c, CPU transfers, no DMA): a "user" transaction of up to
// 64 bytes (the 16 data registers W0-W15, byte 0 the lowest byte of W0) in full duplex with no command, address or dummy
// phase, MS_DLEN the number of bits less one; CMD's UPDATE takes the settings over, USR starts it, and DMA_INT_RAW's
// TRANS_DONE says it ended (polled; no interrupt, so a transfer works in a handler and with Interrupts.Off). A longer
// transfer is several transactions in a row. Every byte is sent and received (a write drops what comes in, a read sends
// zeros). A transaction that has not ended within twice its bits' time and a millisecond is given up, and the transfer
// with it (its bytes not read stay as they were): on the chip a transaction always ends, but Espressif's QEMU has no
// GP-SPI2 or GP-SPI3 on its esp32s3 machine, whose TRANS_DONE reads 0 for ever, and nothing would end a wait there (the
// task watchdog does not watch core 1: sdkconfig.runtime). The freestanding build waits for TRANS_DONE without a limit.
//
// The clock is the crystal over CLOCK's CLKDIV_PRE (1 to 16) times CLKCNT_N (2 to 64): the nearest at or below the
// frequency asked for, from 39063 Hz (the crystal over 1024) to 20 MHz (over 2): ESP-IDF's spi_ll_master_cal_clock rounds
// to the nearest, this to the nearest at or below, as the contract has it; at 40 MHz or lower the GPIO matrix behaves as
// the IO MUX pins do (ESP-IDF's SPI master guide for the S3).
//
// A bus, pin, frequency or mode the chip does not have, or a bus used before Spi.Open stops the program with the
// freestanding build's message (chipsharp_hardware_failure, espressif_failures.c).

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_private/periph_ctrl.h"
#include "soc/soc.h"
#include "soc/gpio_sig_map.h"
#include "soc/spi_reg.h"
#include "hal/spi_ll.h"
#include "espidf_peripherals.h"

#define BUS_COUNT 2
#define FREQUENCY_MAX 20000000u
#define BLOCK_BYTES 64u

// The texts of the freestanding S3's messages (esp32s3_chip.h: ESP_SPI_FREQUENCIES_TEXT, ESP_SPI_BUSES_TEXT, ESP_SPI_NAME,
// ESP_SPI_CONTROLLER, ESP_SPI_BUS_NAME, ESP_SPI_NUMBER)
#define SPI_FREQUENCIES_TEXT "from 39063 to 20000000 Hz, the 40 MHz crystal over 1024 to over 2"
#define SPI_BUSES_TEXT "buses 0 (SPI2, FSPI) and 1 (SPI3)"
#define SPI_NAME(n) "SPI{" #n "}"
#define SPI_CONTROLLER(bus) ((bus) + 2)
#define SPI_BUS_NAME(n) "SPI bus {" #n "}"
#define SPI_NUMBER(n) "{" #n "}"

// The bus's register: spi_reg.h's SPI_..._REG(i) of its controller, SPI2 or SPI3
#define SPI(bus, reg) (*(volatile uint32_t *)(uintptr_t)(reg(SPI_CONTROLLER(bus))))

// SPI_MISC's CS0_DIS to CS5_DIS: none of the controller's own chip selects
#define CS_ALL_DISABLED (SPI_CS0_DIS | SPI_CS1_DIS | SPI_CS2_DIS | SPI_CS3_DIS | SPI_CS4_DIS | SPI_CS5_DIS)

static unsigned int frequency_of[BUS_COUNT]; // the clock the bus runs at, once it is open, else 0
static unsigned int clock_value[BUS_COUNT];  // SPI_CLOCK's value for it
static unsigned int user_value[BUS_COUNT];   // SPI_USER's, with the mode's clock phase
static unsigned int misc_value[BUS_COUNT];   // SPI_MISC's, with the mode's idle level of the clock

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the " ESPIDF_CHIP_NAME " has "
            SPI_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// Role 0 SCK, 1 TX, 2 RX (which may be -1). The message for an RX pin is the TX one, as the freestanding build's
// (espressif_spi.c's check_pin): the two builds say the same.
static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, int role)
{
    if (pin >= -1 && pin < SOC_GPIO_PIN_COUNT && (pin >= 0 || role == 2) && (pin < 0 || espidf_is_pin(pin)))
    {
        return;
    }

    chipsharp_hardware_failure(role == 0
        ? "System.ArgumentException: GPIO {0} is not an SCK pin: " SPI_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
            "(Parameter 'sck')"
        : "System.ArgumentException: GPIO {0} is not a TX pin: " SPI_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
            "(Parameter 'tx')",
        pin, SPI_CONTROLLER(bus), 0, 0);
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (frequency_of[bus] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: " SPI_BUS_NAME(0) " is not open: call Spi.Open("
            SPI_NUMBER(0) ", sck, tx, rx, frequency, mode) first.", bus, 0, 0, 0);
    }
}

// ---- The controller ---------------------------------------------------------------------------------------------------

// The clock's registers for the highest frequency at or below hertz, and that frequency; 0 when none (below the lowest).
// From the crystal over pre * n (pre 1 to 16, n 2 to 64: more n, a finer duty cycle, wins a tie).
static unsigned int find_clock(unsigned int hertz, unsigned int *value)
{
    unsigned int source = ESPIDF_XTAL_HZ;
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
    *value = ((best_n - 1u) << SPI_CLKCNT_L_S) | ((high - 1u) << SPI_CLKCNT_H_S) | ((best_n - 1u) << SPI_CLKCNT_N_S)
        | ((best_pre - 1u) << SPI_CLKDIV_PRE_S);
    return best;
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 frequency, chipsharp_i32 mode)
{
    check_bus(bus);
    check_pin(bus, sck, 0);
    check_pin(bus, tx, 1);
    check_pin(bus, rx, 2);
    unsigned int value = 0;
    unsigned int actual = frequency > 0 && (unsigned int)frequency <= FREQUENCY_MAX ? find_clock((unsigned int)frequency, &value) : 0;
    if (actual == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the " ESPIDF_CHIP_NAME " makes: "
            "it is " SPI_FREQUENCIES_TEXT ". (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // the controller's clocks: the register bus and a reset under ESP-IDF's lock, then CLK_GATE (the crystal, MST_CLK_SEL 0)
    spi_host_device_t host = bus == 0 ? SPI2_HOST : SPI3_HOST;
    PERIPH_RCC_ATOMIC()
    {
        spi_ll_enable_bus_clock(host, true);
        spi_ll_reset_register(host);
    }

    SPI(bus, SPI_CLK_GATE_REG) = SPI_CLK_EN | SPI_MST_CLK_ACTIVE;

    frequency_of[bus] = actual;
    clock_value[bus] = value;
    // CK_OUT_EDGE: the data changes on the second edge (modes 1 and 3 here: CPHA 1); CK_IDLE_EDGE: the clock idles high
    // (modes 2 and 3: CPOL 1) (spi_ll_master_set_mode)
    user_value[bus] = SPI_DOUTDIN | SPI_USR_MOSI | SPI_USR_MISO | ((mode == 1 || mode == 2) ? SPI_CK_OUT_EDGE : 0u);
    misc_value[bus] = CS_ALL_DISABLED | (mode >= 2 ? SPI_CK_IDLE_EDGE : 0u);

    // a controller (SLAVE's MODE 0), CPU transfers (no DMA), MSB first, no command, address or dummy phase
    SPI(bus, SPI_SLAVE_REG) = 0;
    SPI(bus, SPI_USER1_REG) = 0;
    SPI(bus, SPI_CTRL_REG) = 0;
    SPI(bus, SPI_DMA_CONF_REG) = SPI_BUF_AFIFO_RST | SPI_RX_AFIFO_RST;
    SPI(bus, SPI_DMA_CONF_REG) = 0;
    SPI(bus, SPI_CLOCK_REG) = clock_value[bus];
    SPI(bus, SPI_USER_REG) = user_value[bus];
    SPI(bus, SPI_MISC_REG) = misc_value[bus];
    SPI(bus, SPI_DMA_INT_ENA_REG) = 0;

    // the pins: SCK and MOSI driven (push-pull), MISO read; the idle level of SCK is the mode's (the pin is low until the
    // controller drives it, which is the idle level for modes 0 and 1; modes 2 and 3 raise it at once)
    espidf_pad(sck, 0);
    espidf_open_drain(sck, 0);
    espidf_connect_output(sck, bus == 0 ? FSPICLK_OUT_IDX : SPI3_CLK_OUT_IDX);
    espidf_pad(tx, 0);
    espidf_open_drain(tx, 0);
    espidf_connect_output(tx, bus == 0 ? FSPID_OUT_IDX : SPI3_D_OUT_IDX);
    if (rx >= 0)
    {
        espidf_pad(rx, 0);
        espidf_connect_input(rx, bus == 0 ? FSPIQ_IN_IDX : SPI3_Q_IN_IDX);
    }
}

// The tick by which a transaction of count bytes at the bus's clock has ended: twice its bits' time and a millisecond
static unsigned long long deadline_for(chipsharp_i32 bus, unsigned int count)
{
    unsigned long long bits = 8ull * count;
    return espidf_ticks() + 2ull * bits * ESPIDF_TICKS_PER_MICROSECOND * 1000000ull / frequency_of[bus]
        + 1000ull * ESPIDF_TICKS_PER_MICROSECOND;
}

// One transaction of count bytes (1 to 64): the bytes to send (zeros when send is 0), and the bytes that came in (when
// receive is not 0). 0 when the controller did not end it in time (the bytes in are not read then).
static int transact(chipsharp_i32 bus, const chipsharp_u8 *send, chipsharp_u8 *receive, unsigned int count)
{
    for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
    {
        unsigned int value = 0;
        for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
        {
            value |= (send != 0 ? (unsigned int)send[word * 4u + i] : 0u) << (8u * i);
        }

        *(volatile uint32_t *)(uintptr_t)(SPI_W0_REG(SPI_CONTROLLER(bus)) + 4u * word) = value;
    }

    unsigned long long deadline = deadline_for(bus, count);
    SPI(bus, SPI_MS_DLEN_REG) = count * 8u - 1u;
    SPI(bus, SPI_DMA_INT_CLR_REG) = SPI_TRANS_DONE_INT_CLR;
    SPI(bus, SPI_CMD_REG) = SPI_UPDATE; // the settings take effect, and the bit clears
    while ((SPI(bus, SPI_CMD_REG) & SPI_UPDATE) != 0)
    {
        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }

    SPI(bus, SPI_CMD_REG) = SPI_USR;
    while ((SPI(bus, SPI_DMA_INT_RAW_REG) & SPI_TRANS_DONE_INT_RAW) == 0)
    {
        if (espidf_ticks() > deadline)
        {
            return 0;
        }
    }

    if (receive != 0)
    {
        for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
        {
            unsigned int value = *(volatile uint32_t *)(uintptr_t)(SPI_W0_REG(SPI_CONTROLLER(bus)) + 4u * word);
            for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
            {
                receive[word * 4u + i] = (chipsharp_u8)(value >> (8u * i));
            }
        }
    }

    return 1;
}

static void run(chipsharp_i32 bus, const chipsharp_u8 *send, chipsharp_u8 *receive, chipsharp_i32 count)
{
    for (chipsharp_i32 done = 0; done < count;)
    {
        unsigned int block = (unsigned int)(count - done) < BLOCK_BYTES ? (unsigned int)(count - done) : BLOCK_BYTES;
        if (!transact(bus, send != 0 ? send + done : 0, receive != 0 ? receive + done : 0, block))
        {
            return;
        }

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
