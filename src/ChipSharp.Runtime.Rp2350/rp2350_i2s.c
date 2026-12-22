// ChipSharp runtime for the Raspberry Pi RP2350: I2S audio (ChipSharp.Hardware.I2s), a PIO state machine with DMA.
// rp2040_i2s.c at the RP2350's clock (150 MHz), RESETS bits (DMA 2, PIO1 12: datasheet 7.5), pads (rp2350_chip.h: a
// pad's isolation cleared once the pin is the PIO's) and DMA (datasheet 12.6: the RP2040's channels, aliases and DREQs
// at the same addresses, DREQ_PIO1_TX0 8 and DREQ_PIO1_RX0 12; CTRL's fields moved up by the read and write
// reversals, INCR_READ_REV 5 and INCR_WRITE_REV 7: INCR_WRITE 6, RING_SIZE 11-8, RING_SEL 12, CHAIN_TO 16-13, TREQ_SEL
// 22-17, IRQ_QUIET 23, BUSY 26; CHAN_ABORT at 0x464), with the messages of armv7m_console_failures.c's
// chipsharp_hardware_failure. The PIO is the RP2040's for all this file uses (datasheet 11: the same registers at the
// same addresses, PIO1 at 0x50300000, the same instructions), and so are the program, the rings and the channels: see
// rp2040_i2s.c, which says why each is so.
//
// The PIO. PIO1, as Bitstream's 5th to 8th pins (rp2350_bitstream.c, which puts PIO1 through a reset when its 5th pin
// opens and loads its 0-15), so with I2S a program has 4 bit streams; the pulse counters are on PIO2
// (rp2350_pulse_counter.c). PIO1 out of reset here only while it is in reset, the program at 0-11, the lowest state
// machine that does not run. The M33 may hold a store in its write buffer: a DMB before a block is queued and before the
// state machine starts makes the program's writes the DMA's to read (the BARRIER).
//
//   ChipSharp_Runtime_I2sOpen       the checks, the state machine and its program, the channels started, the pins PIO1's
//   ChipSharp_Runtime_I2sRead       slots from rx_ring, waiting for D_RX to have written them
//   ChipSharp_Runtime_I2sWrite      slots into tx_ring's blocks, each queued once full, waiting for a free one
//   ChipSharp_Runtime_I2sAvailable  the slots D_RX has written that Read has not taken
//   ChipSharp_Runtime_I2sClose      the state machine and the channels stopped, the pins SIO's inputs

#include "rp2350_chip.h"

#define CLK_SYS_HZ RP2350_CLK_SYS_HZ

#define RESET_DMA (1u << 2)   // datasheet 7.5, RESET: DMA bit 2, PIO1 bit 12
#define RESET_PIO1 (1u << 12)

#define FUNCTION_PIO1 7u // GPIOn_CTRL's FUNCSEL (datasheet 9.4, Table 677)
#define PIN_COUNT RP2350_PIN_COUNT

// PIO1's registers (datasheet 11.7), each state machine's 0x18 after the one before
#define PIO1_CTRL 0x50300000u
#define PIO1_FSTAT 0x50300004u
#define PIO1_FDEBUG 0x50300008u
#define PIO1_TXF0 0x50300010u
#define PIO1_RXF0 0x50300020u
#define PIO1_INSTR_MEM0 0x50300048u
#define PIO1_SM0_CLKDIV 0x503000c8u
#define PIO1_SM0_EXECCTRL 0x503000ccu
#define PIO1_SM0_SHIFTCTRL 0x503000d0u
#define PIO1_SM0_INSTR 0x503000d8u
#define PIO1_SM0_PINCTRL 0x503000dcu
#define SM_STRIDE 0x18u
#define SM(sm, first) ((first) + SM_STRIDE * (unsigned int)(sm))
#define MACHINES 4

