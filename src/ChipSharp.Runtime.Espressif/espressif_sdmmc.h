// ChipSharp runtime for Espressif's chips: the SD/MMC host (SDHOST) of the ESP32 and the ESP32-S3, which are the same part:
// its state, its waits, its commands, its clock and its reset. esp32s3_sdmmc.c and esp32_sdmmc.h have what differs (where the
// host's clock comes from, the pins, the clock gate and the reset) and include this file, and espressif_sdmmc_bus.h, which
// has ChipSharp.Hardware.SdBus's functions, after it. Sections are of the ESP32-S3 Technical Reference Manual, version 1.8
// (34), and of the ESP32's, version 5.9 (27): their registers were compared field by field.
//
// The chip's file defines before it:
//   SD_CHIP                   the chip's name, for the messages
//   SD_HOST_HZ                the host's clock, which CLKDIV passes on or divides by 2 to 510: 20 MHz
//   SD_CARD                   the host's card, 0 or 1: its number in a command, its bit in CLKENA and CTYPE, its divider
//   SD_CLKDIV(divider)        CLKDIV with the card's divider
//   SD_DMA_STATUS             IDINTEN: which of the DMA's flags IDSTS gives
//   SD_WAIT_COMMAND_DONE      1: after a command with no answer, wait for its CD too, before the next command is given
//   SD_TICKS(), SD_TICKS_PER_MICROSECOND    the chip's time
//   host_on()                 the register clock on, everything reset, the host's clock running
//
// A block goes by the host's own DMA (IDMAC), as in ESP-IDF, through a buffer here: it needs a word-aligned one (34.8, 27.8,
// DES2) that is in the internal SRAM, and a program's array may be at any address, and in the PSRAM behind the cache. FIFOTH
// keeps the values the reset gives it, as in ESP-IDF. CTRL's two DMA bits (5 and 25) are not in the manuals: they are
// ESP-IDF's sdmmc_struct.h's dma_enable and use_internal_dma. The host stops the card's clock when its FIFO is empty or full
// (34.5, 27.5), so nothing runs over when the DMA has to wait. LP_ENABLE stays 0, so the clock runs between commands too,
// which a card that is busy needs.
//
// A write counts as done when the host says the transfer is over (RINTSTS's DTO) with none of the errors, a refused CRC
// (DCRC) and a missing answer to the block (EBE, "End-bit error/no CRC error") among them, when the DMA has sent all of it,
// and when the card has then let go of data 0. After any error the host is reset and set up as it was. Every wait has an
// end, in microseconds of the chip's own time.
//
// The names have no prefix and stay as they are: an ESP image carries the SHA-256 of the whole ELF file, whose symbol table
// has them, and a program with SdBus on the ESP32-S3 keeps the image it had when this was part of esp32s3_sdmmc.c.
#ifndef ESPRESSIF_SDMMC_H
#define ESPRESSIF_SDMMC_H

#define SLOWEST_HZ (SD_HOST_HZ / 510u + 1u)     // CLKDIV 255; the division has a remainder
#define START_HZ 400000                         // a card's identification clock, at most

#define PIN_COUNT 6

// SdBusResult's numbers
#define DONE 0
#define NO_RESPONSE 1
#define RESPONSE_CRC 2
#define DATA_TIMEOUT 3
#define DATA_CRC 4
#define BUSY 5
#define CONTROLLER 6

// SdResponse's numbers
#define ANSWER_NONE 0
#define ANSWER_SHORT 1
#define ANSWER_SHORT_BUSY 2
#define ANSWER_SHORT_NO_CRC 3
#define ANSWER_LONG 4

// The waits. A command's: the 80 clocks before the first one, its 48 bits, the 255 clocks the host waits for an answer and
// an answer's 136 bits are 13.3 ms at the slowest clock. A block read's and a busy card's: chipsharp_hardware.h's bounds
// (docs/hardware/sd-bus.md says where they come from), in the host's card clocks and, a little later, by the chip's time
#define COMMAND_MICROSECONDS 20000u
#define READ_MILLISECONDS 300u
#define BUSY_MILLISECONDS 600u
#define EXTRA_MICROSECONDS 50000u
#define RESPONSE_CLOCKS 255u
#define DATA_CLOCKS_MOST 0xffffffu              // TMOUT's 24 bits

