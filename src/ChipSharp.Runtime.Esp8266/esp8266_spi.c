// ChipSharp runtime for the Espressif ESP8266: ChipSharp.Hardware.Spi, bus 0, driven in software on any pins (the
// target's "spi.buses": GPIO0-5, 9, 10, 12-16; the D1 Mini's usual ones D5 SCK, GPIO14, D7 MOSI, GPIO13, D6 MISO, GPIO12).
// The chip's HSPI controller (GPIO12-14) is not used: its registers are the SDKs' (spi_register.h), with a chip select
// on GPIO15 that a program's own pin would fight, and a bus in software takes any pins, as the I2C bus does.
//
// Freestanding, like esp8266_runtime.c. As controller, 8 bits a word, most significant bit first, in mode 0 to 3 (CPOL:
// SCK's level when idle, mode's bit 1; CPHA: data out on the leading edge and in on the trailing one when set, mode's bit
// 0, else in on the leading edge, out before it): the four modes of the SPI convention (Motorola's SPI Block Guide). Each
// half of a clock's period is a number of the CPU's cycles (CCOUNT), the frequency asked or the nearest below that 52 MHz
// gives (1 kHz to 2 MHz: the target's "spi.frequency"); at the fastest the instructions between the edges make it slower
// still. A chip select is the program's own pin.

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

#define FREQUENCY_MIN 1000
#define FREQUENCY_MAX 2000000

static unsigned int bus_open;
static chipsharp_i32 sck_pin;
static chipsharp_i32 tx_pin;
static chipsharp_i32 rx_pin;   // -1: none
static unsigned int idle;      // CPOL: SCK's idle level
static unsigned int phase;     // CPHA
static unsigned int half;      // the CPU's cycles of half a period

static int bus_pin(chipsharp_i32 pin)
{
    return pin == ESP8266_RTC_PIN || (pin >= 0 && pin < 16 && chipsharp_esp8266_iomux(pin) != 0);
}

static void wait(unsigned int cycles)
{
    uint32_t start = esp8266_ccount();
    while (esp8266_ccount() - start < cycles)
    {
    }
}

static void check_open(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the ESP8266 has bus 0, driven in "
            "software on any pins of GPIO 0-5, 9, 10 and 12-16. (Parameter 'bus')", bus, 0, 0, 0);
    }

    if (!bus_open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open: call Spi.Open({0}, sck, tx, rx, "
            "frequency, mode) first.", bus, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 frequency,
    chipsharp_i32 mode)
{
    if (bus != 0)
    {
        check_open(bus);
    }

    if (!bus_pin(sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCK pin: SCK is any pin of GPIO 0-5, 9, 10 "
            "or 12-16. (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (!bus_pin(tx) || tx == sck)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a TX pin: TX (MOSI) is any pin of GPIO 0-5, 9, "
            "10 or 12-16 but SCK. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != -1 && (!bus_pin(rx) || rx == sck || rx == tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an RX pin: RX (MISO) is any pin of GPIO 0-5, "
            "9, 10 or 12-16 but SCK and TX, or -1 for none. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the ESP8266 makes: it is "
            "from 1000 to 2000000 Hz (driven in software). (Parameter 'frequency')", frequency, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    unsigned int period2 = 2u * (unsigned int)frequency;
    half = (ESP8266_CPU_HZ + period2 - 1u) / period2;
    sck_pin = sck;
    tx_pin = tx;
    rx_pin = rx;
    idle = ((unsigned int)mode >> 1) & 1u;
    phase = (unsigned int)mode & 1u;
    ChipSharp_Runtime_PinWrite(sck, (chipsharp_i32)idle);
    ChipSharp_Runtime_PinOutput(sck);
    ChipSharp_Runtime_PinWrite(tx, 0);
    ChipSharp_Runtime_PinOutput(tx);
    if (rx != -1)
    {
        ChipSharp_Runtime_PinInput(rx);
    }

    bus_open = 1;
}

// One byte out and one in, most significant bit first.
static unsigned int exchange(unsigned int out)
{
    unsigned int in = 0;
    for (unsigned int i = 0; i < 8u; i++)
    {
        unsigned int bit = (out >> (7u - i)) & 1u;
        if (phase == 0)
        {
            ChipSharp_Runtime_PinWrite(tx_pin, (chipsharp_i32)bit);
            wait(half);
            ChipSharp_Runtime_PinWrite(sck_pin, (chipsharp_i32)(idle ^ 1u));
            in = (in << 1) | (rx_pin >= 0 ? (unsigned int)ChipSharp_Runtime_PinRead(rx_pin) : 0u);
            wait(half);
            ChipSharp_Runtime_PinWrite(sck_pin, (chipsharp_i32)idle);
        }
        else
        {
            ChipSharp_Runtime_PinWrite(sck_pin, (chipsharp_i32)(idle ^ 1u));
            ChipSharp_Runtime_PinWrite(tx_pin, (chipsharp_i32)bit);
            wait(half);
            ChipSharp_Runtime_PinWrite(sck_pin, (chipsharp_i32)idle);
            in = (in << 1) | (rx_pin >= 0 ? (unsigned int)ChipSharp_Runtime_PinRead(rx_pin) : 0u);
            wait(half);
        }
    }

    return in;
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        (void)exchange(data[i]);
    }
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = (chipsharp_u8)exchange(0);
    }
}

void ChipSharp_Runtime_SpiTransfer(chipsharp_i32 bus, const chipsharp_u8 *write, chipsharp_i32 write_count, chipsharp_u8 *read,
    chipsharp_i32 read_count)
{
    check_open(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure("System.ArgumentException: Spi.Transfer sends and receives the same number of bytes: "
            "the data to write has {0} and the buffer to read into {1}. (Parameter 'read')", write_count, read_count, 0, 0);
    }

    for (chipsharp_i32 i = 0; i < write_count; i++)
    {
        read[i] = (chipsharp_u8)exchange(write[i]);
    }
}
