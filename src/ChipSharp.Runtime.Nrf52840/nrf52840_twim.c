// ChipSharp runtime for the nRF52840: ChipSharp.Hardware.I2c, the chip's TWIM0 (PS "TWIM": the TWI controller with
// EasyDMA) as bus 0, on any two pins (PSEL: the nRF52840 SuperMini's usual ones are SDA P0.17 and SCL P0.20, the Pro
// Micro's D2 and D3). The pins are open-drain (PIN_CNF's DRIVE S0D1, the input connected) with the chip's pull-ups on,
// as weak as they are: the bus still wants its own resistors (an I2C module's, most have them).
//
//   ChipSharp_Runtime_I2cOpen    the bus at the fastest of TWIM's clocks at or below the one asked for: 100 kHz (K100),
//                                250 kHz (K250) or 400 kHz (K400)
//   ChipSharp_Runtime_I2cWrite   the bytes to an address and a stop; or, without the stop (I2c.WriteRead's write), the
//                                bytes kept for the read that comes next
//   ChipSharp_Runtime_I2cRead    bytes from an address, then the stop; after a write without a stop to the same
//                                address, the write, a repeated start and the read, as one transfer
//
// A transfer is EasyDMA's (PS "TWIM", the master write, read and repeated start sequences): ADDRESS, TXD.PTR and MAXCNT
// (and RXD's), the shortcuts that chain it (LASTTX_STOP for a write; LASTRX_STOP for a read; LASTTX_STARTRX and
// LASTRX_STOP for a write, a repeated start and a read), then STARTTX or STARTRX, and the event that says it is over:
// STOPPED, or ERROR (ERRORSRC's ANACK when nothing answers the address, DNACK when a device refuses a byte; the STOP
// task then ends the transfer). TWIM chains a write and a read only so, in one transfer: I2c.WriteRead's write without
// a stop is not sent on its own but with the read after it, and returns true; the read says whether the device
// answered. A write without a stop that no read of the same address follows is sent on its own, with a stop, before the
// next transfer. EasyDMA reads the Data RAM alone, so a write from flash is copied into a RAM buffer first (256 bytes
// from flash at most at a time; a write from RAM goes as it is). A transfer gives up, 0, when nothing answers its
// address, a device refuses a byte, or the bus does not move for 1 ms and 50 of its clock's periods (a device holds the
// clock low): the controller is then turned off and on, the bus free for the next one.

#include "nrf52840_chip.h"

#define FREQUENCY_MIN 100000
#define FREQUENCY_MAX 400000

// The most bytes of a write from flash, or of a write kept for the read after it: copied into this RAM buffer first
#define BOUNCE_SIZE 256u

static u8 open;
static u32 limit;             // the most microseconds a transfer may take: 1 ms and 50 of the clock's periods a byte
static u8 bounce[BOUNCE_SIZE];

// A write without a stop, kept for the read after it: its address (-1 for none), its bytes in bounce, how many
static chipsharp_i32 kept_address = -1;
static u32 kept_count;

static void check_number(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the nRF52840 has bus 0 (its "
            "TWIM0, on any two pins). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

void ChipSharp_Runtime_I2cOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 hertz)
{
    check_number(bus);
    if (!NRF_IS_USABLE(sda))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be I2C0's SDA: the nRF52840 has no such "
            "pin to give it (P0.00-P0.31 are 0-31, P1.00-P1.15 32-47). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (!NRF_IS_USABLE(scl) || scl == sda)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be I2C0's SCL: the nRF52840 has no such "
            "pin to give it, or it is the SDA pin. (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN || hertz > FREQUENCY_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C0 makes 100 kHz to 400 kHz (100, 250 or 400 kHz), not "
            "{0} Hz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    u32 f = (u32)hertz >= 400000u ? 400000u : (u32)hertz >= 250000u ? 250000u : 100000u;
    TWIM0_ENABLE = 0;
    nrf_configure(sda, NRF_CNF_INPUT | NRF_CNF_PULL_UP | NRF_CNF_OPEN_DRAIN);
    nrf_configure(scl, NRF_CNF_INPUT | NRF_CNF_PULL_UP | NRF_CNF_OPEN_DRAIN);
    TWIM0_PSEL_SDA = (u32)sda;
    TWIM0_PSEL_SCL = (u32)scl;
    TWIM0_FREQUENCY = f == 400000u ? TWIM0_FREQUENCY_FREQUENCY_K400
        : f == 250000u ? TWIM0_FREQUENCY_FREQUENCY_K250 : TWIM0_FREQUENCY_FREQUENCY_K100;
    TWIM0_INTENCLR = 0xffffffffu; // polled: no interrupt
    TWIM0_SHORTS = 0;
    TWIM0_ENABLE = NRF52840_ENABLE_TWIM;
    limit = 1000u + 50000000u / f;
    kept_address = -1;
    open = 1;
}

static void check_bus(chipsharp_i32 bus, chipsharp_i32 address)
{
    check_number(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C0 is not open: call I2c.Open(0, sda, scl, "
            "frequency) first.", 0, 0, 0, 0);
    }

    if (address < 0 || address > 0x7f)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C address {0} is not one of 7 bits (0 to 127). "
            "(Parameter 'address')", address, 0, 0, 0);
    }
}

// The controller off and on again, its bus free: a device held the clock low, or an event never came.
static void reset_bus(void)
{
    TWIM0_ENABLE = 0;
    TWIM0_SHORTS = 0;
    TWIM0_ENABLE = NRF52840_ENABLE_TWIM;
}

