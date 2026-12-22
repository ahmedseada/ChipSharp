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
//
// The classic ESP32's SPI (Wi-Fi wave 2, piece E2b) is the freestanding esp32 runtime's esp32_spi.c on ESP-IDF, under
// CONFIG_IDF_TARGET_ESP32 below (its own section says how); the S3's lines are as they were.
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv") run the S3's lines with their own data under
// CONFIG_IDF_TARGET_ARCH_RISCV, the freestanding layer's espressif_spi.c with esp32c3_chip.h's, esp32c6_chip.h's and
// esp32c5_chip.h's: one bus, 0, GP-SPI2 (the chips' only general-purpose SPI controller: spi_reg.h's REG_SPI_BASE, "only
// one GPSPI"), its pins through the GPIO matrix (FSPICLK, FSPIQ, FSPID: gpio_sig_map.h, the C3's and the C6's 63, 64 and 65,
// the C5's 56, 57 and 58), the same registers (spi_reg.h's SPI_..._REG(2)), the crystal over pre * n: 39062 Hz to 20 MHz
// with the 40 MHz crystal, 46875 Hz to 26 MHz asked (24 MHz made) with the C5's 48 MHz, as the freestanding builds say. The
// C6's and the C5's function clock is PCR's: on there and the crystal chosen through ESP-IDF's LL (spi_ll_enable_clock,
// spi_ll_set_clk_source); the C3's is CLK_GATE's own MST_CLK_SEL, as the S3's.

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_private/periph_ctrl.h"
#include "soc/soc.h"
#include "soc/gpio_sig_map.h"
#include "soc/spi_reg.h"
#include "hal/spi_ll.h"
#include "espidf_peripherals.h"
#if CONFIG_IDF_TARGET_ESP32
#include "soc/gpio_pins.h"
#endif

#if CONFIG_IDF_TARGET_ESP32

// ---- The ESP32: esp32_spi.c on ESP-IDF (Wi-Fi wave 2, piece E2b) -------------------------------------------------------
//
// The freestanding esp32 runtime's SPI (that file says how it works), with its pins, behaviour and messages: bus 0 is SPI2
// (HSPI), bus 1 SPI3 (VSPI) (soc/esp32/register/soc/spi_reg.h REG_SPI_BASE(2) and (3)); each on its own IO MUX pins
// (function 1: soc/esp32/include/soc/spi_pins.h, HSPI 14, 13, 12; VSPI 18, 23, 19), its inputs read from the IO MUX, or on
// any other pins through the GPIO matrix (HSPICLK_OUT_IDX 8, HSPIQ_IN_IDX 9, HSPID_OUT_IDX 10; VSPICLK 63, VSPIQ 64, VSPID
// 65: gpio_sig_map.h); RX may be -1 (MISO reads the matrix's constant 0, GPIO_MATRIX_CONST_ZERO_INPUT); user transactions
// of up to 64 bytes in full duplex, SLAVE's TRANS_DONE polled; the mode in PIN's CK_IDLE_EDGE and USER's CK_OUT_EDGE; no
// hardware chip select. The registers are spi_reg.h's; the clock and reset under ESP-IDF's lock (spi_ll_enable_bus_clock
// and spi_ll_reset_register in PERIPH_RCC_ATOMIC).
//
// The clock: the APB, 80 MHz under ESP-IDF (espidf_peripherals.h; the freestanding build's 40), over SPI_CLOCK's
// CLKDIV_PRE (1 to 8192) times CLKCNT_N (2 to 64), the nearest at or below the frequency asked for: from 153 Hz (the APB
// over 8192 * 64, where the freestanding build's slowest is 77: a constant below it in a Wifi program is a problem for
// chipsharp check, EspIdfRules, the block's "spi" in targets/chip/esp32.json) to 40 MHz on the bus's own pins (the APB over
// 2), and through the GPIO matrix the freestanding build's highest, 13333333 Hz with an rx pin and 20 MHz without (the APB
// over 6 and 4: an input through the matrix comes two APB cycles late, 25 ns at 80 MHz, ESP-IDF's GPIO_LL_MATRIX_DELAY_NS,
// so the APB over the delay and 1, 26.7 MHz, is ESP-IDF's highest there, spi_hal_get_freq_limit; these stay below it).
// MISO is sampled half a clock later when the delay is a quarter of a clock or less (CTRL2's MISO_DELAY_MODE by mode, as
// esp32_spi.c's miso_delay). A transaction that has not ended within twice its bits' time and a millisecond is given up,
// and the transfer with it, as on the S3 (the freestanding build waits without a limit).