#define BLOCK_BYTES 512u

// SDHOST_CTRL's DMA bits, by ESP-IDF's sdmmc_struct.h (above)
#define CTRL_DMA_ENABLE (1u << 5)
#define CTRL_USE_INTERNAL_DMA (1u << 25)

// SDHOST_RINTSTS's bits (register 34.17, 27.17); writing a 1 clears one
#define INT_RESPONSE_ERROR (1u << 1)
#define INT_COMMAND_DONE (1u << 2)
#define INT_DATA_OVER (1u << 3)
#define INT_RESPONSE_CRC (1u << 6)
#define INT_DATA_CRC (1u << 7)
#define INT_RESPONSE_TIMEOUT (1u << 8)
#define INT_DATA_TIMEOUT (1u << 9)
#define INT_HOST_TIMEOUT (1u << 10)
#define INT_FIFO (1u << 11)
#define INT_LOCKED (1u << 12)
#define INT_START_BIT (1u << 13)                // of a block read; for one written it can mean that the card is free again
#define INT_END_BIT (1u << 15)
#define INT_ALL 0xffffu
#define DATA_ERRORS (INT_DATA_CRC | INT_DATA_TIMEOUT | INT_HOST_TIMEOUT | INT_FIFO | INT_LOCKED | INT_END_BIT)

// A DMA descriptor's first word (table 34.8-1, 27.8-1)
#define DES0_OWNER (1u << 31)
#define DES0_CHAINED (1u << 4)
#define DES0_FIRST (1u << 3)
#define DES0_LAST (1u << 2)

static volatile uint32_t descriptor[4] __attribute__((aligned(4)));
static uint32_t buffer[BLOCK_BYTES / 4u];       // the block the DMA reads or writes
static int pins[PIN_COUNT];                     // the clock, the command line, data 0 to 3
static unsigned char is_open;
static uint32_t divider;                        // SDHOST_CLKDIV's: 0 for SD_HOST_HZ, else SD_HOST_HZ over twice it
static uint32_t clock_hz;                       // the card's clock
static uint32_t width;                          // SDHOST_CTYPE's
static uint32_t initialize;                     // SEND_INITIALIZATION until the first command after a reset is out
static uint32_t answer[4];                      // the last answer, its lowest 32 bits first

static unsigned long long microseconds_from_now(uint32_t microseconds)
{
    return SD_TICKS() + (unsigned long long)microseconds * SD_TICKS_PER_MICROSECOND;
}

// Waits a number of the card's clocks, at least.
static void wait_clocks(uint32_t clocks)
{
    ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)(clocks * 1000000u / clock_hz) + 1);
}

// What the CPU wrote to memory is there before what it does next with the host, and the other way round.
static inline void memory_barrier(void)
{
    __asm__ volatile("memw" : : : "memory");
}

// Waits until one of flags is set in RINTSTS, or the time is over: RINTSTS as it was read last. The time is taken before
// the flags, so an interrupt in between costs no flag.
static uint32_t wait_for(uint32_t flags, unsigned long long end)
{
    for (;;)
    {
        unsigned long long now = SD_TICKS();
        uint32_t status = SDHOST_RINTSTS;
        if ((status & flags) != 0 || now >= end)
        {
            return status;
        }
    }
}

// Waits until none of bits is set in a register that the host clears them in; 0 when it does not.
static int wait_clear(volatile uint32_t *address, uint32_t bits)
{
    unsigned long long end = microseconds_from_now(COMMAND_MICROSECONDS);
    for (;;)
    {
        unsigned long long now = SD_TICKS();
        if ((*address & bits) == 0)
        {
            return 1;
        }

        if (now >= end)
        {
            return 0;
        }
    }
}

