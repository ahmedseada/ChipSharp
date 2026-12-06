// ChipSharp runtime for the Raspberry Pi RP2350: bit streams (ChipSharp.Hardware.Bitstream), a pin timed by PIO.
// rp2040_bitstream.c at the RP2350's clock (150 MHz), RESETS bits and pads (rp2350_chip.h: a pad's isolation cleared
// once the pin is the PIO's), with the messages of armv7m_console_failures.c's chipsharp_hardware_failure. The PIO is
// the RP2040's for all this file uses (datasheet 11: the same registers at the same addresses, PIO0 at 0x50200000 and
// PIO1 at 0x50300000, the same instructions; the RP2350's PIO2 is not used), and so is the program: pico-sdk's
// ws2812.pio (pico-examples, pio/ws2812, BSD-3-Clause) with its three delays and its clock divider worked out from the
// times asked for:
//
//   o+0  out x, 1      side 0 [T3 - 1]   the next bit into X; the line low (the end of the bit before), T3 cycles
//   o+1  jmp !x, o+3   side 1 [T1 - 1]   the line high, T1 cycles: every bit starts so
//   o+2  jmp o+0       side 1 [T2 - 1]   a 1: high T2 cycles more
//   o+3  nop           side 0 [T2 - 1]   a 0: low T2 cycles (then the wrap to o+0, T3 more)
//
// so a 0 is high T1 and low T2 + T3, a 1 high T1 + T2 and low T3; T1, T2 and T3 are 1 to 16 cycles of the state machine
// (one side-set bit leaves 4 bits of delay: datasheet 11.5.1), its divider a whole number (1 to 65535) of clk_sys's
// cycles (11.5.5), so every edge is on a cycle of the 150 MHz clock: the divider and parts whose four times, a 0's high
// and low and a 1's high and low, are nearest the ones asked for. pico-sdk's own constants are T1 3, T2 3, T3 4 at a
// divider of 150 MHz / 8 MHz, 18.75 (rp2350.md's note): fractional, which moves each edge by a cycle of clk_sys.
//
// The instructions (datasheet 11.4; pico-sdk's hardware/pio_instructions.h) and the registers (11.7), the way they are
// set and written, are rp2040_bitstream.c's, which says why each is so:
//
//   ChipSharp_Runtime_BitstreamOpen    Bitstream.Open: the pin a state machine's, low: PIO0's state machines 0-3, then
//                                      PIO1's (8 pins at once), each its own copy of the program at 4 * its number; the
//                                      PIO through a reset when its first pin opens (RESETS bits 11 and 12: datasheet
//                                      7.5); the state machine's PINCTRL, EXECCTRL, SHIFTCTRL and CLKDIV, its restart,
//                                      set pins 0, set pindirs 1 and jmp o executed; the pin given to the PIO
//                                      (function 6 for PIO0, 7 for PIO1: datasheet 9.4, Table 677) and its isolation
//                                      cleared; the state machine enabled. The same pin and times again change nothing
//                                      but the reset.
//   ChipSharp_Runtime_BitstreamWrite   Bitstream.Write: the bytes through the TX FIFO, TIMER0 watched for the last
//                                      byte's 8 bits, then the reset slept through (the base's
//                                      ChipSharp_Runtime_DelayMicroseconds).
//
// A pin the chip does not have, times it cannot make, a ninth pin, and a pin written before Bitstream.Open stop the
// program with a message that says what to do.

#include "rp2350_chip.h"

#define CLK_SYS_MHZ (RP2350_CLK_SYS_HZ / 1000000u)

// PIO0 is bit 11, PIO1 bit 12 (datasheet 7.5, RESET)
#define RESET_PIO0_BIT 11u
// GPIOn_CTRL's FUNCSEL: 6 pio0, 7 pio1 (datasheet 9.4, Table 677)
#define FUNCTION_PIO0 6u
#define PIN_COUNT RP2350_PIN_COUNT

// PIO0's registers (datasheet 11.7), the RP2040's; PIO1's are PIO0's 0x100000 on, each state machine's 0x18 after the
// one before
#define PIO0_CTRL 0x50200000u
#define PIO0_FSTAT 0x50200004u
#define PIO0_FDEBUG 0x50200008u
#define PIO0_TXF0 0x50200010u
#define PIO0_INSTR_MEM0 0x50200048u
#define PIO0_SM0_CLKDIV 0x502000c8u
#define PIO0_SM0_EXECCTRL 0x502000ccu
#define PIO0_SM0_SHIFTCTRL 0x502000d0u
#define PIO0_SM0_INSTR 0x502000d8u
#define PIO0_SM0_PINCTRL 0x502000dcu
#define PIO0_SM1_CLKDIV 0x502000e0u
#define PIO1_CTRL 0x50300000u