// A transfer: its events cleared, the shortcuts, the task that starts it (and STOP at once for one of no bytes, the
// address alone), then its end: STOPPED; an ERROR (a NACK) is ended with the STOP task. 1 when it went through, 0 when
// a NACK ended it or the time ran out (the bus reset).
static chipsharp_i32 transfer(u32 shorts, volatile u32 *task, u32 bytes)
{
    NRF_CLEAR(TWIM0_EVENTS_STOPPED);
    NRF_CLEAR(TWIM0_EVENTS_ERROR);
    NRF_CLEAR(TWIM0_EVENTS_LASTTX);
    NRF_CLEAR(TWIM0_EVENTS_LASTRX);
    TWIM0_ERRORSRC = TWIM0_ERRORSRC_OVERRUN_MASK | TWIM0_ERRORSRC_ANACK_MASK | TWIM0_ERRORSRC_DNACK_MASK;
    TWIM0_SHORTS = shorts;
    *task = 1u;
    if (bytes == 0)
    {
        NRF_TRIGGER(TWIM0_TASKS_STOP);
    }

    u64 from = armv7m_microseconds();
    u64 most = (u64)limit * (bytes + 2u);
    for (;;)
    {
        if (TWIM0_EVENTS_ERROR != 0)
        {
            NRF_CLEAR(TWIM0_EVENTS_ERROR);
            TWIM0_SHORTS = 0;
            NRF_TRIGGER(TWIM0_TASKS_STOP);
            u64 stopping = armv7m_microseconds();
            while (TWIM0_EVENTS_STOPPED == 0)
            {
                if (armv7m_microseconds() - stopping > limit)
                {
                    reset_bus();
                    return 0;
                }
            }

            NRF_CLEAR(TWIM0_EVENTS_STOPPED);
            return 0;
        }

        if (TWIM0_EVENTS_STOPPED != 0)
        {
            NRF_CLEAR(TWIM0_EVENTS_STOPPED);
            return 1;
        }

        if (armv7m_microseconds() - from > most)
        {
            reset_bus();
            return 0;
        }
    }
}

// count bytes from data written to address, and the stop.
static chipsharp_i32 write(chipsharp_i32 address, const chipsharp_u8 *data, u32 count)
{
    TWIM0_ADDRESS = (u32)address;
    TWIM0_TXD_PTR = (u32)(__UINTPTR_TYPE__)data;
    TWIM0_TXD_MAXCNT = count;
    return transfer(TWIM0_SHORTS_LASTTX_STOP_MASK, &TWIM0_TASKS_STARTTX, count);
}

// The write kept for a read that did not come (another write, or a read of another address, came first): on its own.
static void send_kept(void)
{
    if (kept_address >= 0)
    {
        chipsharp_i32 address = kept_address;
        kept_address = -1;
        (void)write(address, bounce, kept_count);
    }
}

// The bytes in RAM: data itself, or bounce with them copied in (from flash).
static const chipsharp_u8 *in_ram(const chipsharp_u8 *data, u32 count, chipsharp_i32 shown)
{
    if (count == 0 || nrf_in_ram(data, count))
    {
        return data;
    }

    if (count > BOUNCE_SIZE)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2c.Write sends at most 256 bytes from flash at a time "
            "on the nRF52840 (its TWIM reads RAM alone, so they are copied first): copy the {0} bytes into an array, "
            "or send them in parts. (Parameter 'data')", shown, 0, 0, 0);
    }

    for (u32 i = 0; i < count; i++)
    {
        bounce[i] = data[i];
    }

    return bounce;
}

chipsharp_i32 ChipSharp_Runtime_I2cWrite(chipsharp_i32 bus, chipsharp_i32 address, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 with_stop)
{
    check_bus(bus, address);
    send_kept();
    u32 n = count > 0 ? (u32)count : 0u;
    if (!with_stop && n > 0)
    {
        if (n > BOUNCE_SIZE)
        {
            chipsharp_hardware_failure("System.ArgumentException: I2c.WriteRead writes at most 256 bytes before its "
                "read on the nRF52840, not {0}. (Parameter 'write')", count, 0, 0, 0);
        }

        for (u32 i = 0; i < n; i++)
        {
            bounce[i] = data[i];
        }

        kept_address = address;
        kept_count = n;
        return 1;
    }

    return write(address, in_ram(data, n, count), n);
}

chipsharp_i32 ChipSharp_Runtime_I2cRead(chipsharp_i32 bus, chipsharp_i32 address, chipsharp_u8 *data,
    chipsharp_i32 count)
{
    check_bus(bus, address);
    if (kept_address >= 0 && kept_address != address)
    {
        send_kept();
    }

    u32 n = count > 0 ? (u32)count : 0u;
    TWIM0_ADDRESS = (u32)address;
    TWIM0_RXD_PTR = (u32)(__UINTPTR_TYPE__)data;
    TWIM0_RXD_MAXCNT = n;
    if (kept_address >= 0 && n > 0)
    {
        // the write, a repeated start, the read, the stop
        TWIM0_TXD_PTR = (u32)(__UINTPTR_TYPE__)bounce;
        TWIM0_TXD_MAXCNT = kept_count;
        u32 bytes = kept_count + n;
        kept_address = -1;
        return transfer(TWIM0_SHORTS_LASTTX_STARTRX_MASK | TWIM0_SHORTS_LASTRX_STOP_MASK, &TWIM0_TASKS_STARTTX, bytes);
    }

    send_kept();
    TWIM0_ADDRESS = (u32)address;
    TWIM0_RXD_PTR = (u32)(__UINTPTR_TYPE__)data;
    TWIM0_RXD_MAXCNT = n;
    return transfer(TWIM0_SHORTS_LASTRX_STOP_MASK, &TWIM0_TASKS_STARTRX, n);
}
