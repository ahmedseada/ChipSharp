// ChipSharp runtime for the Raspberry Pi RP2350: the two I2C controllers (Synopsys DW_apb_i2c, the RP2040's: datasheet
// 12.2), ChipSharp.Hardware.I2c. rp2040_i2c.c at the RP2350's addresses (I2C0 at 0x40090000, I2C1 0x8000 above), with the
// messages of armv7m_console_failures.c's chipsharp_hardware_failure.
//
// The transfers follow pico-sdk's i2c_write_blocking and i2c_read_blocking, with a time limit; the program's C#
// (ChipSharp.Library's I2c) hands each span over as its first byte and its length.
//
//   ChipSharp_Runtime_I2cOpen     I2c.Open: the controller taken out of reset as a controller (master) with 7-bit
//                                 addresses and repeated starts, its clock at the frequency asked for (from clk_sys,
//                                 150 MHz), and its SDA and SCL pins connected to it (function 3) with their pull-ups
//   ChipSharp_Runtime_I2cWrite    I2c.Write, and WriteRead's write, which ends without a stop
//   ChipSharp_Runtime_I2cRead     I2c.Read, Probe, and WriteRead's read, which starts with a repeated start
//
// A transfer returns 1 when the device answered its address and took every byte; 0 when it did not (the controller
// then sends the stop itself), and 0 when the bus did not move for longer than a byte's time limit, e.g. a device
// holding the clock low: the controller is then reset and set up afresh, so that a transfer never waits for ever. A
// bus, pin, frequency or address the chip does not have, or a bus that is not open, stops the program with a message.

#include "rp2350_chip.h"

#define IC_CON 0x00u
#define IC_TAR 0x04u
#define IC_DATA_CMD 0x10u
#define IC_FS_SCL_HCNT 0x1cu
#define IC_FS_SCL_LCNT 0x20u
#define IC_RAW_INTR_STAT 0x34u
#define IC_RX_TL 0x38u
#define IC_TX_TL 0x3cu
#define IC_CLR_INTR 0x40u
#define IC_CLR_TX_ABRT 0x54u
#define IC_CLR_STOP_DET 0x60u
#define IC_ENABLE 0x6cu
#define IC_RXFLR 0x78u
#define IC_SDA_HOLD 0x7cu
#define IC_FS_SPKLEN 0xa0u

#define CON_MASTER (1u << 0)
#define CON_SPEED_FAST (2u << 1)
#define CON_RESTART_EN (1u << 5)
#define CON_SLAVE_DISABLE (1u << 6)
#define CON_TX_EMPTY_CTRL (1u << 8) // TX_EMPTY only once the last byte has left the shift register

#define CMD_READ (1u << 8)
#define CMD_STOP (1u << 9)
#define CMD_RESTART (1u << 10)

#define INTR_TX_EMPTY (1u << 4)
#define INTR_TX_ABRT (1u << 6)
#define INTR_STOP_DET (1u << 9)

#define SDA_HOLD_MASK 0xffffu
#define TAR_MASK 0x3ffu

#define BUS_COUNT 2
#define LOWEST_FREQUENCY 2000
#define HIGHEST_FREQUENCY 1000000
#define HIGHEST_ADDRESS 127

// Each bus's clock in hertz once it is open, else 0; how long a byte may take, in microseconds; and whether the last
// transfer was a write without a stop, so that the next one starts with a repeated start.
static u32 frequency_of[BUS_COUNT];
static u32 byte_limit[BUS_COUNT];
static u32 restart_next[BUS_COUNT];

// ---- Buses and pins ----------------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the RP2350 has bus 0 and bus 1 "
            "(I2C0 and I2C1). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

// Function 3 of GPIO n is SDA (n even) or SCL (n odd) of I2C0 or I2C1, by turns: 0 and 1 are I2C0's, 2 and 3 I2C1's
// (datasheet 9.4, Table 677, as on the RP2040).
static int is_pin(chipsharp_i32 pin, chipsharp_i32 bus, chipsharp_i32 scl)
{
    return RP2350_IS_PIN(pin) && ((pin >> 1) & 1) == bus && (pin & 1) == scl;
}