#define PIO_BASE(pio) (PIO0_CTRL + (PIO1_CTRL - PIO0_CTRL) * (unsigned int)(pio))
#define PIO_REGISTER(base, first) ((base) + ((first) - PIO0_CTRL))
#define SM_REGISTER(base, sm, first) \
    ((base) + ((first) - PIO0_CTRL) + (PIO0_SM1_CLKDIV - PIO0_SM0_CLKDIV) * (unsigned int)(sm))
#define CTRL_SM_ENABLE(sm) (1u << (sm))
#define CTRL_SM_RESTART(sm) (1u << (4 + (sm)))
#define CTRL_CLKDIV_RESTART(sm) (1u << (8 + (sm)))
#define FSTAT_TXFULL(sm) (1u << (16 + (sm)))
#define FSTAT_TXEMPTY(sm) (1u << (24 + (sm)))
// FDEBUG's flags of a state machine: TXSTALL, TXOVER, RXUNDER, RXSTALL (write 1 to clear)
#define FDEBUG_ALL(sm) (0x01010101u << (sm))
// EXECCTRL: WRAP_TOP (bits 16-12), WRAP_BOTTOM (11-7); SIDE_EN 0, so the side-set is on every instruction
#define EXECCTRL_WRAP(top, bottom) (((unsigned int)(top) << 12) | ((unsigned int)(bottom) << 7))
// SHIFTCTRL: FJOIN_TX (30), PULL_THRESH 8 (29-25), OUT_SHIFTDIR 0 (19: left, most significant bit first), IN_SHIFTDIR 1
// (18, as at reset), AUTOPULL (17)
#define SHIFTCTRL_STREAM ((1u << 30) | (8u << 25) | (1u << 18) | (1u << 17))
// PINCTRL: SIDESET_COUNT 1 (31-29), SET_COUNT 1 (28-26), SIDESET_BASE (14-10) and SET_BASE (9-5) the pin
#define PINCTRL_STREAM(pin) ((1u << 29) | (1u << 26) | ((unsigned int)(pin) << 10) | ((unsigned int)(pin) << 5))

// The instructions (datasheet 3.4; pico-sdk's pio_instructions.h): the side-set bit is bit 12, the delay bits 11-8
#define SIDE(value) ((unsigned int)(value) << 12)
#define DELAY(cycles) (((unsigned int)(cycles) - 1u) << 8)
#define OUT_X_1 0x6021u
#define JMP_NOT_X(address) (0x0020u | (unsigned int)(address))
#define JMP(address) (0x0000u | (unsigned int)(address))
#define NOP 0xa042u
#define SET_PINS_0 0xe000u
#define SET_PINDIRS_1 0xe081u

// Two PIOs of four state machines; a part of a bit is 1 to 16 cycles of one; the longest bit taken, 1 ms
#define STREAM_COUNT 8
#define PART_MAX 16u
#define DIVIDER_MAX 65535u
#define PERIOD_MAX 1000000

// A pin a state machine drives: the state machine is the stream's place in streams (PIO index / 4, state machine
// index % 4).
struct stream
{
    unsigned int pin;           // the GPIO + 1; 0 while the state machine is free
    int zero_high, one_high, period;
    unsigned int drain;         // microseconds 8 bits take, rounded up, and one more: the last byte's
    unsigned int reset;         // microseconds the line stays low after a write, rounded up
};

static struct stream streams[STREAM_COUNT];
static unsigned int pio_started; // bit n: PIOn out of reset

// The PIO program's three parts, in cycles of the state machine, and its clock divider.
struct parts
{
    unsigned int divider, t1, t2, t3;
};

static unsigned int distance(unsigned int a, unsigned int b)
{
    return a > b ? a - b : b - a;
}