#define CTRL_SM_ENABLE(sm) (1u << (sm))
#define CTRL_SM_RESTART(sm) (1u << (4 + (sm)))
#define CTRL_CLKDIV_RESTART(sm) (1u << (8 + (sm)))
#define FSTAT_RXEMPTY(sm) (1u << (8 + (sm)))
#define FDEBUG_ALL(sm) (0x01010101u << (sm))
// EXECCTRL: WRAP_TOP (16-12), WRAP_BOTTOM (11-7); SIDE_EN 0: the side-set on every instruction
#define EXECCTRL_WRAP(top, bottom) (((unsigned int)(top) << 12) | ((unsigned int)(bottom) << 7))
// SHIFTCTRL: FJOIN_RX (31), PULL_THRESH (29-25) and PUSH_THRESH (24-20), 0 for 32; OUT_SHIFTDIR and IN_SHIFTDIR 0 (19,
// 18: left, the most significant bit first); AUTOPULL (17), AUTOPUSH (16)
#define SHIFTCTRL_FJOIN_RX (1u << 31)
#define SHIFTCTRL_THRESH(bits) ((((unsigned int)(bits) & 31u) << 25) | (((unsigned int)(bits) & 31u) << 20))
#define SHIFTCTRL_AUTOPULL (1u << 17)
#define SHIFTCTRL_AUTOPUSH (1u << 16)
// PINCTRL: SIDESET_COUNT (31-29), SET_COUNT (28-26), OUT_COUNT (25-20), IN_BASE (19-15), SIDESET_BASE (14-10), SET_BASE
// (9-5), OUT_BASE (4-0)
#define PINCTRL_SET(base, count) (((unsigned int)(count) << 26) | ((unsigned int)(base) << 5))

// The instructions (datasheet 11.4; pico-sdk's pio_instructions.h)
#define SIDE(value) ((unsigned int)(value) << 11)
#define DELAY(cycles) ((unsigned int)(cycles) << 8)
#define OUT_PINS_1 0x6001u
#define IN_PINS_1 0x4001u
#define JMP_X_DEC(address) (0x0040u | (unsigned int)(address))
#define JMP(address) (0x0000u | (unsigned int)(address))
#define SET_X(value) (0xe020u | (unsigned int)(value))
#define SET_PINS(value) (0xe000u | (unsigned int)(value))
#define SET_PINDIRS(value) (0xe080u | (unsigned int)(value))
#define NOP 0xa042u
#define PROGRAM_AT 0u
#define PROGRAM_LENGTH 12u

// The DMA's registers (datasheet 12.6.10): channel n's 0x40 * n on
#define DMA_BASE 0x50000000u
#define DMA_CHANNEL(n) (DMA_BASE + 0x40u * (unsigned int)(n))
#define DMA_READ_ADDR(n) (DMA_CHANNEL(n) + 0x00u)
#define DMA_WRITE_ADDR(n) (DMA_CHANNEL(n) + 0x04u)
#define DMA_TRANS_COUNT(n) (DMA_CHANNEL(n) + 0x08u)
#define DMA_CTRL_TRIG(n) (DMA_CHANNEL(n) + 0x0cu)
#define DMA_AL1_CTRL(n) (DMA_CHANNEL(n) + 0x10u)
#define DMA_AL2_WRITE_ADDR_TRIG(n) (DMA_CHANNEL(n) + 0x2cu)
#define DMA_AL3_READ_ADDR_TRIG(n) (DMA_CHANNEL(n) + 0x3cu)
#define DMA_CHAN_ABORT (DMA_BASE + 0x464u)
#define DMA_EN (1u << 0)
#define DMA_WORDS (2u << 2)
#define DMA_INCR_READ (1u << 4)
#define DMA_INCR_WRITE (1u << 6)
#define DMA_RING(bytes_log2, on_write) (((unsigned int)(bytes_log2) << 8) | ((on_write) ? (1u << 12) : 0u))
#define DMA_CHAIN_TO(n) ((unsigned int)(n) << 13)
#define DMA_TREQ(dreq) ((unsigned int)(dreq) << 17)
#define DMA_IRQ_QUIET (1u << 23)
#define DMA_BUSY (1u << 26)
#define DREQ_PIO1_TX(sm) (8u + (unsigned int)(sm))
#define DREQ_PIO1_RX(sm) (12u + (unsigned int)(sm))
#define TREQ_UNPACED 0x3fu

