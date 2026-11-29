// ChipSharp runtime for the Espressif ESP32: its general-purpose SPI controllers, ChipSharp.Hardware.Spi, as a controller
// (master): 8 bits a word, most significant bit first, mode 0 to 3, the chip select the program's own pin.
//
// Freestanding, like esp32_runtime.c. Bus 0 is SPI2 (HSPI, 0x3ff64000) and bus 1 SPI3 (VSPI, 0x3ff65000) (TRM v5, chapter
// 20; SPI0 and SPI1 are the flash's). Each bus has its own pins in the IO MUX (function 1: soc/esp32 spi_pins.h,
// HSPI_IOMUX_PIN_NUM_CLK 14, _MOSI 13, _MISO 12; VSPI 18, 23 and 19) and reaches any other pin through the GPIO matrix
// (gpio_sig_map.h: HSPICLK_OUT_IDX 8, HSPIQ_IN_IDX 9 (MISO), HSPID_OUT_IDX 10 (MOSI); VSPICLK 63, VSPIQ 64, VSPID 65). On
// the DevKitC the VSPI's pins are free; the HSPI's are JTAG's, and GPIO12 is a strapping pin (MTDI: high at reset makes
// the flash's voltage 1.8 V), so a device that drives MISO at reset stops the board from starting. RX may be -1, no pin
// (MISO reads 0: the matrix's constant 0, input 0x30).
//
//   ChipSharp_Runtime_SpiOpen       Spi.Open: the controller reset, its clock from the APB at the frequency asked for (the
//                                   nearest at or below: 77 Hz to 40 MHz on the bus's IO MUX pins; through the GPIO
//                                   matrix to 13.3 MHz with an rx pin, to 20 MHz without), the mode, and the pins
//   ChipSharp_Runtime_SpiWrite      Spi.Write: the bytes out, what comes back dropped
//   ChipSharp_Runtime_SpiRead       Spi.Read: the bytes in, zeros out
//   ChipSharp_Runtime_SpiTransfer   Spi.Transfer: the bytes out and in at once
//
// How it works (TRM 20.3 and 20.4, ESP-IDF's spi_ll.h, spi_hal_iram.c and spi_master.c, CPU transfers, no DMA): a "user"
// transaction of up to 64 bytes (the 16 data registers SPI_W0-SPI_W15, byte 0 the lowest byte of W0; USER's
// USR_MISO_HIGHPART and USR_MOSI_HIGHPART 0, all 64 bytes: spi_ll_master_init) in full duplex (DOUTDIN) with no command,
// address or dummy phase, MOSI_DLEN and MISO_DLEN the number of bits less one; CMD's USR starts it and SLAVE's TRANS_DONE
// says it ended (polled, spi_ll_usr_is_done; no interrupt). A longer transfer is several transactions in a row. The mode is
// PIN's CK_IDLE_EDGE (the clock's idle level: CPOL) and USER's CK_OUT_EDGE, as spi_ll_master_set_mode pairs them (mode 0:
// 0 and 0, 1: 0 and 1, 2: 1 and 1, 3: 1 and 0). No hardware chip select (PIN's CS0_DIS, CS1_DIS, CS2_DIS).
//
// The clock is the APB over SPI_CLOCK's CLKDIV_PRE (1 to 8192) times CLKCNT_N (2 to 64), or the APB itself
// (CLK_EQU_SYSCLK), with CLKCNT_H half of N and CLKCNT_L N (an even duty cycle: spi_ll_master_cal_clock, which rounds to
// the nearest; this runtime picks the nearest at or below, as the contract has it). Through the GPIO matrix an input comes
// two APB cycles late (TRM v5.9, 20.4.2 GP-SPI Timing: "Input signals will be delayed by two clkapb clock cycles when they
// pass through the matrix. Output signals will not be delayed"; ESP-IDF's GPIO_LL_MATRIX_DELAY_NS, 25 ns, is those two
// cycles at its 80 MHz APB, and 50 ns at this runtime's 40 MHz). A full-duplex read then needs dummy cycles at APB / 2
// (the TRM's rule 1), which full duplex has none of, so a clock is at most the APB over the delay and 1 (ESP-IDF's
// spi_hal_get_freq_limit: 26.7 MHz at its 80 MHz APB): 13.3 MHz here, with MISO_DELAY_MODE 0 down to APB / 4 (rule 2).
// Without an rx pin the matrix delays nothing a transfer reads, and a bus goes to 20 MHz (APB / 2); on the IO MUX pins
// to 40 MHz (the APB itself). A faster clock asked for runs at those. When the data comes early for the clock (a slow
// clock, or the IO MUX's direct path), MISO is sampled half a clock later (CTRL2's MISO_DELAY_MODE by mode: 2, 1, 1, 2),
// as spi_hal_cal_timing and spi_hal_setup_trans have it, with USER's CK_I_EDGE set as the reset and ESP-IDF's master
// leave it (MISO_DELAY_MODE's half and whole cycles are the other way round without it: the SVD's CTRL2).
//
// A bus, pin, frequency or mode the chip does not have, or a bus used before Spi.Open stops the program with a message
// (chipsharp_hardware_failure, esp32_failures.c).

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define BUS_COUNT 2
#define FREQUENCY_MIN 77u              // the APB over 8192 * 64, 76.3 Hz, and up
#define MATRIX_DELAY_CYCLES 2u         // an input through the GPIO matrix, in APB cycles (above)
// full duplex through the matrix: the APB over the delay and 1 (above), rounded up so that find_clock takes the APB over
// 3 itself, 13333333 Hz
#define MATRIX_MAX ((ESP32_APB_HZ + MATRIX_DELAY_CYCLES) / (MATRIX_DELAY_CYCLES + 1u))
#define BLOCK_BYTES 64u
#define IO_MUX_SPI 1u                  // HSPI_FUNC_NUM, VSPI_FUNC_NUM
#define CONSTANT_ZERO 0x30u            // GPIO_FUNCn_IN_SEL_CFG's input that is always 0 (GPIO_MATRIX_CONST_ZERO_INPUT)