// The divider and parts nearest the times: each time in thousandths of a cycle of clk_sys (nanoseconds times MHz), the
// error of a choice the largest of its four (a 0's high and low, a 1's high and low); the smallest divider of the least
// error. 0 when none fits (a part shorter than a cycle, or longer than 16 cycles of the largest divider).
static int nearest(int zero_high, int one_high, int period, struct parts *best)
{
    const unsigned int edge[3] = {
        (unsigned int)zero_high * CLK_SYS_MHZ, (unsigned int)one_high * CLK_SYS_MHZ, (unsigned int)period * CLK_SYS_MHZ,
    };
    unsigned int longest = edge[0];
    longest = edge[1] - edge[0] > longest ? edge[1] - edge[0] : longest;
    longest = edge[2] - edge[1] > longest ? edge[2] - edge[1] : longest;

    // from the smallest divider whose parts might be 16 cycles or fewer, the next few: a larger one only loses steps
    unsigned int first = longest / (PART_MAX * 1000u);
    first = first < 1u ? 1u : first;
    unsigned int last = first * 4u + 16u;
    last = last > DIVIDER_MAX ? DIVIDER_MAX : last;
    unsigned int least = ~0u;
    for (unsigned int divider = first; divider <= last; divider++)
    {
        unsigned int unit = divider * 1000u;
        for (unsigned int choice = 0; choice < 8u; choice++)
        {
            // each edge on the cycle before it or after it
            unsigned int n1 = edge[0] / unit + (choice & 1u);
            unsigned int n2 = edge[1] / unit + ((choice >> 1) & 1u);
            unsigned int n3 = edge[2] / unit + ((choice >> 2) & 1u);
            if (n1 < 1u || n1 > PART_MAX || n2 <= n1 || n2 - n1 > PART_MAX || n3 <= n2 || n3 - n2 > PART_MAX)
            {
                continue;
            }

            unsigned int error = distance(n1 * unit, edge[0]);
            unsigned int other = distance(n2 * unit, edge[1]);
            error = other > error ? other : error;
            other = distance((n3 - n1) * unit, edge[2] - edge[0]);
            error = other > error ? other : error;
            other = distance((n3 - n2) * unit, edge[2] - edge[1]);
            error = other > error ? other : error;
            if (error < least)
            {
                least = error;
                best->divider = divider;
                best->t1 = n1;
                best->t2 = n2 - n1;
                best->t3 = n3 - n2;
            }
        }
    }

    return least != ~0u;
}

// The stream on the pin; null when it has none.
static struct stream *find(int pin)
{
    for (unsigned int i = 0; i < STREAM_COUNT; i++)
    {
        if (streams[i].pin == (unsigned int)pin + 1u)
        {
            return &streams[i];
        }
    }

    return 0;
}

