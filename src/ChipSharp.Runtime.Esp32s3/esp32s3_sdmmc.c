// ChipSharp runtime for the Espressif ESP32-S3: ChipSharp.Hardware.SdBus, the 4-bit SD bus of the chip's SD/MMC host
// (SDHOST; ESP32-S3 Technical Reference Manual, version 1.8, chapter 34, "the TRM" below). Only a program that uses SdBus
// has this file (Esp32s3Runtime's ISdBusRuntime).
//
// Pins: any six, through the GPIO matrix ("all SD/MMC module interface signals only connect to GPIO pad by GPIO matrix",
// 34.1); a board's file says which a program may use. The host has two card slots; this is the first, card number 0,
// whose signals are cclk_out_1 172, ccmd_1 178 and cdata_10 to cdata_13 180 to 183 (the TRM's table of the matrix's
// signals; ESP-IDF v6.1.1's sdmmc_periph.c gives slot 0 these). The command and data lines get the pads' pull-ups. The
// matrix gives the slot's card detect and write protect inputs, which nothing is connected to, a 0: a card that is there
// and not protected; the host does not act on them anyway.
//
// Clock: the 40 MHz crystal (CLK_EDGE_SEL's bit 23 clear: "Set to 0 to use 40M XTAL clock"; the SVD's name for the bit,
// CCLK_EN, says something else), not the 160 MHz PLL ESP-IDF uses, as this runtime leaves the PLL to whoever started the
// program. Over 2 in the edge divider (EDGE_L and EDGE_N 1, EDGE_H 0: ESP-IDF's sdmmc_ll_set_clock_div), it is the host's
// 20 MHz, and the card's clock is that, or that over 2 to 510 (CLKDIV): 20 MHz at most here, inside the default speed's
// 25 MHz, down to 39216 Hz. LP_ENABLE stays 0, so the clock runs between commands too, which a card that is busy needs.
//
// Phases: the command and data lines change half a clock of the host's after its edge (DRV_SEL 4, 180 degrees, and
// USE_HOLE in every command), 25 ns, so the card has 25 ns of setup and of hold at 20 MHz (it needs 5 of each). ESP-IDF
// takes 90 degrees, which an edge divider of 2 does not have (34.2's note: at 160 MHz over 2 "only phase 0 and 180 are
// supported"). The card's lines are sampled on the clock's edge (SAM_SEL 0), as ESP-IDF does.
//
// A block goes by the host's own DMA (IDMAC), as in ESP-IDF, through a buffer here: it needs a word-aligned one (34.8,
// DES2) that is in the internal SRAM, and a program's array may be at any address, and in the PSRAM behind the data cache.
// FIFOTH keeps the values the reset gives it, as in ESP-IDF. CTRL's two DMA bits (5 and 25) are not in the TRM: they are
// ESP-IDF's sdmmc_struct.h's dma_enable and use_internal_dma. The host stops the card's clock when its FIFO is empty or
// full (34.5), so nothing runs over when the DMA has to wait.
//
// A write counts as done when the host says the transfer is over (RINTSTS's DTO) with none of the errors, a refused CRC
// (DCRC) and a missing answer to the block (EBE, "End-bit error/no CRC error") among them, when the DMA has sent all of it,
// and when the card has then let go of data 0. After any error the host is reset (SYSTEM_PERIP_RST_EN1) and set up as it
// was. Every wait has an end, in microseconds of SYSTIMER's clock.
//
// Espressif's list of the chip's errata (docs.espressif.com, "ESP32-S3 Series SoC Errata", read in December 2026) has none
// for the SD/MMC host.

#include "chipsharp_hardware.h"
#include "espressif.h"

#define HOST_HZ (S3_XTAL_HZ / 2u)
#define SLOWEST_HZ (HOST_HZ / 510u + 1u)        // CLKDIV 255; the division has a remainder
#define START_HZ 400000                         // a card's identification clock, at most

#define PIN_COUNT 6
#define SIGNAL_CLOCK 172u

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
// (docs/hardware/sd-bus.md says where they come from), in the host's card clocks and, a little later, by SYSTIMER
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