static void check_pin(chipsharp_i32 bus, chipsharp_i32 pin, chipsharp_i32 scl)
{
    if (is_pin(pin, bus, scl))
    {
        return;
    }

    if (scl == 0)
    {
        chipsharp_hardware_failure(bus == 0
            ? "System.ArgumentException: GPIO {0} is not an SDA pin of I2C0: its SDA pins are GPIO 0, 4, 8, 12, 16, 20, "
              "24 and 28. (Parameter 'sda')"
            : "System.ArgumentException: GPIO {0} is not an SDA pin of I2C1: its SDA pins are GPIO 2, 6, 10, 14, 18, 22 "
              "and 26. (Parameter 'sda')", pin, 0, 0, 0);
    }

    chipsharp_hardware_failure(bus == 0
        ? "System.ArgumentException: GPIO {0} is not an SCL pin of I2C0: its SCL pins are GPIO 1, 5, 9, 13, 17, 21, 25 "
          "and 29. (Parameter 'scl')"
        : "System.ArgumentException: GPIO {0} is not an SCL pin of I2C1: its SCL pins are GPIO 3, 7, 11, 15, 19, 23 and "
          "27. (Parameter 'scl')", pin, 0, 0, 0);
}

// The bus's registers, once the program has opened it.
static u32 opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (frequency_of[bus] == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C{0} is not open: call I2c.Open({0}, sda, scl, "
            "frequency) first.", bus, 0, 0, 0);
    }

    return RP2350_I2C_BASE(bus);
}

static void check_address(chipsharp_i32 address)
{
    if (address < 0 || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} does not exist: a 7-bit address is from 0 "
            "to 127 (0x7F). (Parameter 'address')", address, 0, 0, 0);
    }
}

// Connects the pad to the controller, with its pull-up on and its pull-down off (the bus idles high), then the function.
static void connect(chipsharp_i32 pin)
{
    u32 pad = REG(PADS_BANK0_GPIO(pin)) & ~PAD_PULL_DOWN;
    REG(PADS_BANK0_GPIO(pin)) = pad | PAD_PULL_UP;
    rp2350_select_function(pin, FUNCTION_I2C);
}

// Takes the controller through a reset and sets it up for its frequency, as pico-sdk's i2c_init and
// i2c_set_baudrate do: always "fast mode" timing, which serves standard mode too, the clock low 60% of the time.
static void start_controller(chipsharp_i32 bus)
{
    u32 base = RP2350_I2C_BASE(bus);
    rp2350_reset(RESET_I2C0 << bus);

    u32 frequency = frequency_of[bus];
    u32 period = (RP2350_CLK_SYS_HZ + frequency / 2u) / frequency;
    u32 low = period * 3u / 5u;
    u32 high = period - low;

    // SDA changes at least 300 ns after SCL falls (120 ns in fast mode plus), as the I2C specification asks
    u32 hold = frequency < 1000000u ? RP2350_CLK_SYS_HZ * 3u / 10000000u + 1u : RP2350_CLK_SYS_HZ * 3u / 25000000u + 1u;

    REG(base + IC_ENABLE) = 0;
    REG(base + IC_CON) = CON_SPEED_FAST | CON_MASTER | CON_SLAVE_DISABLE | CON_RESTART_EN | CON_TX_EMPTY_CTRL;
    REG(base + IC_TX_TL) = 0;
    REG(base + IC_RX_TL) = 0;
    REG(base + IC_FS_SCL_HCNT) = high;
    REG(base + IC_FS_SCL_LCNT) = low;
    REG(base + IC_FS_SPKLEN) = low < 16u ? 1u : low / 16u;
    REG(base + IC_SDA_HOLD) = (REG(base + IC_SDA_HOLD) & ~SDA_HOLD_MASK) | hold;
    REG(base + IC_ENABLE) = 1;
    restart_next[bus] = 0;
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 frequency)
{
    check_bus(bus);
    check_pin(bus, sda, 0);
    check_pin(bus, scl, 1);
    if (frequency < LOWEST_FREQUENCY || frequency > HIGHEST_FREQUENCY)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2C clock of {0} Hz is not one the RP2350 makes: it is "
            "from 2000 to 1000000 Hz (100000 is standard mode, 400000 fast mode, 1000000 fast mode plus). "
            "(Parameter 'frequency')", frequency, 0, 0, 0);
    }

    frequency_of[bus] = (u32)frequency;
    // a byte is 9 clocks; a device may hold the clock low for a while (clock stretching): 50 clocks, and 1 ms more
    byte_limit[bus] = 1000u + 50000000u / (u32)frequency;
    start_controller(bus);
    connect(sda);
    connect(scl);
}

