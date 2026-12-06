// ChipSharp runtime for the Raspberry Pi RP2040: bit streams (ChipSharp.Hardware.Bitstream), a pin timed by PIO.
//
// Freestanding, like rp2040_runtime.c. A bit stream is a pin a PIO state machine drives, bit by bit, for parts that take
// their data as pulses on one wire (WS2812, SK6812 and their kin): each bit a high, then a low, period nanoseconds in
// all, high for zero_high of them for a 0 and one_high for a 1, each byte's most significant bit first. The program is
// pico-sdk's ws2812.pio (pico-examples, pio/ws2812, BSD-3-Clause), with its three delays and its clock divider worked
// out from the times asked for rather than fixed:
//
//   o+0  out x, 1      side 0 [T3 - 1]   the next bit into X; the line low (the end of the bit before), T3 cycles
//   o+1  jmp !x, o+3   side 1 [T1 - 1]   the line high, T1 cycles: every bit starts so
//   o+2  jmp o+0       side 1 [T2 - 1]   a 1: high T2 cycles more
//   o+3  nop           side 0 [T2 - 1]   a 0: low T2 cycles (then the wrap to o+0, T3 more)
//
// so a 0 is high T1 and low T2 + T3, a 1 high T1 + T2 and low T3, a bit T1 + T2 + T3 cycles of the state machine; with
// autopull at 8 bits, shifting left, out x, 1 stalls when the TX FIFO is empty, and as it stalls its side-set still
// drives the line low ("Side-set still takes place when instruction stalls", ws2812.pio): the line rests low between
// writes. pico-sdk's constants are T1 3, T2 3, T3 4 at 800 kHz (a divider of 125 MHz / 8 MHz, 15.625); here T1, T2 and
// T3 are 1 to 16 (one side-set bit leaves 4 bits of delay: datasheet 3.5.1) and the divider a whole number, 1 to
// 65535, so that every edge is on a cycle of clk_sys and no fractional divider's jitter moves it (3.5.5): the
// divider and parts whose four times, a 0's high and low and a 1's high and low, are nearest the ones asked for.
//
// The instructions (datasheet 3.4, Table 1: bits 15-13 the opcode, 12-8 the delay and side-set, side-set in the high
// bits of that field, 7-0 the operands; pico-sdk's hardware/pio_instructions.h): OUT 0x6000 with destination X (1 << 5)
// and a count of 1, 0x6021; JMP 0x0000 with the condition !X (1 << 5) and the address; NOP is MOV Y, Y, 0xa042; SET
// 0xe000 with destination PINS (0) or PINDIRS (4 << 5). With T1, T2, T3 = 3, 3, 4 at offset 0 these are pioasm's
// 0x6321, 0x1223, 0x1200, 0xa242 for ws2812.pio (and with its earlier 2, 5, 3, 0x6221, 0x1123, 0x1400, 0xa442).
//
//   ChipSharp_Runtime_BitstreamOpen    Bitstream.Open: the pin a state machine's, low: PIO0's state machines 0-3, then
//                                      PIO1's (8 pins at once), each its own copy of the program at 4 * its number in its
//                                      PIO's instruction memory; the PIO out of reset when its first pin opens. Its
//                                      registers as pico-sdk's ws2812_program_init and pio_sm_init set them (datasheet
//                                      3.7): PINCTRL side-set base and SET base the pin, side-set count 1, SET count 1;
//                                      EXECCTRL the wrap from o+3 to o; SHIFTCTRL autopull at 8 bits, OUT shifting left,
//                                      the TX FIFO joined (8 deep); CLKDIV the divider; then SM_RESTART and
//                                      CLKDIV_RESTART, set pins 0 and set pindirs 1 executed (the pin an output, low),
//                                      jmp o, the pin given to the PIO (function 6 for PIO0, 7 for PIO1: datasheet
//                                      2.19.2) and the state machine enabled. The same pin and times again change
//                                      nothing but the reset.
//   ChipSharp_Runtime_BitstreamWrite   Bitstream.Write: each byte into the TX FIFO (TXFn, the byte in bits 31-24) once it
//                                      has room (FSTAT's TXFULL), then until it is empty (TXEMPTY): the last byte is in
//                                      the state machine; the timer watched for 8 bits' time (not slept through, so that
//                                      a simulator steps the PIO meanwhile), then the reset slept through
//                                      (ChipSharp_Runtime_DelayMicroseconds): the line low from the last bit on.
//
// The PIO times every bit itself, so an interrupt during a write does not change one: it only stretches the low before
// the next byte once the FIFO (8 bytes) and the state machine (1) have run dry, 8 bits' time each (some 90 us for a
// WS2812's 1.25 us bits), which a long enough handler can (the LEDs then take that low for their reset).
//
// A pin the chip does not have, times it cannot make, a ninth pin, and a pin written before Bitstream.Open stop the
// program (chipsharp_hardware_failure, rp2040_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"