// SDHOST_RINTSTS's bits (register 34.17); writing a 1 clears one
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

// A DMA descriptor's first word (table 34.8-1)
#define DES0_OWNER (1u << 31)
#define DES0_CHAINED (1u << 4)
#define DES0_FIRST (1u << 3)
#define DES0_LAST (1u << 2)

static volatile uint32_t descriptor[4] __attribute__((aligned(4)));
static uint32_t buffer[BLOCK_BYTES / 4u];       // the block the DMA reads or writes
static int pins[PIN_COUNT];                     // the clock, the command line, data 0 to 3
static unsigned char is_open;
static uint32_t divider;                        // SDHOST_CLKDIV's: 0 for HOST_HZ, else HOST_HZ over twice it
static uint32_t clock_hz;                       // the card's clock
static uint32_t width;                          // SDHOST_CTYPE's
static uint32_t initialize;                     // SEND_INITIALIZATION until the first command after a reset is out
static uint32_t answer[4];                      // the last answer, its lowest 32 bits first

static unsigned long long microseconds_from_now(uint32_t microseconds)
{
    return chipsharp_esp_ticks() + (unsigned long long)microseconds * ESP_TICKS_PER_MICROSECOND;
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
        unsigned long long now = chipsharp_esp_ticks();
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
        unsigned long long now = chipsharp_esp_ticks();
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
// with it may change (34.5). 0 when it does not.
static int issue(uint32_t command)
{
    if (!wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK))
    {
        return 0;
    }

    SDHOST_CMD = command | SDHOST_CMD_USE_HOLE_MASK | SDHOST_CMD_START_CMD_MASK;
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

    SDHOST_CLKSRC = 0;                          // card 0 on divider 0
    SDHOST_CLKDIV = SDHOST_CLKDIV_CLK_DIVIDER0(divider);
    if (!issue(update))
    {
        return 0;
    }

    SDHOST_CLKENA = SDHOST_CLKENA_CCLK_ENABLE(1);
    return issue(update);
}

// The host reset and set up again, with the clock and the lines it had, and the 74 clocks a card takes before a command
// (80 here, and the 80 the host sends before the first one). A host that does not come back answers every command with
// CONTROLLER, as issue() then fails.
static void start(void)
{
    // the register clock on, everything reset (ESP-IDF's sdmmc_ll_enable_bus_clock, sdmmc_ll_reset_register)
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_SDIO_HOST_CLK_EN_MASK);

    // the host's clock: the crystal over 2, its outputs half a clock later; ESP-IDF gives it 10 us to get there
    SDHOST_CLK_EDGE_SEL = SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_N(1) | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_L(1)
        | SDHOST_CLK_EDGE_SEL_CCLLKIN_EDGE_H(0) | SDHOST_CLK_EDGE_SEL_CCLKIN_EDGE_DRV_SEL(4);
    ChipSharp_Runtime_DelayMicroseconds(10);

    const uint32_t resets = SDHOST_CTRL_CONTROLLER_RESET_MASK | SDHOST_CTRL_FIFO_RESET_MASK | SDHOST_CTRL_DMA_RESET_MASK;
    SDHOST_CTRL |= resets;
    (void)wait_clear(&SDHOST_CTRL, resets);
    SDHOST_BMOD = SDHOST_BMOD_SWR_MASK;
    (void)wait_clear(&SDHOST_BMOD, SDHOST_BMOD_SWR_MASK);

    // no interrupt: the flags are read
    SDHOST_INTMASK = 0;
    SDHOST_IDINTEN = 0;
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
    divider = hertz >= HOST_HZ ? 0u : (HOST_HZ / 2u + hertz - 1u) / hertz;
    clock_hz = divider == 0 ? HOST_HZ : HOST_HZ / (2u * divider);
}

#define NOT_A_PIN(what, parameter) "System.ArgumentException: GPIO {0} cannot be the SD bus's " what ": it takes " \
    ESP_PINS_TEXT ". (Parameter '" parameter "')"