// A bus's registers, from its base (SPI2's and SPI3's have the same layout)
#define SPI_REG(base, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)((base) + (offset)))
#define CMD 0x00u
#define CTRL 0x08u
#define CTRL2 0x14u
#define CLOCK 0x18u
#define USER 0x1cu
#define USER1 0x20u
#define USER2 0x24u
#define MOSI_DLEN 0x28u
#define MISO_DLEN 0x2cu
#define PIN 0x34u
#define SLAVE 0x38u
#define W0 0x80u

struct spi
{
    uint32_t base;
    uint32_t clock;         // DPORT_PERIP_CLK_EN's (and _RST_EN's) bit
    signed char sck, mosi, miso;   // the IO MUX pins
    unsigned char sck_signal, miso_signal, mosi_signal;
};

static const struct spi buses[BUS_COUNT] =
{
    { SPI2_CMD_ADDRESS, DPORT_PERIP_CLK_EN_SPI2_CLK_EN_MASK, 14, 13, 12, 8, 9, 10 },
    { SPI3_CMD_ADDRESS, DPORT_PERIP_CLK_EN_SPI3_CLK_EN_MASK, 18, 23, 19, 63, 64, 65 },
};

static unsigned int frequency_of[BUS_COUNT]; // the clock a bus runs at, once it is open, else 0

