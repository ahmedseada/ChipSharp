// ChipSharp runtime for the nRF52840: ChipSharp.Hardware.Spi, the chip's SPIM2 (PS "SPIM": the SPI controller with
// EasyDMA) as bus 0, on any pins (PSEL: the nRF52840 SuperMini's usual ones are SCK P1.13, MOSI P1.15 and MISO P1.11),
// either of TX and RX -1 for none (a 74HC595 sends nothing back). SPIM2, not SPIM0 or SPIM1, as those share their
// registers with TWIM0 and TWIM1 (one of each pair at a time), and SPIM3 is the high-speed one. As controller, 8 bits a
// word, most significant bit first (CONFIG's ORDER); modes 0 to 3 (CPOL, CPHA); at 125 kHz to 8 MHz (FREQUENCY's K125,
// K250, K500, M1, M2, M4, M8), the fastest at or below the frequency asked for. A chip select is the program's own pin.
//
// A transfer is EasyDMA's: TXD.PTR and MAXCNT the bytes to send, RXD.PTR and MAXCNT the room for those received (one of
// them 0 for a write or a read: the controller sends ORC, 0, while it has nothing to send), then START, and END once
// both are done, the last bit out, so the program's chip select may go up at once. EasyDMA reads the Data RAM alone, so
// bytes from flash go through a RAM buffer, a piece at a time (an SPI transfer may be cut anywhere: the clock waits).
// SCK is an output at CPOL's idle level with its input connected (the PS's pin configuration), MOSI an output, MISO an
// input.

#include "nrf52840_chip.h"

#define FREQUENCY_MIN 125000
#define NO_PIN (-1)

// The bytes of a transfer from flash a piece at a time
#define PIECE_SIZE 64u

static u8 open;
static u8 piece[PIECE_SIZE];

static void check_bus(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the nRF52840 has bus 0 (its "
            "SPIM2, on any pins). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI0 is not open: call Spi.Open(0, sck, tx, rx, "
            "frequency, mode) first.", 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 hertz, chipsharp_i32 mode)
{
    check_bus(bus);
    if (!NRF_IS_USABLE(sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be the SCK pin of SPI0: the nRF52840 has "
            "no such pin to give it (P0.00-P0.31 are 0-31, P1.00-P1.15 32-47). (Parameter 'sck')", sck, 0, 0, 0);
    }

    if (tx != NO_PIN && (!NRF_IS_USABLE(tx) || tx == sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be the TX pin of SPI0: the nRF52840 has "
            "no such pin to give it, or it is another of the bus's (-1 for none). (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != NO_PIN && (!NRF_IS_USABLE(rx) || rx == sck || rx == tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be the RX pin of SPI0: the nRF52840 has "
            "no such pin to give it, or it is another of the bus's (-1 for none). (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (hertz < FREQUENCY_MIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: An SPI clock of {0} Hz is not one the nRF52840 makes: "
            "SPIM2 makes 125 kHz to 8 MHz. (Parameter 'frequency')", hertz, 0, 0, 0);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    // FREQUENCY: K125 is 0x02000000, each next one twice it, up to M8, 0x80000000: the first at or below the frequency
    u32 rate = SPIM2_FREQUENCY_FREQUENCY_K125;
    u32 hz = 125000u;
    while (hz < 8000000u && hz * 2u <= (u32)hertz)
    {
        hz *= 2u;
        rate <<= 1;
    }

    u32 polarity = (mode & 2) != 0 ? SPIM2_CONFIG_CPOL_ActiveLow : SPIM2_CONFIG_CPOL_ActiveHigh;
    SPIM2_ENABLE = 0;
    if (polarity != 0)
    {
        NRF_OUTSET(sck) = NRF_MASK(sck);
    }
    else
    {
        NRF_OUTCLR(sck) = NRF_MASK(sck);
    }

    nrf_configure(sck, NRF_CNF_OUTPUT);
    if (tx != NO_PIN)
    {
        NRF_OUTCLR(tx) = NRF_MASK(tx);
        nrf_configure(tx, NRF_CNF_OUTPUT);
    }

    if (rx != NO_PIN)
    {
        nrf_configure(rx, NRF_CNF_INPUT);
    }

    SPIM2_PSEL_SCK = (u32)sck;
    SPIM2_PSEL_MOSI = tx == NO_PIN ? NRF52840_PSEL_DISCONNECTED : (u32)tx;
    SPIM2_PSEL_MISO = rx == NO_PIN ? NRF52840_PSEL_DISCONNECTED : (u32)rx;
    SPIM2_FREQUENCY = rate;
    SPIM2_CONFIG = SPIM2_CONFIG_ORDER_MsbFirst | polarity
        | ((mode & 1) != 0 ? SPIM2_CONFIG_CPHA_Trailing : SPIM2_CONFIG_CPHA_Leading);
    SPIM2_ORC = 0;
    SPIM2_INTENCLR = 0xffffffffu; // polled: no interrupt
    SPIM2_ENABLE = NRF52840_ENABLE_SPIM;
    open = 1;
}

// One transfer of count bytes: from write (in RAM, or none) and into read (or none); START, then END.
static void exchange(const u8 *write, u8 *read, u32 count)
{
    SPIM2_TXD_PTR = (u32)(__UINTPTR_TYPE__)write;
    SPIM2_TXD_MAXCNT = write != 0 ? count : 0u;
    SPIM2_RXD_PTR = (u32)(__UINTPTR_TYPE__)read;
    SPIM2_RXD_MAXCNT = read != 0 ? count : 0u;
    NRF_CLEAR(SPIM2_EVENTS_END);
    NRF_TRIGGER(SPIM2_TASKS_START);
    while (SPIM2_EVENTS_END == 0)
    {
    }

    NRF_CLEAR(SPIM2_EVENTS_END);
}

// count bytes from write (none: 0 sent) into read (none: what comes back dropped): at once when write is in RAM, else a
// piece at a time through the RAM buffer.
static void move(const chipsharp_u8 *write, chipsharp_u8 *read, chipsharp_i32 count)
{
    u32 n = count > 0 ? (u32)count : 0u;
    if (n == 0)
    {
        return;
    }

    if (write == 0 || nrf_in_ram(write, n))
    {
        exchange(write, read, n);
        return;
    }

    for (u32 done = 0; done < n;)
    {
        u32 size = n - done > PIECE_SIZE ? PIECE_SIZE : n - done;
        for (u32 i = 0; i < size; i++)
        {
            piece[i] = write[done + i];
        }

        exchange(piece, read != 0 ? read + done : 0, size);
        done += size;
    }
}

void ChipSharp_Runtime_SpiWrite(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    move(data, 0, count);
}

void ChipSharp_Runtime_SpiRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    check_open(bus);
    move(0, data, count);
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

    move(write, read, write_count);
}