void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3)
{
    static const char *const wrong[PIN_COUNT] =
    {
        NOT_A_PIN("clock", "clock"), NOT_A_PIN("command line", "command"), NOT_A_PIN("data line 0", "data0"),
        NOT_A_PIN("data line 1", "data1"), NOT_A_PIN("data line 2", "data2"), NOT_A_PIN("data line 3", "data3"),
    };

    const int given[PIN_COUNT] = { clock, command, data0, data1, data2, data3 };
    for (int i = 0; i < PIN_COUNT; i++)
    {
        if (!esp_is_pin(given[i]))
        {
            chipsharp_hardware_failure(wrong[i], given[i], 0, 0, 0);
        }

        for (int j = 0; j < i; j++)
        {
            if (given[j] == given[i])
            {
                chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is given for two of the SD bus's lines: each "
                    "takes a pin of its own.", given[i], 0, 0, 0);
            }
        }
    }

    ChipSharp_Runtime_SdBusClose();             // other pins, when it was open on some
    for (int i = 0; i < PIN_COUNT; i++)
    {
        pins[i] = given[i];
    }

    width = 0;                                  // one line
    divide(START_HZ);
    answer[0] = answer[1] = answer[2] = answer[3] = 0;

    // the host first, so that its outputs are at rest when they reach the pins; the lines, then the clock
    start();
    static const unsigned char signals[PIN_COUNT] = { SIGNAL_CLOCK, 178, 180, 181, 182, 183 };
    for (int i = PIN_COUNT - 1; i >= 0; i--)
    {
        esp_pad(pins[i], i != 0);
        esp_open_drain(pins[i], 0);
        if (i != 0)
        {
            esp_connect_input(pins[i], signals[i]);
        }

        esp_connect_output(pins[i], signals[i]);
    }

    wait_clocks(80);
    is_open = 1;
}

void ChipSharp_Runtime_SdBusClose(void)
{
    if (!is_open)
    {
        return;
    }

    is_open = 0;
    for (int i = 0; i < PIN_COUNT; i++)
    {
        ChipSharp_Runtime_PinInput(pins[i]);
    }

    unsigned int enabled = esp_interrupts_off();
    SYSTEM_PERIP_RST_EN1 |= SYSTEM_PERIP_RST_EN1_SDIO_HOST_RST_MASK;
    SYSTEM_PERIP_RST_EN1 &= ~SYSTEM_PERIP_RST_EN1_SDIO_HOST_RST_MASK;
    SYSTEM_PERIP_CLK_EN1 &= ~SYSTEM_PERIP_CLK_EN1_SDIO_HOST_CLK_EN_MASK;
    esp_interrupts_back(enabled);
}

chipsharp_i32 ChipSharp_Runtime_SdBusClock(chipsharp_i32 hertz)
{
    check_open();
    if (hertz < (chipsharp_i32)SLOWEST_HZ)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An SD bus clock of {0} Hz is not one the ESP32-S3 "
            "makes: it makes 20 MHz and 20 MHz / 2 to 510, 39216 Hz at least. (Parameter 'hertz')", hertz, 0, 0, 0);
    }

    divide((uint32_t)hertz);
    if (!start_clock())
    {
        start();
    }

    return (chipsharp_i32)clock_hz;
}

void ChipSharp_Runtime_SdBusWidth(chipsharp_i32 lines)
{
    check_open();
    width = SDHOST_CTYPE_CARD_WIDTH4(lines == 4 ? 1 : 0);
    (void)wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK);
    SDHOST_CTYPE = width;                       // the host takes it with the next command
}