// ---- Mistakes in the program ---------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the ESP32 has bus 0 (SPI2, "
            "HSPI) and bus 1 (SPI3, VSPI). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_pins(chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx)
{
    if (!esp32_output_pin(sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCK pin: SCK is any pin that can drive, "
            "GPIO 0-19, 21-23, 25-27, 32 or 33. (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (!esp32_output_pin(tx) || tx == sck)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a TX pin: TX (MOSI) is any pin that can "
            "drive, GPIO 0-19, 21-23, 25-27, 32 or 33, but SCK. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != -1 && (chipsharp_esp32_pad(rx) == 0 || rx == sck || rx == tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an RX pin: RX (MISO) is any pin of GPIO 0-19, "
            "21-23, 25-27 or 32-39 but SCK and TX, or -1 for none. (Parameter 'rx')", rx, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (frequency_of[bus] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open: call Spi.Open({0}, sck, tx, rx, "
            "frequency, mode) first.", bus, 0, 0, 0);
    }
}

// ---- The controller ---------------------------------------------------------------------------------------------------

// The clock's register for the highest frequency at or below hertz, and that frequency; 0 when none (below the lowest).
// The APB itself at its frequency, else the APB over pre * n (pre 1 to 8192, n 2 to 64: more n, a finer duty cycle, wins a
// tie).
static unsigned int find_clock(unsigned int hertz, uint32_t *value)
{
    if (hertz >= ESP32_APB_HZ)
    {
        *value = SPI2_CLOCK_CLK_EQU_SYSCLK_MASK;
        return ESP32_APB_HZ;
    }

    unsigned int best = 0, best_pre = 0, best_n = 0;
    for (unsigned int n = 2; n <= 64; n++)
    {
        unsigned int pre = (ESP32_APB_HZ + n * hertz - 1u) / (n * hertz); // the smallest pre whose clock is not above hertz
        if (pre < 1u)
        {
            pre = 1u;
        }

        if (pre > 8192u)
        {
            continue;
        }

        unsigned int clock = ESP32_APB_HZ / (pre * n);
        if (clock <= hertz && clock >= best)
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
    *value = SPI2_CLOCK_CLKCNT_L(best_n - 1u) | SPI2_CLOCK_CLKCNT_H(high - 1u) | SPI2_CLOCK_CLKCNT_N(best_n - 1u)
        | SPI2_CLOCK_CLKDIV_PRE(best_pre - 1u);
    return best;
}

// CTRL2's MISO_DELAY_MODE for the clock and the pins (spi_hal_cal_timing and spi_hal_setup_trans): the input comes two
// APB cycles late through the matrix, none on the IO MUX; when that is a quarter of a clock or less, MISO is sampled half
// a clock later, by mode (so through the matrix MISO_DELAY_MODE is 0 at APB / 4 and faster, the TRM's rule 2, and the
// mode's from APB / 8, its rule 3).
static uint32_t miso_delay(unsigned int clock, int iomux, chipsharp_i32 mode)
{
    unsigned int delay_cycles = iomux ? 0u : MATRIX_DELAY_CYCLES;
    unsigned int clock_cycles = ESP32_APB_HZ / clock;
    if (delay_cycles * 4u > clock_cycles)
    {
        return 0;
    }

    return SPI2_CTRL2_MISO_DELAY_MODE(mode == 0 || mode == 3 ? 2u : 1u);
}

// A pin of the bus on its own IO MUX function (an output's driver and an input's path the IO MUX's, not the matrix's).
static void select_spi(chipsharp_i32 pin)
{
    esp32_select(chipsharp_esp32_pad(pin), IO_MUX_SPI, 0);
    esp32_open_drain(pin, 0);
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 frequency, chipsharp_i32 mode)
{
    check_bus(bus);
    check_pins(sck, tx, rx);
    const struct spi *spi = &buses[bus];
    int iomux = sck == spi->sck && tx == spi->mosi && (rx == -1 || rx == spi->miso);
    unsigned int highest = iomux ? ESP32_APB_HZ : rx >= 0 ? MATRIX_MAX : ESP32_APB_HZ / 2u;
    uint32_t clock_value = 0;
    unsigned int asked = frequency > 0 && (unsigned int)frequency > highest ? highest : (unsigned int)frequency;
    unsigned int actual = frequency >= (chipsharp_i32)FREQUENCY_MIN && frequency <= (chipsharp_i32)ESP32_APB_HZ
        ? find_clock(asked, &clock_value) : 0;
    if (actual == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the ESP32 makes: it is "
            "from 77 to 40000000 Hz (40000000 on the bus's own pins; through the GPIO matrix 13333333 with an rx pin, 20000000 "
            "without). "
            "(Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // the peripheral's clock and a reset (spi_ll_enable_bus_clock, spi_ll_reset_register)
    uint32_t base = spi->base;
    esp32_peripheral_reset(spi->clock);
    frequency_of[bus] = actual;

    // a controller (SLAVE's MODE 0, its interrupts off), CPU transfers, MSB first, one line, no command, address or dummy
    // phase (USER2's command length 0 too), full duplex; the mode's CK_OUT_EDGE and CK_IDLE_EDGE; no chip select
    SPI_REG(base, SLAVE) = 0;
    SPI_REG(base, CTRL) = 0;
    SPI_REG(base, CTRL2) = miso_delay(actual, iomux, mode);
    SPI_REG(base, CLOCK) = clock_value;
    SPI_REG(base, USER1) = 0;
    SPI_REG(base, USER2) = 0;
    SPI_REG(base, USER) = SPI2_USER_DOUTDIN_MASK | SPI2_USER_USR_MOSI_MASK | SPI2_USER_USR_MISO_MASK
        | SPI2_USER_CK_I_EDGE_MASK | (mode == 1 || mode == 2 ? SPI2_USER_CK_OUT_EDGE_MASK : 0u);
    SPI_REG(base, PIN) = SPI2_PIN_CS0_DIS_MASK | SPI2_PIN_CS1_DIS_MASK | SPI2_PIN_CS2_DIS_MASK
        | (mode >= 2 ? SPI2_PIN_CK_IDLE_EDGE_MASK : 0u);

    // the pins: SCK and MOSI driven (push-pull), MISO read; the clock's idle level is the controller's from now on
    unsigned int ps = esp32_interrupts_off();
    if (iomux)
    {
        // ESP-IDF's bus_iomux_pins_set: the IO MUX function, and the input signal from the IO MUX (SIG_IN_SEL 0)
        select_spi(sck);
        select_spi(tx);
        if (rx >= 0)
        {
            select_spi(rx);
            ESP32_IN_SEL(spi->miso_signal) = 0;
        }
        else
        {
            ESP32_IN_SEL(spi->miso_signal) = CONSTANT_ZERO | ESP32_IN_SEL_MATRIX;
        }
    }
    else
    {
        esp32_select(chipsharp_esp32_pad(sck), ESP32_IO_MUX_GPIO, 0);
        esp32_open_drain(sck, 0);
        esp32_connect_output(sck, spi->sck_signal);
        esp32_select(chipsharp_esp32_pad(tx), ESP32_IO_MUX_GPIO, 0);
        esp32_open_drain(tx, 0);
        esp32_connect_output(tx, spi->mosi_signal);
        if (rx >= 0)
        {
            esp32_select(chipsharp_esp32_pad(rx), ESP32_IO_MUX_GPIO, 0);
            esp32_connect_input(rx, spi->miso_signal);
        }
        else
        {
            ESP32_IN_SEL(spi->miso_signal) = CONSTANT_ZERO | ESP32_IN_SEL_MATRIX;
        }
    }

    esp32_interrupts_back(ps);
}

// One transaction of count bytes (1 to 64): the bytes to send (zeros when send is 0), and the bytes that came in (when
// receive is not 0).
static void transact(uint32_t base, const chipsharp_u8 *send, chipsharp_u8 *receive, unsigned int count)
{
    for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
    {
        unsigned int value = 0;
        for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
        {
            value |= (send != 0 ? (unsigned int)send[word * 4u + i] : 0u) << (8u * i);
        }

        SPI_REG(base, W0 + 4u * word) = value;
    }

    SPI_REG(base, MOSI_DLEN) = count * 8u - 1u;
    SPI_REG(base, MISO_DLEN) = count * 8u - 1u;
    SPI_REG(base, SLAVE) = 0; // TRANS_DONE cleared (spi_ll_clear_int_stat)
    SPI_REG(base, CMD) = SPI2_CMD_USR_MASK;
    while ((SPI_REG(base, SLAVE) & SPI2_SLAVE_TRANS_DONE_MASK) == 0)
    {
    }

    if (receive != 0)
    {
        for (unsigned int word = 0; word < (count + 3u) / 4u; word++)
        {
            unsigned int value = SPI_REG(base, W0 + 4u * word);
            for (unsigned int i = 0; i < 4u && word * 4u + i < count; i++)
            {
                receive[word * 4u + i] = (chipsharp_u8)(value >> (8u * i));
            }
        }
    }
}

static void run(chipsharp_i32 bus, const chipsharp_u8 *send, chipsharp_u8 *receive, chipsharp_i32 count)
{
    uint32_t base = buses[bus].base;
    for (chipsharp_i32 done = 0; done < count;)
    {
        unsigned int block = (unsigned int)(count - done) < BLOCK_BYTES ? (unsigned int)(count - done) : BLOCK_BYTES;
        transact(base, send != 0 ? send + done : 0, receive != 0 ? receive + done : 0, block);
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