#define D_RX 7u
#define C_RX 8u
#define D_TX 9u
#define C_TX 10u
#define Z_TX 11u

// The rings: BLOCK words a block, 16 blocks received (2048 slots: 21 ms of stereo at 48 kHz, 64 ms of a 16 kHz
// microphone), 8 sent; the lists aligned to their size, as a ring of the DMA needs (12.6.2.3)
#define BLOCK 128u
#define RX_BLOCKS 16u
#define RX_SLOTS (RX_BLOCKS * BLOCK)
#define RX_LIST_LOG2 6u // 16 addresses, 64 bytes
#define TX_BLOCKS 8u
#define TX_LIST_LOG2 5u // 8 addresses, 32 bytes

#define SAMPLE_RATE_MIN 8000
#define SAMPLE_RATE_MAX 96000

static unsigned int rx_ring[RX_SLOTS];
static unsigned int tx_ring[TX_BLOCKS * BLOCK];
static unsigned int silence[BLOCK];
static unsigned int *volatile rx_list[RX_BLOCKS] __attribute__((aligned(64)));
static unsigned int *volatile tx_queue[TX_BLOCKS] __attribute__((aligned(32)));
static unsigned int *volatile silence_address;

// The program's memory accesses done, in order, before what comes after: the DMA reads and writes the rings behind the
// compiler's back, and the M33's write buffer may hold a store (no cache on the SRAM: a DMB is all it takes)
#define BARRIER() __asm volatile("dmb" ::: "memory")

// The bus: open, what it does, and where Read and Write are
static struct
{
    unsigned char open, receive, transmit, channels, bits, sm;
    signed char pins[4];        // SCK, WS, data in, data out (-1 for none)
    unsigned int rx_read;       // the next slot Read takes, 0 to RX_SLOTS - 1
    unsigned int tx_block;      // the block Write fills
    unsigned int tx_fill;       // its slots written so far
} bus;

// I2sChannels
#define CHANNELS_STEREO 0u
#define CHANNELS_LEFT 1u
#define CHANNELS_RIGHT 2u
#define CHANNELS_MONO 3u

static void check_bus(int number)
{
    if (number != 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: I2S bus {0} does not exist: the RP2350 has one, "
            "bus 0 (a state machine of PIO1). (Parameter 'bus')", number, 0, 0, 0);
    }
}

static void check_pin(int pin, int none_allowed)
{
    if ((pin < 0 || pin >= PIN_COUNT) && !(none_allowed && pin == -1))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} does not exist: an I2S pin on the RP2350 "
            "is GPIO 0 to 29 (-1 for no data pin). (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// Stops the channels: EN off first, the control channels before their data channels (so none starts another), then an
// abort, then until none is busy (datasheet 2.5.6.3, and erratum RP2040-E13: a chained channel aborted while EN is on can
// start again)
static void stop_channels(void)
{
    static const unsigned char order[5] = { C_RX, Z_TX, C_TX, D_RX, D_TX };
    for (unsigned int i = 0; i < 5u; i++)
    {
        REG(DMA_AL1_CTRL(order[i])) = DMA_CHAIN_TO(order[i]);
    }

    REG(DMA_CHAN_ABORT) = (1u << D_RX) | (1u << C_RX) | (1u << D_TX) | (1u << C_TX) | (1u << Z_TX);
    for (unsigned int i = 0; i < 5u; i++)
    {
        for (unsigned int wait = 0; wait < 100000u && (REG(DMA_CTRL_TRIG(order[i])) & DMA_BUSY) != 0; wait++)
        {
        }
    }
}