// A command and its answer. data: DATA_EXPECTED and READ_WRITE for one with a block. The host says CD when the command is
// over, with RTO when no answer came, RCRC or RE (a wrong start or end bit, or another command's number) when it was bad.
static chipsharp_i32 send(uint32_t index, uint32_t argument, chipsharp_i32 kind, uint32_t data, uint32_t milliseconds)
{
    uint32_t command = SDHOST_CMD_INDEX(index) | data | initialize
        | (data != 0 ? SDHOST_CMD_WAIT_PRVDATA_COMPLETE_MASK : 0u)
        | (kind != ANSWER_NONE ? SDHOST_CMD_RESPONSE_EXPECT_MASK : 0u)
        | (kind == ANSWER_LONG ? SDHOST_CMD_RESPONSE_LENGTH_MASK : 0u)
        | (kind != ANSWER_NONE && kind != ANSWER_SHORT_NO_CRC ? SDHOST_CMD_CHECK_RESPONSE_CRC_MASK : 0u);
    if (!wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK))
    {
        return CONTROLLER;
    }

    uint32_t clocks = clock_hz / 1000u * milliseconds;
    SDHOST_TMOUT = SDHOST_TMOUT_RESPONSE_TIMEOUT(RESPONSE_CLOCKS)
        | SDHOST_TMOUT_DATA_TIMEOUT(clocks < DATA_CLOCKS_MOST ? clocks : DATA_CLOCKS_MOST);
    SDHOST_RINTSTS = INT_ALL;
    SDHOST_CMDARG = argument;
    if (!issue(command))
    {
        return CONTROLLER;
    }

    uint32_t status = wait_for(INT_COMMAND_DONE | INT_RESPONSE_TIMEOUT | INT_LOCKED,
        microseconds_from_now(COMMAND_MICROSECONDS));
    if ((status & INT_LOCKED) != 0 || (status & (INT_COMMAND_DONE | INT_RESPONSE_TIMEOUT)) == 0)
    {
        return CONTROLLER;
    }

    initialize = 0;
    if (kind == ANSWER_NONE)
    {
        return DONE;
    }

    if ((status & INT_RESPONSE_TIMEOUT) != 0)
    {
        return NO_RESPONSE;
    }

    // RESP0 has a short answer's 32 bits, or a long one's lowest
    answer[0] = SDHOST_RESP0;
    answer[1] = kind == ANSWER_LONG ? SDHOST_RESP1 : 0;
    answer[2] = kind == ANSWER_LONG ? SDHOST_RESP2 : 0;
    answer[3] = kind == ANSWER_LONG ? SDHOST_RESP3 : 0;
    return (status & (INT_RESPONSE_CRC | INT_RESPONSE_ERROR)) != 0 ? RESPONSE_CRC : DONE;
}