#define BUS_COUNT 2
#define FREQUENCY_MIN 153u             // the APB over 8192 * 64, 152.6 Hz, and up
#define FREQUENCY_MAX 40000000u        // the freestanding build's most, the APB over 2 here
#define MATRIX_DELAY_CYCLES 2u         // an input through the GPIO matrix, in APB cycles (above)
#define MATRIX_MAX 13333333u           // full duplex through the matrix: the freestanding build's, the APB over 6
#define MATRIX_NO_RX_MAX 20000000u     // through the matrix without an rx pin: the APB over 4
#define BLOCK_BYTES 64u
#define IO_MUX_SPI 1u                  // HSPI_FUNC_NUM, VSPI_FUNC_NUM

// The bus's register: spi_reg.h's SPI_..._REG(i) of its controller, SPI2 or SPI3
#define SPI_CONTROLLER(bus) ((bus) + 2)
#define SPI(bus, reg) (*(volatile uint32_t *)(uintptr_t)(reg(SPI_CONTROLLER(bus))))

struct spi
{
    signed char sck, mosi, miso;   // the IO MUX pins
    unsigned char sck_signal, miso_signal, mosi_signal;
};

static const struct spi buses[BUS_COUNT] =
{
    { 14, 13, 12, HSPICLK_OUT_IDX, HSPIQ_IN_IDX, HSPID_OUT_IDX },
    { 18, 23, 19, VSPICLK_OUT_IDX, VSPIQ_IN_IDX, VSPID_OUT_IDX },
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
    if (!espidf_is_output_pin(sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCK pin: SCK is any pin that can drive, "
            "GPIO 0-19, 21-23, 25-27, 32 or 33. (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (!espidf_is_output_pin(tx) || tx == sck)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a TX pin: TX (MOSI) is any pin that can "
            "drive, GPIO 0-19, 21-23, 25-27, 32 or 33, but SCK. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != -1 && (!espidf_is_pin(rx) || rx == sck || rx == tx))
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
// The APB over pre * n (pre 1 to 8192, n 2 to 64: more n, a finer duty cycle, wins a tie): esp32_spi.c's find_clock.
static unsigned int find_clock(unsigned int hertz, uint32_t *value)
{
    unsigned int best = 0, best_pre = 0, best_n = 0;
    for (unsigned int n = 2; n <= 64; n++)
    {
        unsigned int pre = (ESPIDF_APB_HZ + n * hertz - 1u) / (n * hertz); // the smallest pre whose clock is not above hertz
        if (pre < 1u)
        {
            pre = 1u;
        }

        if (pre > 8192u)
        {
            continue;
        }

        unsigned int clock = ESPIDF_APB_HZ / (pre * n);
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
    *value = ((best_n - 1u) << SPI_CLKCNT_L_S) | ((high - 1u) << SPI_CLKCNT_H_S) | ((best_n - 1u) << SPI_CLKCNT_N_S)
        | ((best_pre - 1u) << SPI_CLKDIV_PRE_S);
    return best;
}

// CTRL2's MISO_DELAY_MODE for the clock and the pins (esp32_spi.c's miso_delay: spi_hal_cal_timing and
// spi_hal_setup_trans): the input two APB cycles late through the matrix, none on the IO MUX; when that is a quarter of a
// clock or less, MISO sampled half a clock later, by mode.
static uint32_t miso_delay(unsigned int clock, int iomux, chipsharp_i32 mode)
{
    unsigned int delay_cycles = iomux ? 0u : MATRIX_DELAY_CYCLES;
    unsigned int clock_cycles = ESPIDF_APB_HZ / clock;
    if (delay_cycles * 4u > clock_cycles)
    {
        return 0;
    }

    return (mode == 0 || mode == 3 ? 2u : 1u) << SPI_MISO_DELAY_MODE_S;
}

// A pin of the bus on its own IO MUX function (an output's driver and an input's path the IO MUX's, not the matrix's).
static void select_spi(chipsharp_i32 pin)
{
    espidf_pad(pin, 0);
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, IO_MUX_SPI);
    espidf_open_drain(pin, 0);
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 frequency, chipsharp_i32 mode)
{
    check_bus(bus);
    check_pins(sck, tx, rx);
    const struct spi *spi = &buses[bus];
    int iomux = sck == spi->sck && tx == spi->mosi && (rx == -1 || rx == spi->miso);
    unsigned int highest = iomux ? FREQUENCY_MAX : rx >= 0 ? MATRIX_MAX : MATRIX_NO_RX_MAX;
    uint32_t clock_value = 0;
    unsigned int asked = frequency > 0 && (unsigned int)frequency > highest ? highest : (unsigned int)frequency;
    unsigned int actual = frequency >= (chipsharp_i32)FREQUENCY_MIN && frequency <= (chipsharp_i32)FREQUENCY_MAX
        ? find_clock(asked, &clock_value) : 0;
    if (actual == 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the ESP32 makes: it is "
            "from 153 to 40000000 Hz (40000000 on the bus's own pins; through the GPIO matrix 13333333 with an rx pin, 20000000 "
            "without). "
            "(Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // the controller's clock and a reset under ESP-IDF's lock
    spi_host_device_t host = bus == 0 ? SPI2_HOST : SPI3_HOST;
    PERIPH_RCC_ATOMIC()
    {
        spi_ll_enable_bus_clock(host, true);
        spi_ll_reset_register(host);
    }

    frequency_of[bus] = actual;

    // a controller (SLAVE's MODE 0, its interrupts off), CPU transfers, MSB first, one line, no command, address or dummy
    // phase, full duplex; the mode's CK_OUT_EDGE and CK_IDLE_EDGE; no chip select (esp32_spi.c's values)
    SPI(bus, SPI_SLAVE_REG) = 0;
    SPI(bus, SPI_CTRL_REG) = 0;
    SPI(bus, SPI_CTRL2_REG) = miso_delay(actual, iomux, mode);
    SPI(bus, SPI_CLOCK_REG) = clock_value;
    SPI(bus, SPI_USER1_REG) = 0;
    SPI(bus, SPI_USER2_REG) = 0;
    SPI(bus, SPI_USER_REG) = SPI_DOUTDIN | SPI_USR_MOSI | SPI_USR_MISO | SPI_CK_I_EDGE
        | (mode == 1 || mode == 2 ? SPI_CK_OUT_EDGE : 0u);
    SPI(bus, SPI_PIN_REG) = SPI_CS0_DIS | SPI_CS1_DIS | SPI_CS2_DIS | (mode >= 2 ? SPI_CK_IDLE_EDGE : 0u);

    // the pins: SCK and MOSI driven (push-pull), MISO read; the clock's idle level is the controller's from now on
    unsigned int ps = espidf_interrupts_off();
    if (iomux)
    {
        // ESP-IDF's bus_iomux_pins_set: the IO MUX function, and the input signal from the IO MUX (SIG_IN_SEL 0)
        select_spi(sck);
        select_spi(tx);
        if (rx >= 0)
        {
            select_spi(rx);
            GPIO.func_in_sel_cfg[spi->miso_signal].val = 0;
        }
        else
        {
            GPIO.func_in_sel_cfg[spi->miso_signal].val = GPIO_MATRIX_CONST_ZERO_INPUT | ESPIDF_IN_SEL_MATRIX;
        }
    }
    else
    {
        espidf_pad(sck, 0);
        espidf_open_drain(sck, 0);
        espidf_connect_output(sck, spi->sck_signal);
        gpio_ll_output_enable(&GPIO, (uint32_t)sck);
        espidf_pad(tx, 0);
        espidf_open_drain(tx, 0);
        espidf_connect_output(tx, spi->mosi_signal);
        gpio_ll_output_enable(&GPIO, (uint32_t)tx);
        if (rx >= 0)
        {
            espidf_pad(rx, 0);
            espidf_connect_input(rx, spi->miso_signal);
        }
        else
        {
            GPIO.func_in_sel_cfg[spi->miso_signal].val = GPIO_MATRIX_CONST_ZERO_INPUT | ESPIDF_IN_SEL_MATRIX;
        }
    }

    espidf_interrupts_back(ps);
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

    unsigned long long bits = 8ull * count;
    unsigned long long deadline = espidf_ticks() + 2ull * bits * ESPIDF_TICKS_PER_MICROSECOND * 1000000ull / frequency_of[bus]
        + 1000ull * ESPIDF_TICKS_PER_MICROSECOND;
    SPI(bus, SPI_MOSI_DLEN_REG) = count * 8u - 1u;
    SPI(bus, SPI_MISO_DLEN_REG) = count * 8u - 1u;
    SPI(bus, SPI_SLAVE_REG) = 0; // TRANS_DONE cleared (spi_ll_clear_int_stat)
    SPI(bus, SPI_CMD_REG) = SPI_USR;
    while ((SPI(bus, SPI_SLAVE_REG) & SPI_TRANS_DONE) == 0)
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

#else

#define BLOCK_BYTES 64u

#if CONFIG_IDF_TARGET_ARCH_RISCV
// The RISC-V chips' one bus, GP-SPI2, and the texts of the freestanding builds' messages (esp32c3_chip.h, esp32c6_chip.h,
// esp32c5_chip.h: ESP_SPI_FREQUENCY_MAX, ESP_SPI_FREQUENCIES_TEXT, ESP_SPI_BUSES_TEXT, ESP_SPI_NAME, ESP_SPI_BUS_NAME,
// ESP_SPI_NUMBER); SPI_CONTROLLER is GP-SPI2's number in spi_reg.h's SPI_..._REG(i)
#define BUS_COUNT 1
#if CONFIG_IDF_TARGET_ESP32C5
#define FREQUENCY_MAX 26000000u
#define SPI_FREQUENCIES_TEXT "from 46875 to 26000000 Hz with the 48 MHz crystal"
#else
#define FREQUENCY_MAX 20000000u
#define SPI_FREQUENCIES_TEXT "from 39062 to 20000000 Hz with the 40 MHz crystal"
#endif
#define SPI_BUSES_TEXT "bus 0 (SPI2, the general-purpose one)"
#define SPI_NAME(n) "SPI2"
#define SPI_CONTROLLER(bus) 2
#define SPI_BUS_NAME(n) "SPI0"
#define SPI_NUMBER(n) "0"
#define SPI_HOST_OF(bus) SPI2_HOST
#define SCK_SIGNAL(bus) FSPICLK_OUT_IDX
#define MOSI_SIGNAL(bus) FSPID_OUT_IDX
#define MISO_SIGNAL(bus) FSPIQ_IN_IDX
#else
#define BUS_COUNT 2
#define FREQUENCY_MAX 20000000u

// The texts of the freestanding S3's messages (esp32s3_chip.h: ESP_SPI_FREQUENCIES_TEXT, ESP_SPI_BUSES_TEXT, ESP_SPI_NAME,
// ESP_SPI_CONTROLLER, ESP_SPI_BUS_NAME, ESP_SPI_NUMBER)
#define SPI_FREQUENCIES_TEXT "from 39063 to 20000000 Hz, the 40 MHz crystal over 1024 to over 2"
#define SPI_BUSES_TEXT "buses 0 (SPI2, FSPI) and 1 (SPI3)"
#define SPI_NAME(n) "SPI{" #n "}"
#define SPI_CONTROLLER(bus) ((bus) + 2)
#define SPI_BUS_NAME(n) "SPI bus {" #n "}"
#define SPI_NUMBER(n) "{" #n "}"
// each bus's controller for ESP-IDF's LL, and its GPIO matrix signals
#define SPI_HOST_OF(bus) ((bus) == 0 ? SPI2_HOST : SPI3_HOST)
#define SCK_SIGNAL(bus) ((bus) == 0 ? FSPICLK_OUT_IDX : SPI3_CLK_OUT_IDX)
#define MOSI_SIGNAL(bus) ((bus) == 0 ? FSPID_OUT_IDX : SPI3_D_OUT_IDX)
#define MISO_SIGNAL(bus) ((bus) == 0 ? FSPIQ_IN_IDX : SPI3_Q_IN_IDX)
#endif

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

// Role 0 SCK, 1 TX, 2 RX (which may be -1). The messages are the freestanding build's (espressif_spi.c's check_pin):
// the two builds say the same.
static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, int role)
{
    if (pin >= -1 && pin < SOC_GPIO_PIN_COUNT && (pin >= 0 || role == 2) && (pin < 0 || espidf_is_pin(pin)))
    {
        return;
    }

    chipsharp_hardware_failure(role == 0
        ? "System.ArgumentException: GPIO {0} is not an SCK pin: " SPI_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
            "(Parameter 'sck')"
        : role == 1
        ? "System.ArgumentException: GPIO {0} is not a TX pin: " SPI_NAME(1) " can use " ESPIDF_PINS_TEXT ". "
            "(Parameter 'tx')"
        : "System.ArgumentException: GPIO {0} is not an RX pin: " SPI_NAME(1) " can use " ESPIDF_PINS_TEXT
            ", or -1 for none. (Parameter 'rx')",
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
    spi_host_device_t host = SPI_HOST_OF(bus);
    PERIPH_RCC_ATOMIC()
    {
        spi_ll_enable_bus_clock(host, true);
        spi_ll_reset_register(host);
    }

#if CONFIG_IDF_TARGET_ESP32C6 || CONFIG_IDF_TARGET_ESP32C5
    // the C6's and the C5's function clock, PCR's SPI2_CLKM_CONF: on, from the crystal
    spi_ll_enable_clock(host, true);
    spi_ll_set_clk_source(&GPSPI2, SPI_CLK_SRC_XTAL);
#endif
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
    espidf_connect_output(sck, SCK_SIGNAL(bus));
    espidf_pad(tx, 0);
    espidf_open_drain(tx, 0);
    espidf_connect_output(tx, MOSI_SIGNAL(bus));
    if (rx >= 0)
    {
        espidf_pad(rx, 0);
        espidf_connect_input(rx, MISO_SIGNAL(bus));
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

#endif