// ---- Transfers ---------------------------------------------------------------------------------------------------

// Waits until one of the bits of the raw interrupt status is set; 0 when the byte's time limit passed first.
static int wait_for(chipsharp_i32 bus, u32 bits)
{
    u32 base = RP2350_I2C_BASE(bus);
    u32 start = rp2350_timer_low();
    while ((REG(base + IC_RAW_INTR_STAT) & bits) == 0)
    {
        if (rp2350_timer_low() - start > byte_limit[bus])
        {
            return 0;
        }
    }

    return 1;
}

// The bus did not move in time: the controller starts afresh, and the transfer says no.
static int timed_out(chipsharp_i32 bus)
{
    start_controller(bus);
    return 0;
}

// The device did not answer its address, or refused a byte: the controller aborted the transfer and sends the stop.
static int refused(chipsharp_i32 bus)
{
    u32 base = RP2350_I2C_BASE(bus);
    (void)REG(base + IC_CLR_TX_ABRT);
    if (!wait_for(bus, INTR_STOP_DET))
    {
        return timed_out(bus);
    }

    (void)REG(base + IC_CLR_STOP_DET);
    restart_next[bus] = 0;
    return 0;
}

// Points the controller at the device. After a write without a stop to the same device the bus is still the
// controller's, and the next byte goes out with a repeated start: the controller stays on then.
static void begin_transfer(chipsharp_i32 bus, chipsharp_i32 address)
{
    u32 base = RP2350_I2C_BASE(bus);
    if (!restart_next[bus] || (REG(base + IC_TAR) & TAR_MASK) != (u32)address)
    {
        restart_next[bus] = 0;
        REG(base + IC_ENABLE) = 0;
        REG(base + IC_TAR) = (u32)address;
        REG(base + IC_ENABLE) = 1;
    }

    (void)REG(base + IC_CLR_INTR); // forgets an abort or a stop from before
}

// Ends a transfer that ended with a stop: once the stop is on the bus, no abort came before it.
static int finished(chipsharp_i32 bus)
{
    u32 base = RP2350_I2C_BASE(bus);
    if (!wait_for(bus, INTR_STOP_DET))
    {
        return timed_out(bus);
    }

    if (REG(base + IC_RAW_INTR_STAT) & INTR_TX_ABRT)
    {
        return refused(bus);
    }

    (void)REG(base + IC_CLR_STOP_DET);
    restart_next[bus] = 0;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 stop_after)
{
    u32 base = opened(bus);
    check_address(address);
    if (count <= 0)
    {
        return 0;
    }

    begin_transfer(bus, address);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        u32 command = data[i];
        if (i == 0 && restart_next[bus])
        {
            command |= CMD_RESTART;
        }

        if (i == count - 1 && stop_after)
        {
            command |= CMD_STOP;
        }

        REG(base + IC_DATA_CMD) = command;

        // the byte has left (TX_EMPTY, as CON_TX_EMPTY_CTRL makes it), or the device did not take it
        if (!wait_for(bus, INTR_TX_EMPTY | INTR_TX_ABRT))
        {
            return timed_out(bus);
        }

        if (REG(base + IC_RAW_INTR_STAT) & INTR_TX_ABRT)
        {
            return refused(bus);
        }
    }

    if (stop_after)
    {
        return finished(bus);
    }

    restart_next[bus] = 1;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data,
    chipsharp_i32 count)
{
    u32 base = opened(bus);
    check_address(address);
    if (count <= 0)
    {
        return 0;
    }

    begin_transfer(bus, address);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        u32 command = CMD_READ;
        if (i == 0 && restart_next[bus])
        {
            command |= CMD_RESTART;
        }

        if (i == count - 1)
        {
            command |= CMD_STOP;
        }

        REG(base + IC_DATA_CMD) = command;

        // the byte has come, or the device did not answer its address
        u32 start = rp2350_timer_low();
        while (REG(base + IC_RXFLR) == 0)
        {
            if (REG(base + IC_RAW_INTR_STAT) & INTR_TX_ABRT)
            {
                return refused(bus);
            }

            if (rp2350_timer_low() - start > byte_limit[bus])
            {
                return timed_out(bus);
            }
        }

        data[i] = (chipsharp_u8)REG(base + IC_DATA_CMD);
    }

    return finished(bus);
}