// Waits until the card lets go of data 0, which it may pull low up to two clocks after its answer: eight first. 0 when it
// still holds it when the time for it is over.
static int wait_released(void)
{
    wait_clocks(8);
    unsigned long long end = microseconds_from_now(BUSY_MILLISECONDS * 1000u);
    for (;;)
    {
        unsigned long long now = chipsharp_esp_ticks();
        if (is_released())
        {
            return 1;
        }

        if (now >= end)
        {
            return 0;
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_SdBusCommand(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_i32 response)
{
    check_open();
    chipsharp_i32 result = send((uint32_t)index, argument, response, 0, READ_MILLISECONDS);
    if (result == CONTROLLER)
    {
        return failed(CONTROLLER);
    }

    return result == DONE && response == ANSWER_SHORT_BUSY && !wait_released() ? BUSY : result;
}

chipsharp_u32 ChipSharp_Runtime_SdBusResponse(chipsharp_i32 word)
{
    return answer[(uint32_t)word & 3u];
}

// What the flags of a block's end say; DONE when none of them is an error.
static chipsharp_i32 data_error(uint32_t status, int is_write)
{
    return (status & (INT_HOST_TIMEOUT | INT_FIFO | INT_LOCKED)) != 0 ? CONTROLLER
        : (status & INT_DATA_CRC) != 0 ? DATA_CRC
        : (status & INT_DATA_TIMEOUT) != 0 ? DATA_TIMEOUT
        : (status & INT_END_BIT) != 0 ? (is_write ? DATA_TIMEOUT : DATA_CRC)
        : !is_write && (status & INT_START_BIT) != 0 ? DATA_CRC
        : DONE;
}

// A command with a block, between the buffer and the card: the DMA given its one descriptor, the command sent, and the
// block's end and the DMA's waited for.
static chipsharp_i32 transfer(uint32_t index, uint32_t argument, int is_write)
{
    if (!wait_clear(&SDHOST_CMD, SDHOST_CMD_START_CMD_MASK))
    {
        return CONTROLLER;
    }

    descriptor[1] = BLOCK_BYTES;
    descriptor[2] = (uint32_t)(__UINTPTR_TYPE__)buffer;
    descriptor[3] = 0;
    descriptor[0] = DES0_OWNER | DES0_CHAINED | DES0_FIRST | DES0_LAST;
    memory_barrier();
    SDHOST_BLKSIZ = BLOCK_BYTES;
    SDHOST_BYTCNT = BLOCK_BYTES;
    SDHOST_DBADDR = (uint32_t)(__UINTPTR_TYPE__)descriptor;
    SDHOST_IDSTS = SDHOST_IDSTS_TI_MASK | SDHOST_IDSTS_RI_MASK | SDHOST_IDSTS_FBE_MASK | SDHOST_IDSTS_DU_MASK
        | SDHOST_IDSTS_CES_MASK | SDHOST_IDSTS_NIS_MASK | SDHOST_IDSTS_AIS_MASK;
    SDHOST_CTRL |= CTRL_DMA_ENABLE | CTRL_USE_INTERNAL_DMA;
    SDHOST_BMOD = SDHOST_BMOD_DE_MASK | SDHOST_BMOD_FB_MASK;
    SDHOST_PLDMND = 1;                          // any value: look at the descriptor

    const uint32_t milliseconds = is_write ? BUSY_MILLISECONDS : READ_MILLISECONDS;
    chipsharp_i32 result = send(index, argument, ANSWER_SHORT,
        SDHOST_CMD_DATA_EXPECTED_MASK | (is_write ? SDHOST_CMD_READ_WRITE_MASK : 0u), milliseconds);
    if (result != DONE)
    {
        return result;
    }

    const uint32_t errors = DATA_ERRORS | (is_write ? 0u : INT_START_BIT);
    unsigned long long end = microseconds_from_now(milliseconds * 1000u + EXTRA_MICROSECONDS);
    uint32_t status = wait_for(INT_DATA_OVER | errors, end);
    result = data_error(status, is_write);
    if (result != DONE)
    {
        return result;
    }

    if ((status & INT_DATA_OVER) == 0)
    {
        return is_write && !is_released() ? BUSY : CONTROLLER;
    }

    // the block is over on the bus; the DMA says when it has done its side (IDSTS), or that a bus error stopped it
    const uint32_t finished = is_write ? SDHOST_IDSTS_TI_MASK : SDHOST_IDSTS_RI_MASK;
    for (;;)
    {
        unsigned long long now = chipsharp_esp_ticks();
        uint32_t dma = SDHOST_IDSTS;
        if ((dma & SDHOST_IDSTS_FBE_MASK) != 0 || ((dma & finished) == 0 && now >= end))
        {
            return CONTROLLER;
        }

        if ((dma & finished) != 0)
        {
            break;
        }
    }

    memory_barrier();
    return data_error(SDHOST_RINTSTS, is_write); // one that came with the block's end
}

chipsharp_i32 ChipSharp_Runtime_SdBusRead(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;                                // 512: the library checked it
    check_open();
    chipsharp_i32 result = transfer((uint32_t)index, argument, 0);
    if (result != DONE)
    {
        return failed(result);
    }

    __builtin_memcpy(data, buffer, BLOCK_BYTES);
    return DONE;
}

chipsharp_i32 ChipSharp_Runtime_SdBusWrite(chipsharp_i32 index, chipsharp_u32 argument, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;
    check_open();
    __builtin_memcpy(buffer, data, BLOCK_BYTES);
    chipsharp_i32 result = transfer((uint32_t)index, argument, 1);
    if (result == DONE && !wait_released())
    {
        result = BUSY;
    }

    return result == DONE ? DONE : failed(result);
}
