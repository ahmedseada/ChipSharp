// ChipSharp runtime for the STM32F411CE: ChipSharp.Hardware.Spi, the chip's SPI1 as bus 0: SCK on PA5 (pin 5), TX (MOSI)
// on PA7 (7), RX (MISO) on PA6 (6), their AF5 (DS10314 Table 9), either of TX and RX -1 for none (a 74HC595 sends
// nothing back). As controller, 8 bits a word, most significant bit first; modes 0 to 3; at 96 MHz / 2, 4, ..., 256
// (48 MHz, under DS10314 Table 60's 50 MHz for SPI1 as a full-duplex controller at 3.0-3.6 V, to 375 kHz: CR1's BR,
// RM0383 20.5.1), the fastest at or below the frequency asked for. A chip select is the program's own pin: the
// controller's NSS is managed in software (SSM, with SSI high), so PA4, its NSS pin, stays the program's. On the Black
// Pill, PA4-PA7 are also the place of an SPI flash chip (not fitted; its CS PA4): one soldered there shares the bus.
//
// Each byte goes out once the one before has (TXE), and comes back with what the device sent (RXNE); a transfer returns
// once the last bit has left (BSY clear), so the program's chip select may go up at once. SCK and TX are
// alternate-function push-pull outputs at high speed, RX an alternate-function input. The STM32F411's SPI is the
// STM32F103's (RM0383 20, RM0008 25), so the transfers are the Blue Pill's (stm32f103_spi.c).

#include "stm32f411_chip.h"

#define FREQUENCY_MIN 375000
#define NO_PIN (-1)

#define SCK_PIN STM32F411CE_PIN_PA5
#define TX_PIN STM32F411CE_PIN_PA7
#define RX_PIN STM32F411CE_PIN_PA6

static u8 open;

static void check_bus(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the STM32F411CE has bus 0 (SCK "
            "5, PA5; TX 7, PA7; RX 6, PA6). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI0 is not open: call Spi.Open(0, 5, 7, 6, "
            "frequency, mode) first.", 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 hertz, chipsharp_i32 mode)
{
    check_bus(bus);
    if (sck != SCK_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the SCK pin of SPI0: on the STM32F411CE it "
            "is pin 5 (PA5). (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (tx != TX_PIN && tx != NO_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the TX pin of SPI0: on the STM32F411CE it "
            "is pin 7 (PA7, MOSI), or -1 for none. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN && rx != NO_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not the RX pin of SPI0: on the STM32F411CE it "
            "is pin 6 (PA6, MISO), or -1 for none. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the STM32F411CE makes: it "
            "makes 96 MHz / 2 to 256, 48 MHz to 375000 Hz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // BR: 96 MHz / 2^(BR + 1), the first at or below the frequency, from BR 0 (48 MHz) on
    u32 rate = 0;
    while (rate < 7u && (STM32_PCLK2_HZ >> (rate + 1u)) > (u32)hertz)
    {
        rate++;
    }

    stm32_clock_on(&RCC_APB2ENR, RCC_APB2ENR_SPI1EN_MASK);
    stm32_alternate(SCK_PIN, STM32F411_AF_SPI1, 0, STM32_SPEED_HIGH);
    if (tx != NO_PIN)
    {
        stm32_alternate(TX_PIN, STM32F411_AF_SPI1, 0, STM32_SPEED_HIGH);
    }

    if (rx != NO_PIN)
    {
        stm32_alternate(RX_PIN, STM32F411_AF_SPI1, 0, STM32_SPEED_LOW);
    }

    SPI1_CR1 = 0;
    SPI1_CR2 = 0;
    u32 settings = SPI1_CR1_MSTR_MASK | SPI1_CR1_SSM_MASK | SPI1_CR1_SSI_MASK | SPI1_CR1_BR(rate)
        | ((mode & 2) != 0 ? SPI1_CR1_CPOL_MASK : 0u) | ((mode & 1) != 0 ? SPI1_CR1_CPHA_MASK : 0u);
    SPI1_CR1 = settings;
    SPI1_CR1 = settings | SPI1_CR1_SPE_MASK;
    open = 1;
}

// One byte each way.
static u8 exchange(u8 value)
{
    while ((SPI1_SR & SPI1_SR_TXE_MASK) == 0)
    {
    }

    SPI1_DR = value;
    while ((SPI1_SR & SPI1_SR_RXNE_MASK) == 0)
    {
    }

    return (u8)SPI1_DR;
}

// The last byte has gone out (the bus is idle) before the program's chip select may go up.
static void finish(void)
{
    while ((SPI1_SR & SPI1_SR_BSY_MASK) != 0)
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