void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high,
    chipsharp_i32 period, chipsharp_i32 reset)
{
    if (pin < 0 || pin >= PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: a bit stream's pin on the RP2350A "
            "is GPIO 0 to 29. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period > PERIOD_MAX || reset < 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period "
            "<= 1000000 ns and a reset of 0 ns or more: not {0}, {1}, {2} and {3}. (Parameter 'period')",
            zero_high, one_high, period, reset);
    }

    struct stream *stream = find(pin);
    for (unsigned int i = 0; stream == 0 && i < STREAM_COUNT; i++)
    {
        stream = streams[i].pin == 0 ? &streams[i] : 0;
    }

    if (stream == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot be a bit stream: PIO0's and "
            "PIO1's 8 state machines drive 8 other pins already.", pin, 0, 0, 0);
    }

    stream->reset = ((unsigned int)reset + 999u) / 1000u;
    unsigned int index = (unsigned int)(stream - streams);
    unsigned int pio = index >> 2;
    if (stream->pin != 0 && stream->zero_high == zero_high && stream->one_high == one_high && stream->period == period)
    {
        // the same pin at the same times: as it is, the pin given back to the PIO should Pin have taken it meanwhile
        rp2350_select_function(pin, FUNCTION_PIO0 + pio);
        return;
    }

    struct parts parts;
    if (!nearest(zero_high, one_high, period, &parts))
    {
        chipsharp_hardware_failure("System.ArgumentException: The RP2350's PIO cannot make bits of {2} ns high for {0} "
            "or {1} ns: at 150 MHz each part (the 0's high, the rest of the 1's, the 1's low) must be 1 to 16 cycles "
            "of a divider of 1 to 65535. (Parameter 'period')", zero_high, one_high, period, 0);
    }

    unsigned int sm = index & 3u;
    unsigned int base = PIO_BASE(pio);
    unsigned int offset = 4u * sm;
    if ((pio_started & (1u << pio)) == 0)
    {
        // the PIO through a reset and out of it: no state machine of it runs yet
        rp2350_reset(1u << (RESET_PIO0_BIT + pio));
        pio_started |= 1u << pio;
    }

    // the state machine stopped (the pin keeps its level), its program, its settings, its FIFOs (FJOIN clears them)
    REG(PIO_REGISTER(base, PIO0_CTRL)) = REG(PIO_REGISTER(base, PIO0_CTRL)) & ~CTRL_SM_ENABLE(sm) & 0xfu;
    REG(PIO_REGISTER(base, PIO0_INSTR_MEM0) + 4u * (offset + 0u)) = OUT_X_1 | SIDE(0) | DELAY(parts.t3);
    REG(PIO_REGISTER(base, PIO0_INSTR_MEM0) + 4u * (offset + 1u)) = JMP_NOT_X(offset + 3u) | SIDE(1) | DELAY(parts.t1);
    REG(PIO_REGISTER(base, PIO0_INSTR_MEM0) + 4u * (offset + 2u)) = JMP(offset) | SIDE(1) | DELAY(parts.t2);
    REG(PIO_REGISTER(base, PIO0_INSTR_MEM0) + 4u * (offset + 3u)) = NOP | SIDE(0) | DELAY(parts.t2);
    REG(SM_REGISTER(base, sm, PIO0_SM0_CLKDIV)) = parts.divider << 16;
    REG(SM_REGISTER(base, sm, PIO0_SM0_EXECCTRL)) = EXECCTRL_WRAP(offset + 3u, offset);
    REG(SM_REGISTER(base, sm, PIO0_SM0_SHIFTCTRL)) = SHIFTCTRL_STREAM;
    REG(SM_REGISTER(base, sm, PIO0_SM0_PINCTRL)) = PINCTRL_STREAM(pin);
    REG(PIO_REGISTER(base, PIO0_FDEBUG)) = FDEBUG_ALL(sm);
    REG(PIO_REGISTER(base, PIO0_CTRL)) = (REG(PIO_REGISTER(base, PIO0_CTRL)) & 0xfu) | CTRL_SM_RESTART(sm)
        | CTRL_CLKDIV_RESTART(sm);

    // the pin an output of the state machine, low, and the program from its start
    REG(SM_REGISTER(base, sm, PIO0_SM0_INSTR)) = SET_PINS_0;
    REG(SM_REGISTER(base, sm, PIO0_SM0_INSTR)) = SET_PINDIRS_1;
    REG(SM_REGISTER(base, sm, PIO0_SM0_INSTR)) = JMP(offset);

    // the pad's input on and its output not disabled, the pin the PIO's, then the pad's isolation off
    rp2350_select_function(pin, FUNCTION_PIO0 + pio);

    // running: it stalls at out x, 1 with the line low, until the first byte
    REG(PIO_REGISTER(base, PIO0_CTRL)) = (REG(PIO_REGISTER(base, PIO0_CTRL)) & 0xfu) | CTRL_SM_ENABLE(sm);

    unsigned int bit = (parts.t1 + parts.t2 + parts.t3) * parts.divider; // cycles of clk_sys
    stream->drain = (8u * bit + CLK_SYS_MHZ - 1u) / CLK_SYS_MHZ + 1u;
    stream->zero_high = zero_high;
    stream->one_high = one_high;
    stream->period = period;
    stream->pin = (unsigned int)pin + 1u;
}

void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct stream *stream = pin >= 0 && pin < PIN_COUNT ? find(pin) : 0;
    if (stream == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} is not a bit stream: call "
            "Bitstream.Open({0}, zeroHigh, oneHigh, period, reset) first.", pin, 0, 0, 0);
    }

    if (count <= 0)
    {
        return;
    }

    unsigned int index = (unsigned int)(stream - streams);
    unsigned int sm = index & 3u;
    unsigned int base = PIO_BASE(index >> 2);
    for (int i = 0; i < count; i++)
    {
        while (REG(PIO_REGISTER(base, PIO0_FSTAT)) & FSTAT_TXFULL(sm))
        {
        }

        REG(PIO_REGISTER(base, PIO0_TXF0) + 4u * sm) = (unsigned int)data[i] << 24;
    }

    while ((REG(PIO_REGISTER(base, PIO0_FSTAT)) & FSTAT_TXEMPTY(sm)) == 0)
    {
    }

    // the last byte is the state machine's now: 8 bits at most, watched on the timer
    u32 start = rp2350_timer_low();
    while (rp2350_timer_low() - start < stream->drain)
    {
    }

    ChipSharp_Runtime_DelayMicroseconds((int)stream->reset);
}