void ChipSharp_Runtime_I2sClose(int number)
{
    if (number != 0 || !bus.open)
    {
        return;
    }

    REG(PIO1_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(bus.sm);
    stop_channels();
    for (unsigned int i = 0; i < 4u; i++)
    {
        if (bus.pins[i] >= 0)
        {
            REG(SIO_GPIO_OE_CLR) = 1u << bus.pins[i];
            rp2350_select_function(bus.pins[i], FUNCTION_SIO);
        }
    }

    bus.open = 0;
}

// A state machine of PIO1 that does not run (the counters' and Bitstream's run while they are theirs), from 0 up
static int free_machine(void)
{
    for (int sm = 0; sm < MACHINES; sm++)
    {
        if ((REG(PIO1_CTRL) & CTRL_SM_ENABLE(sm)) == 0)
        {
            return sm;
        }
    }

    return -1;
}

static void unreset(unsigned int blocks)
{
    if ((REG(RESETS_RESET) & blocks) != 0)
    {
        rp2350_unreset(REG(RESETS_RESET) & blocks);
    }
}

void ChipSharp_Runtime_I2sOpen(int number, int sck, int ws, int data_in, int data_out, int sample_rate, int bits,
    int channels)
{
    check_bus(number);
    check_pin(sck, 0);
    check_pin(ws, 0);
    check_pin(data_in, 1);
    check_pin(data_out, 1);
    if (ws != sck + 1)
    {
        chipsharp_hardware_failure("System.ArgumentException: On the RP2350 an I2S bus's WS is the GPIO after its SCK "
            "(GPIO {1} for SCK on GPIO {0}), not GPIO {2}: PIO drives the two as a pair of side-set pins. (Parameter 'ws')",
            sck, sck + 1, ws, 0);
    }

    if (data_in == -1 && data_out == -1)
    {
        chipsharp_hardware_failure("System.ArgumentException: An I2S bus needs a data pin: dataIn, dataOut or both (-1 "
            "is for the one it does not use). (Parameter 'dataIn')", 0, 0, 0, 0);
    }

    if (data_in == sck || data_in == ws || data_out == sck || data_out == ws || (data_in >= 0 && data_in == data_out))
    {
        chipsharp_hardware_failure("System.ArgumentException: SCK, WS and each data line need a pin of their own: GPIO "
            "{0}, {1}, {2} and {3}. (Parameter 'dataIn')", sck, ws, data_in, data_out);
    }

    if (sample_rate < SAMPLE_RATE_MIN || sample_rate > SAMPLE_RATE_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An I2S sample rate on the RP2350 is 8000 to 96000 "
            "Hz, not {0}. (Parameter 'sampleRate')", sample_rate, 0, 0, 0);
    }

    if (bits != 16 && bits != 32)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An I2S slot is 16 or 32 bits, not {0}: a 24-bit "
            "part (an INMP441) sends its samples in 32-bit slots. (Parameter 'bits')", bits, 0, 0, 0);
    }

    if (channels < 0 || channels > 3)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: I2S channels are an I2sChannels, 0 to 3 "
            "(Stereo, Left, Right, Mono), not {0}. (Parameter 'channels')", channels, 0, 0, 0);
    }

    ChipSharp_Runtime_I2sClose(0);
    unreset(RESET_PIO1 | RESET_DMA);
    int sm = free_machine();
    if (sm < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} needs a state machine of PIO1, and all 4 "
            "run (pulse counters, and Bitstream's 5th to 8th pins).", number, 0, 0, 0);
    }

    bus.receive = data_in >= 0;
    bus.transmit = data_out >= 0;
    bus.channels = (unsigned char)channels;
    bus.bits = (unsigned char)bits;
    bus.sm = (unsigned char)sm;
    bus.pins[0] = (signed char)sck;
    bus.pins[1] = (signed char)ws;
    bus.pins[2] = (signed char)data_in;
    bus.pins[3] = (signed char)data_out;
    bus.rx_read = 0;
    bus.tx_block = 0;
    bus.tx_fill = 0;

    // the program, its OUT and IN made NOPs for a direction the bus does not have
    unsigned int out = bus.transmit ? OUT_PINS_1 : NOP;
    unsigned int in = bus.receive ? IN_PINS_1 : NOP;
    unsigned int count = (unsigned int)bits - 2u;
    const unsigned short program[PROGRAM_LENGTH] =
    {
        (unsigned short)(out | SIDE(0) | DELAY(1)),
        (unsigned short)(in | SIDE(1)),
        (unsigned short)(JMP_X_DEC(PROGRAM_AT + 0u) | SIDE(1)),
        (unsigned short)(out | SIDE(2) | DELAY(1)),
        (unsigned short)(in | SIDE(3)),
        (unsigned short)(SET_X(count) | SIDE(3)),
        (unsigned short)(out | SIDE(2) | DELAY(1)),
        (unsigned short)(in | SIDE(3)),
        (unsigned short)(JMP_X_DEC(PROGRAM_AT + 6u) | SIDE(3)),
        (unsigned short)(out | SIDE(0) | DELAY(1)),
        (unsigned short)(in | SIDE(1)),
        (unsigned short)(SET_X(count) | SIDE(1)),
    };
    for (unsigned int i = 0; i < PROGRAM_LENGTH; i++)
    {
        REG(PIO1_INSTR_MEM0 + 4u * (PROGRAM_AT + i)) = program[i];
    }

    // the divider: clk_sys over 4 cycles a bit, 2 * bits bits a frame, in 256ths (16.8 fixed point)
    unsigned long long frame = 8ull * (unsigned int)bits * (unsigned int)sample_rate;
    unsigned int divider = (unsigned int)(((unsigned long long)CLK_SYS_HZ * 256u + frame / 2u) / frame);

    unsigned int shiftctrl = SHIFTCTRL_THRESH(bits) | (bus.transmit ? SHIFTCTRL_AUTOPULL : 0u)
        | (bus.receive ? SHIFTCTRL_AUTOPUSH : 0u);
    REG(SM(sm, PIO1_SM0_CLKDIV)) = (divider >> 8) << 16 | (divider & 255u) << 8;
    REG(SM(sm, PIO1_SM0_EXECCTRL)) = EXECCTRL_WRAP(PROGRAM_AT + PROGRAM_LENGTH - 1u, PROGRAM_AT);
    // the FIFOs emptied: FJOIN_RX set for a moment empties both (datasheet 3.7, SM0_SHIFTCTRL), and what a simulator
    // keeps read out
    REG(SM(sm, PIO1_SM0_SHIFTCTRL)) = shiftctrl | SHIFTCTRL_FJOIN_RX;
    REG(SM(sm, PIO1_SM0_SHIFTCTRL)) = shiftctrl;
    while ((REG(PIO1_FSTAT) & FSTAT_RXEMPTY(sm)) == 0)
    {
        (void)REG(PIO1_RXF0 + 4u * (unsigned int)sm);
    }

    REG(PIO1_FDEBUG) = FDEBUG_ALL(sm);
    REG(PIO1_CTRL + ALIAS_SET) = CTRL_SM_RESTART(sm) | CTRL_CLKDIV_RESTART(sm);

    // the pins' directions and levels, through SET on each in turn: SCK and WS outputs, low; data out an output, low;
    // data in an input
    REG(SM(sm, PIO1_SM0_PINCTRL)) = PINCTRL_SET(sck, 2);
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINS(0);
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINDIRS(3);
    if (bus.transmit)
    {
        REG(SM(sm, PIO1_SM0_PINCTRL)) = PINCTRL_SET(data_out, 1);
        REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINS(0);
        REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINDIRS(1);
    }

    if (bus.receive)
    {
        REG(SM(sm, PIO1_SM0_PINCTRL)) = PINCTRL_SET(data_in, 1);
        REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINDIRS(0);
    }

    // side-set 2 pins from SCK; IN from data in; OUT 1 pin, data out
    REG(SM(sm, PIO1_SM0_PINCTRL)) = (2u << 29) | (bus.transmit ? (1u << 20) | (unsigned int)data_out : 0u)
        | ((unsigned int)(bus.receive ? data_in : 0) << 15) | ((unsigned int)sck << 10);
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_X(count);
    REG(SM(sm, PIO1_SM0_INSTR)) = JMP(PROGRAM_AT);

    for (unsigned int i = 0; i < 4u; i++)
    {
        if (bus.pins[i] >= 0)
        {
            // the pad's input on and its output not disabled, the pin PIO1's, then the pad's isolation off
            rp2350_select_function(bus.pins[i], FUNCTION_PIO1);
        }
    }

    // the channels, before the state machine runs, so its first slots are there
    BARRIER();
    if (bus.receive)
    {
        for (unsigned int i = 0; i < RX_BLOCKS; i++)
        {
            rx_list[i] = &rx_ring[i * BLOCK];
        }

        REG(DMA_READ_ADDR(D_RX)) = PIO1_RXF0 + 4u * (unsigned int)sm;
        REG(DMA_TRANS_COUNT(D_RX)) = BLOCK;
        REG(DMA_AL1_CTRL(D_RX)) = DMA_EN | DMA_WORDS | DMA_INCR_WRITE | DMA_TREQ(DREQ_PIO1_RX(sm)) | DMA_CHAIN_TO(C_RX)
            | DMA_IRQ_QUIET;
        REG(DMA_READ_ADDR(C_RX)) = (unsigned int)rx_list;
        REG(DMA_WRITE_ADDR(C_RX)) = DMA_AL2_WRITE_ADDR_TRIG(D_RX);
        REG(DMA_TRANS_COUNT(C_RX)) = 1u;
        REG(DMA_CTRL_TRIG(C_RX)) = DMA_EN | DMA_WORDS | DMA_INCR_READ | DMA_RING(RX_LIST_LOG2, 0)
            | DMA_TREQ(TREQ_UNPACED) | DMA_CHAIN_TO(C_RX) | DMA_IRQ_QUIET;
    }

    if (bus.transmit)
    {
        silence_address = silence;
        for (unsigned int i = 0; i < TX_BLOCKS; i++)
        {
            tx_queue[i] = silence;
        }

        REG(DMA_WRITE_ADDR(D_TX)) = PIO1_TXF0 + 4u * (unsigned int)sm;
        REG(DMA_TRANS_COUNT(D_TX)) = BLOCK;
        REG(DMA_AL1_CTRL(D_TX)) = DMA_EN | DMA_WORDS | DMA_INCR_READ | DMA_TREQ(DREQ_PIO1_TX(sm)) | DMA_CHAIN_TO(C_TX)
            | DMA_IRQ_QUIET;
        REG(DMA_READ_ADDR(Z_TX)) = (unsigned int)&silence_address;
        REG(DMA_WRITE_ADDR(Z_TX)) = (unsigned int)tx_queue;
        REG(DMA_TRANS_COUNT(Z_TX)) = 1u;
        REG(DMA_AL1_CTRL(Z_TX)) = DMA_EN | DMA_WORDS | DMA_INCR_WRITE | DMA_RING(TX_LIST_LOG2, 1)
            | DMA_TREQ(TREQ_UNPACED) | DMA_CHAIN_TO(Z_TX) | DMA_IRQ_QUIET;
        REG(DMA_READ_ADDR(C_TX)) = (unsigned int)tx_queue;
        REG(DMA_WRITE_ADDR(C_TX)) = DMA_AL3_READ_ADDR_TRIG(D_TX);
        REG(DMA_TRANS_COUNT(C_TX)) = 1u;
        REG(DMA_CTRL_TRIG(C_TX)) = DMA_EN | DMA_WORDS | DMA_INCR_READ | DMA_RING(TX_LIST_LOG2, 0)
            | DMA_TREQ(TREQ_UNPACED) | DMA_CHAIN_TO(Z_TX) | DMA_IRQ_QUIET;
    }

    bus.open = 1;
    BARRIER();
    REG(PIO1_CTRL + ALIAS_SET) = CTRL_SM_ENABLE(sm);
}

