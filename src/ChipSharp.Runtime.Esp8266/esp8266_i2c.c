// ChipSharp runtime for the Espressif ESP8266: ChipSharp.Hardware.I2c, bus 0, driven in software. The ESP8266 has no I2C
// controller a program can use: the ESP8266EX datasheet's I2C is "implemented via software programming" (the SDKs'
// i2c_master.c drives two GPIO pins), and so is this one.
//
// Freestanding, like esp8266_runtime.c. The bus's two lines are open drain, as I2C's are: a line is pulled low by
// turning its pin's output on with the output latch low (GPIO_ENABLE_W1TS, GPIO_OUT_W1TC), and let go by turning the output
// off (GPIO_ENABLE_W1TC), when the pad's pull-up (IO MUX bit 7) and the bus's resistors hold it high; the pin never
// drives high, so a device holding a line low never fights it. The lines are any two of GPIO0-15 (the target's
// "i2c.buses": GPIO16, the RTC's pad, has no pull-up), the D1 Mini's usual ones D2 (SDA, GPIO4) and D1 (SCL, GPIO5).
//
// Timing (the I2C-bus specification, UM10204, the START, data and STOP conditions): each half of a clock's period is a
// number of the CPU's cycles (CCOUNT), the frequency asked or the nearest below that 52 MHz gives (1 kHz to 400 kHz:
// the target's "i2c.frequency"); the clock's high half starts when SCL is seen high, so a device that stretches the clock
// (holds SCL low) is waited for, up to 20 periods of the clock: longer, and the transfer gives up (returns 0), as
// it does when nothing answers the address.
//
//   ChipSharp_Runtime_I2cOpen          the bus on its SDA and SCL pins (their pull-ups on), at the frequency
//   ChipSharp_Runtime_I2cWrite         START (or a repeated START after a write without STOP), the address and W, the
//                                      bytes, then STOP when asked: 1 when every byte was acknowledged
//   ChipSharp_Runtime_I2cRead          START (or a repeated START), the address and R, the bytes (each acknowledged but the
//                                      last), STOP: 1 when the address was acknowledged

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

#define FREQUENCY_MIN 1000
#define FREQUENCY_MAX 400000

// a device may hold SCL low for this many of the clock's periods before the transfer gives up
#define STRETCH_PERIODS 20u

static unsigned int bus_open;
static unsigned int sda_bit;
static unsigned int scl_bit;
static unsigned int half;     // the CPU's cycles of half a period of the clock
static unsigned int pending;  // a write ended without STOP: the next transfer starts with a repeated START

// GPIO0-5, 9, 10 and 12-15: the pins an I2C line may be on (a pad with a pull-up)
static int line_pin(chipsharp_i32 pin)
{
    return pin >= 0 && pin < 16 && chipsharp_esp8266_iomux(pin) != 0;
}

static void wait(unsigned int cycles)
{
    uint32_t start = esp8266_ccount();
    while (esp8266_ccount() - start < cycles)
    {
    }
}

static void low(unsigned int bit)
{
    ESP8266_GPIO_ENABLE_W1TS = bit;
}

static void let_go(unsigned int bit)
{
    ESP8266_GPIO_ENABLE_W1TC = bit;
}

static unsigned int level(unsigned int bit)
{
    return (ESP8266_GPIO_IN & bit) != 0;
}

// SCL let go, then waited for until it is high (a device may stretch the clock): 0 when it stays low too long.
static int clock_high(void)
{
    let_go(scl_bit);
    uint32_t start = esp8266_ccount();
    while (!level(scl_bit))
    {
        if (esp8266_ccount() - start > STRETCH_PERIODS * 2u * half)
        {
            return 0;
        }
    }

    return 1;
}

static void stop(void)
{
    low(sda_bit);
    wait(half);
    (void)clock_high();
    wait(half);
    let_go(sda_bit);
    wait(half);
    pending = 0;
}

// START, or a repeated START after a write that kept the bus: SDA falls while SCL is high, then SCL falls.
static int start(void)
{
    if (pending)
    {
        let_go(sda_bit);
        wait(half);
        if (!clock_high())
        {
            return 0;
        }

        wait(half);
    }

    low(sda_bit);
    wait(half);
    low(scl_bit);
    pending = 0;
    return 1;
}

