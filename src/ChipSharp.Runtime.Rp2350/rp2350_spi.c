// ChipSharp runtime for the Raspberry Pi RP2350: the two SPI controllers (ARM's PL022, the RP2040's: datasheet 12.3),
// ChipSharp.Hardware.Spi. rp2040_spi.c at the RP2350's addresses (SPI0 at 0x40080000, SPI1 0x8000 above) and clk_peri
// (150 MHz), with the messages of armv7m_console_failures.c's chipsharp_hardware_failure.
//
// The set-up and the transfers follow pico-sdk's spi_init, spi_set_baudrate and spi_write_read_blocking; the program's C#
// (ChipSharp.Library's Spi) hands each span over as its first byte and its length.
//
//   ChipSharp_Runtime_SpiOpen       Spi.Open: the controller taken out of reset as the bus's controller (master), 8-bit
//                                   frames, most significant bit first, in the SPI mode asked for, its clock the nearest
//                                   clk_peri (150 MHz) / (an even prescale of 2 to 254 x a divisor of 1 to 256) at or below
//                                   the frequency asked for; its SCK, TX and RX pins connected to it (function 1). Chip
//                                   select is the program's own pin.
//   ChipSharp_Runtime_SpiWrite      Spi.Write: sends, and drops what comes back
//   ChipSharp_Runtime_SpiRead       Spi.Read: receives, sending zeros
//   ChipSharp_Runtime_SpiTransfer   Spi.Transfer: both, as many bytes each way
//
// Each returns when the last byte has come back, that is once the last bit has left, so that the program may drive its
// chip select (or a shift register's latch) high right after. No more than the receive FIFO's 8 bytes are on their way
// at once, so that none is lost while an interrupt handler runs. A bus, pin, frequency or mode the chip does not have,
// or a bus that is not open, stops the program with a message.

#include "rp2350_chip.h"

#define SSPCR0 0x000u
#define SSPCR1 0x004u
#define SSPDR 0x008u
#define SSPSR 0x00cu
#define SSPCPSR 0x010u
#define SSPICR 0x020u

#define CR0_8_BITS 7u          // DSS: frames of 8 bits; FRF 0: Motorola SPI
#define CR0_CPOL (1u << 6)     // SPO: the clock high when idle
#define CR0_CPHA (1u << 7)     // SPH: bits read on the clock's second edge
#define CR0_DIVISOR_SHIFT 8    // SCR: the divisor less 1
#define CR1_ENABLE (1u << 1)   // SSE; MS 0: the controller
#define SR_TX_NOT_FULL (1u << 1)
#define SR_RX_NOT_EMPTY (1u << 2)
#define ICR_RX_OVERRUN 1u
#define FIFO_DEPTH 8u

#define BUS_COUNT 2
// clk_peri / (254 * 256), 2307 Hz, rounded up; clk_peri / 2
#define LOWEST_FREQUENCY 2400
#define HIGHEST_FREQUENCY 75000000
#define NO_PIN (-1)

// The roles of a pin in function 1, GPIO number modulo 4 (CSn, the controller's own chip select, is not used).
#define ROLE_RX 0
#define ROLE_SCK 2
#define ROLE_TX 3

// Whether each bus is open.
static u32 is_open[BUS_COUNT];

// ---- Buses and pins ----------------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the RP2350 has bus 0 and bus 1 "
            "(SPI0 and SPI1). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// Function 1 of GPIO 0-7 and 16-23 is SPI0's, of GPIO 8-15 and 24-29 SPI1's: RX, CSn, SCK and TX by turns (datasheet
// 9.4, Table 677, as on the RP2040).
static int is_pin(chipsharp_i32 pin, chipsharp_i32 bus, chipsharp_i32 role)
{
    return RP2350_IS_PIN(pin) && ((pin >> 3) & 1) == bus && (pin & 3) == role;
}

// A pin of the role, or (TX and RX, which may be left out) -1 for none.
static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, chipsharp_i32 role)
{
    if (is_pin(pin, bus, role) || (role != ROLE_SCK && pin == NO_PIN))
    {
        return;
    }

    if (role == ROLE_SCK)
    {
        chipsharp_hardware_failure(bus == 0
            ? "System.ArgumentException: GPIO {0} is not an SCK pin of SPI0: its SCK pins are GPIO 2, 6, 18 and 22. "
              "(Parameter 'sck')"
            : "System.ArgumentException: GPIO {0} is not an SCK pin of SPI1: its SCK pins are GPIO 10, 14 and 26. "
              "(Parameter 'sck')", pin, 0, 0, 0);
    }

    if (role == ROLE_TX)
    {
        chipsharp_hardware_failure(bus == 0
            ? "System.ArgumentException: GPIO {0} is not a TX pin of SPI0: its TX pins are GPIO 3, 7, 19 and 23 (-1 for "
              "none). (Parameter 'tx')"
            : "System.ArgumentException: GPIO {0} is not a TX pin of SPI1: its TX pins are GPIO 11, 15 and 27 (-1 for "
              "none). (Parameter 'tx')", pin, 0, 0, 0);
    }

    chipsharp_hardware_failure(bus == 0
        ? "System.ArgumentException: GPIO {0} is not an RX pin of SPI0: its RX pins are GPIO 0, 4, 16 and 20 (-1 for "
          "none). (Parameter 'rx')"
        : "System.ArgumentException: GPIO {0} is not an RX pin of SPI1: its RX pins are GPIO 8, 12, 24 and 28 (-1 for "
          "none). (Parameter 'rx')", pin, 0, 0, 0);
}