#define REG(address) (*(volatile unsigned int *)(address))

#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

#define CLK_SYS_MHZ 125u

#define RESETS_RESET 0x4000c000u
#define RESETS_RESET_DONE 0x4000c008u
// PIO0 is bit 10, PIO1 bit 11 (datasheet 2.14.3, RESET)
#define RESET_PIO0_BIT 10u

#define IO_BANK0_GPIO0_CTRL 0x40014004u
#define PADS_BANK0_GPIO0 0x4001c004u
#define IO_BANK0_GPIO_CTRL(pin) (IO_BANK0_GPIO0_CTRL + 8u * (unsigned int)(pin))
#define PADS_BANK0_GPIO(pin) (PADS_BANK0_GPIO0 + 4u * (unsigned int)(pin))
#define PAD_INPUT_ENABLE (1u << 6)
#define PAD_OUTPUT_DISABLE (1u << 7)
// GPIOn_CTRL's FUNCSEL: 6 pio0, 7 pio1 (datasheet 2.19.2)
#define FUNCTION_PIO0 6u
#define PIN_COUNT 30

// the timer's count of microseconds, its low 32 bits
#define TIMER_TIMERAWL 0x40054028u

// PIO0's registers (datasheet 3.7); PIO1's are PIO0's 0x100000 on, each state machine's 0x18 after the one before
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

__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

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

void ChipSharp_Runtime_BitstreamOpen(int pin, int zero_high, int one_high, int period, int reset)
{
    if (pin < 0 || pin >= PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} does not exist: a bit stream's pin on the RP2040 "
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
        REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_PIO0 + pio;
        return;
    }

    struct parts parts;
    if (!nearest(zero_high, one_high, period, &parts))
    {
        chipsharp_hardware_failure("System.ArgumentException: The RP2040's PIO cannot make bits of {2} ns high for {0} "
            "or {1} ns: at 125 MHz each part (the 0's high, the rest of the 1's, the 1's low) must be 1 to 16 cycles "
            "of a divider of 1 to 65535. (Parameter 'period')", zero_high, one_high, period, 0);
    }

    unsigned int sm = index & 3u;
    unsigned int base = PIO_BASE(pio);
    unsigned int offset = 4u * sm;
    if ((pio_started & (1u << pio)) == 0)
    {
        // the PIO through a reset and out of it: no state machine of it runs yet
        unsigned int block = 1u << (RESET_PIO0_BIT + pio);
        REG(RESETS_RESET + ALIAS_SET) = block;
        REG(RESETS_RESET + ALIAS_CLEAR) = block;
        while ((REG(RESETS_RESET_DONE) & block) == 0)
        {
        }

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

    // the pad's input on and its output not disabled, the pin the PIO's
    unsigned int pad = REG(PADS_BANK0_GPIO(pin));
    REG(PADS_BANK0_GPIO(pin)) = (pad & ~PAD_OUTPUT_DISABLE) | PAD_INPUT_ENABLE;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_PIO0 + pio;

    // running: it stalls at out x, 1 with the line low, until the first byte
    REG(PIO_REGISTER(base, PIO0_CTRL)) = (REG(PIO_REGISTER(base, PIO0_CTRL)) & 0xfu) | CTRL_SM_ENABLE(sm);

    unsigned int bit = (parts.t1 + parts.t2 + parts.t3) * parts.divider; // cycles of clk_sys
    stream->drain = (8u * bit + CLK_SYS_MHZ - 1u) / CLK_SYS_MHZ + 1u;
    stream->zero_high = zero_high;
    stream->one_high = one_high;
    stream->period = period;
    stream->pin = (unsigned int)pin + 1u;
}

void ChipSharp_Runtime_BitstreamWrite(int pin, const unsigned char *data, int count)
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
    unsigned int start = REG(TIMER_TIMERAWL);
    while (REG(TIMER_TIMERAWL) - start < stream->drain)
    {
    }

    ChipSharp_Runtime_DelayMicroseconds((int)stream->reset);
}