// One byte out, most significant bit first, then the acknowledgement: 1 when the device pulled SDA low (ACK), 0 for a
// NACK or a clock held low too long.
static int send(unsigned int value)
{
    for (unsigned int i = 0; i < 8u; i++)
    {
        if ((value & 0x80u) != 0)
        {
            let_go(sda_bit);
        }
        else
        {
            low(sda_bit);
        }

        value <<= 1;
        wait(half);
        if (!clock_high())
        {
            return 0;
        }

        wait(half);
        low(scl_bit);
    }

    let_go(sda_bit);
    wait(half);
    if (!clock_high())
    {
        return 0;
    }

    unsigned int acknowledged = !level(sda_bit);
    wait(half);
    low(scl_bit);
    return (int)acknowledged;
}

// One byte in, then the acknowledgement this sends (ACK but for the last byte, NACK for it). -1 for a clock held low.
static int receive(int last)
{
    unsigned int value = 0;
    let_go(sda_bit);
    for (unsigned int i = 0; i < 8u; i++)
    {
        wait(half);
        if (!clock_high())
        {
            return -1;
        }

        value = (value << 1) | level(sda_bit);
        wait(half);
        low(scl_bit);
    }

    if (!last)
    {
        low(sda_bit);
    }

    wait(half);
    if (!clock_high())
    {
        return -1;
    }

    wait(half);
    low(scl_bit);
    let_go(sda_bit);
    return (int)value;
}

static void check_open(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the ESP8266 has bus 0, driven in "
            "software on any two of GPIO 0-15. (Parameter 'bus')", bus, 0, 0, 0);
    }

    if (!bus_open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C{0} is not open: call I2c.Open({0}, sda, scl, "
            "frequency) first.", bus, 0, 0, 0);
    }
}

static void check_address(chipsharp_i32 address)
{
    if (address < 0 || address > 127)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} does not exist: a 7-bit address is from 0 to "
            "127 (0x7F). (Parameter 'address')", address, 0, 0, 0);
    }
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 frequency)
{
    if (bus != 0)
    {
        check_open(bus);
    }

    if (!line_pin(sda))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SDA pin: SDA is any pin of GPIO 0-5, 9, 10 "
            "or 12-15 (one with a pull-up; D2, GPIO 4, on the D1 Mini). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (!line_pin(scl))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCL pin: SCL is any pin of GPIO 0-5, 9, 10 "
            "or 12-15 (one with a pull-up; D1, GPIO 5, on the D1 Mini). (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (sda == scl)
    {
        chipsharp_hardware_failure("System.ArgumentException: SDA and SCL cannot be the same pin, GPIO {0}. (Parameter "
            "'scl')", sda, 0, 0, 0);
    }

    if (frequency < FREQUENCY_MIN || frequency > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2C clock of {0} Hz is not one the ESP8266 makes: it is "
            "from 1000 to 400000 Hz (100000 is standard mode, 400000 fast mode). (Parameter 'frequency')",
            frequency, 0, 0, 0);
    }

    // half a period, rounded up: the frequency asked or the nearest below
    unsigned int period2 = 2u * (unsigned int)frequency;
    half = (ESP8266_CPU_HZ + period2 - 1u) / period2;
    sda_bit = 1u << sda;
    scl_bit = 1u << scl;
    // both lines let go, their latches low (so that the output, when on, pulls low), the pads the GPIO's with pull-ups
    ChipSharp_Runtime_PinInputPull(sda, 1);
    ChipSharp_Runtime_PinInputPull(scl, 1);
    ESP8266_GPIO_OUT_W1TC = sda_bit | scl_bit;
    pending = 0;
    bus_open = 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data, chipsharp_i32 count,
    chipsharp_i32 stop_after)
{
    check_open(bus);
    check_address(address);
    if (!start() || !send((unsigned int)address << 1))
    {
        stop();
        return 0;
    }

    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (!send(data[i]))
        {
            stop();
            return 0;
        }
    }

    if (stop_after != 0)
    {
        stop();
    }
    else
    {
        pending = 1;
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    check_address(address);
    if (!start() || !send(((unsigned int)address << 1) | 1u))
    {
        stop();
        return 0;
    }

    for (chipsharp_i32 i = 0; i < count; i++)
    {
        int value = receive(i == count - 1);
        if (value < 0)
        {
            stop();
            return 0;
        }

        data[i] = (chipsharp_u8)value;
    }

    stop();
    return 1;
}