// Whether the card has let go of data 0 (STATUS's DATA_BUSY is the line's level, inverted).
static int is_released(void)
{
    return (SDHOST_STATUS & SDHOST_STATUS_DATA_BUSY_MASK) == 0;
}

// Gives the host a command and waits until it has taken it (START_CMD clears): until then none of the registers it takes
// with it may change (34.5, 27.5). 0 when it does not.
static int issue(uint32_t command)
{
    if (!wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK))
    {
        return 0;
    }

    SDHOST_CMD = command | SDHOST_CMD_CARD_NUMBER(SD_CARD) | SDHOST_CMD_USE_HOLE_MASK | SDHOST_CMD_START_CMD_MASK;
    return wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK);
}

// The card's clock as divider says: stopped, changed, started again, each step handed to the host's card side by a
// command that only does that (UPDATE_CLOCK_REGISTERS_ONLY), as ESP-IDF's sd_host_slot_set_card_clk does. 0 when the host
// takes one of them not.
static int start_clock(void)
{
    const uint32_t update = SDHOST_CMD_UPDATE_CLOCK_REGISTERS_ONLY_MASK | SDHOST_CMD_WAIT_PRVDATA_COMPLETE_MASK;
    if (!wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK))
    {
        return 0;
    }

    SDHOST_CLKENA = 0;
    if (!issue(update))
    {
        return 0;
    }

    SDHOST_CLKSRC = SD_CARD << (2u * SD_CARD);   // card 0 on divider 0, card 1 on divider 1
    SDHOST_CLKDIV = SD_CLKDIV(divider);
    if (!issue(update))
    {
        return 0;
    }

    SDHOST_CLKENA = SDHOST_CLKENA_CCLK_ENABLE(1u << SD_CARD);
    return issue(update);
}

// The host reset and set up again, with the clock and the lines it had, and the 74 clocks a card takes before a command
// (80 here, and the 80 the host sends before the first one). A host that does not come back answers every command with
// CONTROLLER, as issue() then fails.
static void start(void)
{
    // the register clock on, everything reset, the host's clock running
    host_on();


    const uint32_t resets = SDHOST_CTRL_CONTROLLER_RESET_MASK | SDHOST_CTRL_FIFO_RESET_MASK | SDHOST_CTRL_DMA_RESET_MASK;
    SDHOST_CTRL |= resets;
    (void)wait_clear(&SDHOST_CTRL, resets);
    SDHOST_BMOD = SDHOST_BMOD_SWR_MASK;
    (void)wait_clear(&SDHOST_BMOD, SDHOST_BMOD_SWR_MASK);

    // no interrupt: the flags are read
    SDHOST_INTMASK = 0;
    SDHOST_IDINTEN = SD_DMA_STATUS;
    SDHOST_RINTSTS = INT_ALL;
    SDHOST_CTYPE = width;
    SDHOST_BLKSIZ = BLOCK_BYTES;
    SDHOST_BYTCNT = BLOCK_BYTES;
    initialize = SDHOST_CMD_SEND_INITIALIZATION_MASK;
    (void)start_clock();
    wait_clocks(80);
}

// After an error: the host anew. Gives the error back.
static chipsharp_i32 failed(chipsharp_i32 error)
{
    start();
    return error;
}

static void check_open(void)
{
    if (!is_open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: The SD bus is not open: call SdBus.Open(clock, "
            "command, data0, data1, data2, data3) first.", 0, 0, 0, 0);
    }
}

// The divider for the fastest clock at or below hertz: 20 MHz itself, or over 2 * divider, rounded up.
static void divide(uint32_t hertz)
{
    divider = hertz >= SD_HOST_HZ ? 0u : (SD_HOST_HZ / 2u + hertz - 1u) / hertz;
    clock_hz = divider == 0 ? SD_HOST_HZ : SD_HOST_HZ / (2u * divider);
}

#endif