// The bus's registers, once the program has opened it.
static u32 opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (!is_open[bus])
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open: call Spi.Open({0}, sck, tx, rx, "
            "frequency, mode) first.", bus, 0, 0, 0);
    }

    return RP2350_SPI_BASE(bus);
}

// Connects the pad to the controller; -1 is no pin.
static void connect(chipsharp_i32 pin)
{
    if (pin != NO_PIN)
    {
        rp2350_select_function(pin, FUNCTION_SPI);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 frequency, chipsharp_i32 mode)
{
    check_bus(bus);
    check_pin(bus, sck, ROLE_SCK);
    check_pin(bus, tx, ROLE_TX);
    check_pin(bus, rx, ROLE_RX);
    if (frequency < LOWEST_FREQUENCY || frequency > HIGHEST_FREQUENCY)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the RP2350 makes: it is "
            "from 2400 to 75000000 Hz. (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // as pico-sdk's spi_set_baudrate finds them, but worked out rather than searched for: the smallest even prescale
    // with clk_peri < prescale * 256 * frequency, then the largest divisor (1 to 256) with
    // clk_peri / (prescale * (divisor - 1)) > frequency, in whole numbers as it divides
    u32 wanted = (u32)frequency;
    u32 prescale = RP2350_CLK_PERI_HZ / 256u / wanted + 1u;
    prescale += prescale & 1u;
    u32 divisor = RP2350_CLK_PERI_HZ / (prescale * (wanted + 1u)) + 1u;
    if (divisor > 256u)
    {
        divisor = 256u;
    }

    u32 base = RP2350_SPI_BASE(bus);
    rp2350_reset(RESET_SPI0 << bus);
    REG(base + SSPCR1) = 0;
    REG(base + SSPCPSR) = prescale;
    REG(base + SSPCR0) = ((divisor - 1u) << CR0_DIVISOR_SHIFT) | ((mode & 1) != 0 ? CR0_CPHA : 0u)
        | ((mode & 2) != 0 ? CR0_CPOL : 0u) | CR0_8_BITS;
    REG(base + SSPCR1) = CR1_ENABLE;
    connect(sck);
    connect(tx);
    connect(rx);
    is_open[bus] = 1;
}

// ---- Transfers ---------------------------------------------------------------------------------------------------

// Sends count bytes, from write (zeros when it is null), and receives as many, into read (dropped when it is null).
// Every byte sent brings one back, so when the last has come the bus is idle. read may be write: a byte is read into its
// place only after it has been sent.
static void transfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_u8 *read, u32 count)
{
    u32 base = opened(bus);
    while (REG(base + SSPSR) & SR_RX_NOT_EMPTY)
    {
        (void)REG(base + SSPDR);
    }

    u32 sent = 0;
    u32 received = 0;
    while (received < count)
    {
        if (sent < count && sent - received < FIFO_DEPTH && (REG(base + SSPSR) & SR_TX_NOT_FULL))
        {
            REG(base + SSPDR) = write != 0 ? write[sent] : 0u;
            sent++;
        }

        if (REG(base + SSPSR) & SR_RX_NOT_EMPTY)
        {
            chipsharp_u8 value = (chipsharp_u8)REG(base + SSPDR);
            if (read != 0)
            {
                read[received] = value;
            }

            received++;
        }
    }

    REG(base + SSPICR) = ICR_RX_OVERRUN;
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    transfer(bus, data, 0, count > 0 ? (u32)count : 0u);
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    transfer(bus, 0, data, count > 0 ? (u32)count : 0u);
}

void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count,
    chipsharp_u8 *read, chipsharp_i32 read_count)
{
    opened(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure("System.ArgumentException: Spi.Transfer receives a byte for each byte it sends: write "
            "has {0} bytes and read {1}. (Parameter 'read')", write_count, read_count, 0, 0);
    }

    transfer(bus, write, read, write_count > 0 ? (u32)write_count : 0u);
}