static void check_open(int number)
{
    check_bus(number);
    if (!bus.open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} is not open: call I2s.Open first.",
            number, 0, 0, 0);
    }
}

// The slot D_RX writes next, 0 to RX_SLOTS - 1: the 16 blocks are one ring in a row, so its WRITE_ADDR says (at the
// ring's end, its start)
static unsigned int rx_written(void)
{
    return ((REG(DMA_WRITE_ADDR(D_RX)) - (unsigned int)rx_ring) / 4u) % RX_SLOTS;
}

// The samples waiting: slots with both channels, frames with one (Read takes one slot of each frame)
static unsigned int rx_waiting(void)
{
    unsigned int slots = (rx_written() - bus.rx_read) % RX_SLOTS;
    BARRIER();
    return bus.channels == CHANNELS_STEREO ? slots : slots / 2u;
}

int ChipSharp_Runtime_I2sAvailable(int number)
{
    check_open(number);
    return bus.receive ? (int)rx_waiting() : 0;
}

void ChipSharp_Runtime_I2sRead(int number, unsigned char *data, int count, int width)
{
    check_open(number);
    if (!bus.receive)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} does not receive: open it with a dataIn "
            "pin.", number, 0, 0, 0);
    }

    // a 16-bit slot came in at the bottom of its word: to the top, as a 32-bit slot's is
    unsigned int shift = bus.bits == 16u ? 16u : 0u;
    unsigned int pick = bus.channels == CHANNELS_RIGHT ? 1u : 0u;
    unsigned int step = bus.channels == CHANNELS_STEREO ? 1u : 2u;
    int done = 0;
    while (done < count)
    {
        unsigned int ready = rx_waiting();
        while (ready > 0u && done < count)
        {
            unsigned int slot = step == 1u ? bus.rx_read : (bus.rx_read & ~1u) + pick;
            unsigned int sample = rx_ring[slot] << shift;
            if (width == 2)
            {
                ((short *)data)[done] = (short)(sample >> 16);
            }
            else
            {
                ((int *)data)[done] = (int)sample;
            }

            bus.rx_read = ((bus.rx_read & ~(step - 1u)) + step) % RX_SLOTS;
            done++;
            ready--;
        }
    }
}

