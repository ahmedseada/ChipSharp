// ChipSharp runtime for the WCH CH32V003: ChipSharp.Hardware.Spi, the chip's SPI1 as bus 0: SCK on PC5 (pin 21), TX
// (MOSI) on PC6 (22), RX (MISO) on PC7 (23), the pins of its default mapping (DS Table 2-2; AFIO_PCFR1's SPI1_RM moves
// only NSS), either of TX and RX -1 for none (a 74HC595 sends nothing back). As controller, 8 bits a word, most
// significant bit first; modes 0 to 3; at 48 MHz / 2, 4, 8, ..., 256 (24 MHz to 187.5 kHz: CTLR1's BR, RM 13), the
// fastest at or below the frequency asked for. A chip select is the program's own pin: the controller's NSS is managed
// in software (SSM, with SSI high), so PC1, its NSS pin, stays the program's (and I2C1's SDA).
//
// Each byte goes out once the one before has (TXE), and comes back with what the device sent (RXNE); a transfer returns
// once the last bit has left (BSY clear), so the program's chip select may go up at once. SCK and TX are
// alternate-function push-pull outputs at up to 30 MHz, RX a floating input.

#include "chipsharp_hardware.h"
#include "ch32v003_chip.h"

#define PCLK_HZ 48000000u
#define FREQUENCY_MIN 187500
#define NO_PIN (-1)

#define SCK_PIN CH32V003_SPI1_SCK_PIN
#define TX_PIN CH32V003_SPI1_MOSI_PIN
#define RX_PIN CH32V003_SPI1_MISO_PIN

static u8 open;

static void check_bus(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the CH32V003 has bus 0 (SCK 21, "
            "PC5; TX 22, PC6; RX 23, PC7). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI0 is not open: call Spi.Open(0, 21, 22, 23, "
            "frequency, mode) first.", 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 hertz, chipsharp_i32 mode)
{
    check_bus(bus);
    if (sck != SCK_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the SCK pin of SPI0: on the CH32V003 it is "
            "pin 21 (PC5). (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (tx != TX_PIN && tx != NO_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the TX pin of SPI0: on the CH32V003 it is "
            "pin 22 (PC6, MOSI), or -1 for none. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN && rx != NO_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the RX pin of SPI0: on the CH32V003 it is "
            "pin 23 (PC7, MISO), or -1 for none. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the CH32V003 makes: it "
            "makes 48 MHz / 2 to 256, 24 MHz to 187500 Hz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // BR: 48 MHz / 2^(BR + 1), the first at or below the frequency
    u32 rate = 0;
    while (rate < 7u && (PCLK_HZ >> (rate + 1u)) > (u32)hertz)
    {
        rate++;
    }

    u32 enabled = ch32_interrupts_off();
    RCC_APB2PCENR |= RCC_APB2PCENR_SPI1EN_MASK;
    ch32_configure(SCK_PIN, CH32_CFG_ALTERNATE_FAST);
    if (tx != NO_PIN)
    {
        ch32_configure(TX_PIN, CH32_CFG_ALTERNATE_FAST);
    }

    if (rx != NO_PIN)
    {
        ch32_configure(RX_PIN, CH32_CFG_FLOATING);
    }

    ch32_interrupts_back(enabled);
    SPI1_CTLR1 = 0;
    SPI1_CTLR2 = 0;
    u32 settings = SPI1_CTLR1_MSTR_MASK | SPI1_CTLR1_SSM_MASK | SPI1_CTLR1_SSI_MASK | SPI1_CTLR1_BR(rate)
        | ((mode & 2) != 0 ? SPI1_CTLR1_CPOL_MASK : 0u) | ((mode & 1) != 0 ? SPI1_CTLR1_CPHA_MASK : 0u);
    SPI1_CTLR1 = settings;
    SPI1_CTLR1 = settings | SPI1_CTLR1_SPE_MASK;
    open = 1;
}

// One byte each way.
static u8 exchange(u8 value)
{
    while ((SPI1_STATR & SPI1_STATR_TXE_MASK) == 0)
    {
    }

    SPI1_DATAR = value;
    while ((SPI1_STATR & SPI1_STATR_RXNE_MASK) == 0)
    {
    }

    return (u8)SPI1_DATAR;
}

// The last byte has gone out (the bus is idle) before the program's chip select may go up.
static void finish(void)
{
    while ((SPI1_STATR & SPI1_STATR_BSY_MASK) != 0)
    {
    }
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        exchange(data[i]);
    }

    finish();
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = exchange(0);
    }

    finish();
}

void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count,
    chipsharp_u8 *read, chipsharp_i32 read_count)
{
    check_open(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure("System.ArgumentException: Spi.Transfer receives a byte for each byte it sends: it "
            "sends {0} and has room for {1}. Give it spans of the same length. (Parameter 'read')", write_count,
            read_count, 0, 0);
    }

    for (chipsharp_i32 i = 0; i < write_count; i++)
    {
        read[i] = exchange(write[i]);
    }

    finish();
}