// Block b may be written: it is not queued (its entry holds silence), not the block D_TX plays, and not the next C_TX
// reads (whose entry C_TX may be reading now)
static int tx_free(unsigned int b)
{
    unsigned int next = ((REG(DMA_READ_ADDR(C_TX)) - (unsigned int)tx_queue) / 4u) % TX_BLOCKS;
    unsigned int playing = (next + TX_BLOCKS - 1u) % TX_BLOCKS;
    return tx_queue[b] == silence && b != playing && b != next;
}

// One slot into the block Write fills; the block queued once full
static void tx_put(unsigned int word)
{
    if (bus.tx_fill == 0u)
    {
        // nothing queued (the start, or the program fell behind): the block after the next C_TX reads, the soonest
        unsigned int queued = 0;
        for (unsigned int i = 0; i < TX_BLOCKS; i++)
        {
            queued |= tx_queue[i] != silence;
        }

        if (!queued)
        {
            unsigned int next = ((REG(DMA_READ_ADDR(C_TX)) - (unsigned int)tx_queue) / 4u) % TX_BLOCKS;
            bus.tx_block = (next + 1u) % TX_BLOCKS;
        }

        while (!tx_free(bus.tx_block))
        {
        }
    }

    tx_ring[bus.tx_block * BLOCK + bus.tx_fill] = word;
    if (++bus.tx_fill == BLOCK)
    {
        BARRIER();
        tx_queue[bus.tx_block] = &tx_ring[bus.tx_block * BLOCK];
        bus.tx_block = (bus.tx_block + 1u) % TX_BLOCKS;
        bus.tx_fill = 0;
    }
}

void ChipSharp_Runtime_I2sWrite(int number, const unsigned char *data, int count, int width)
{
    check_open(number);
    if (!bus.transmit)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2S bus {0} does not send: open it with a dataOut "
            "pin.", number, 0, 0, 0);
    }

    // a 16-bit slot sends its word's top 16 bits (OUT shifts left from bit 31), as a sample is given
    unsigned int mask = bus.bits == 16u ? 0xffff0000u : 0xffffffffu;
    for (int i = 0; i < count; i++)
    {
        unsigned int sample = width == 2 ? (unsigned int)((const short *)data)[i] << 16 : (unsigned int)((const int *)data)[i];
        sample &= mask;
        switch (bus.channels)
        {
        case CHANNELS_STEREO:
            tx_put(sample);
            break;
        case CHANNELS_LEFT:
            tx_put(sample);
            tx_put(0);
            break;
        case CHANNELS_RIGHT:
            tx_put(0);
            tx_put(sample);
            break;
        default:
            tx_put(sample);
            tx_put(sample);
            break;
        }
    }
}
