// ChipSharp runtime for the STM32H743VI: ChipSharp.Hardware.SdBus, the 4-bit SD bus of the chip's SDMMC1 host (RM0433
// Rev 9, chapter 55). Only a program that uses SdBus has this file (Stm32h743Runtime's ISdBusRuntime).
//
// Pins, all AF12 (DS12110 Rev 11, Table 10; chips/stm32h743vi.json): the clock PC12 (44), the command line PD2 (50), data
// 0 to 3 PC8 to PC11 (40 to 43), which are the ones WeAct's board wires to its microSD slot (schematic V1.2, "MicroSD":
// 47 kOhm pull-ups on the command and data lines, 22 Ohm in series; its card detect switch reaches PD4 only through solder
// bridge SB2, which is open). The pins' own pull-ups are on too, for a card wired without. Outputs at OSPEEDR 11, the
// speed DS12110's SDMMC timings are for.
//
// Clock: the kernel clock is PLL1's Q output, 100 MHz here (RCC_D1CCIPR.SDMMCSEL 0, its reset value; stm32h743_runtime.c),
// and SDMMC_CK = 100 MHz / (2 * CLKDIV) (55.10.2): 25 MHz, a card's default speed, at most here, down to 48876 Hz. PWRSAV
// stays 0, so the clock runs between commands too, which a card that is busy needs. It is always divided, so NEGEDGE 0
// moves the lines half a kernel clock (5 ns) after SDMMC_CK's falling edge.
//
// A block goes through the FIFO, a word at a time by the CPU, not through the SDMMC's own DMA (IDMA): the IDMA is a
// master of the AXI bus in the D1 domain, which reaches the AXI SRAM and the flash but not the DTCM (2.1.6, Table 3),
// where a ChipSharp program's variables and stack are; and the call waits for the block anyway. So a block can be
// anywhere, at any address, and no cache is in the way (the D-cache is off, too: stm32h743_runtime.c). The FIFO cannot run
// over or empty when an interrupt holds the CPU up: HWFC_EN stops SDMMC_CK meanwhile (55.7), which may only be used
// without the delay block's clock (as here).
//
// The errata (ES0392 Rev 16): 2.8.3, a transfer error of the IDMA, which is not used; 2.8.4, transfers started by DTEN,
// which RM0433 forbids for SD cards anyway (55.5.4): here CMDTRANS starts the data path with the command; 2.8.6, a wrong
// end bit of an answer or a block read is not seen, which does no harm, as their CRCs are.
//
// A write counts as done with DATAEND, which the data path sets only when the card has said that the CRC was right and
// then let go of data 0 (55.5.4, the Busy state, then Wait_S with DATACOUNT 0); the pin is looked at once more. After any
// error SDMMC1 is reset (RCC_AHB3RSTR.SDMMC1RST) and set up as it was: the data path stays in its state after most
// errors, and PWRCTRL ignores a write once it is 11 (55.10.1). Then it takes no command for 74 clocks, which are waited
// for. Every wait has an end, in microseconds of the base's clock.

#include "stm32h743_chip.h"

#define KERNEL_HZ 100000000u                    // pll1_q_ck
#define FASTEST_HZ 25000000u                    // CLKDIV 2: the cards' default speed
#define SLOWEST_HZ (KERNEL_HZ / 2046u + 1u)     // CLKDIV 1023; the division has a remainder
#define START_HZ 400000                         // a card's identification clock, at most

#define CLOCK_PIN STM32H743VI_SDMMC1_CK_PIN
#define COMMAND_PIN STM32H743VI_SDMMC1_CMD_PIN
#define DATA0_PIN STM32H743VI_SDMMC1_D0_PIN
#define DATA1_PIN STM32H743VI_SDMMC1_D1_PIN
#define DATA2_PIN STM32H743VI_SDMMC1_D2_PIN
#define DATA3_PIN STM32H743VI_SDMMC1_D3_PIN
#define AF_SDMMC1 12u                           // DS12110 Table 10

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

// The waits. A command's: its 48 bits, the 64 clocks SDMMC waits for an answer and an answer's 136 bits are 5.1 ms at the
// slowest clock. A block read's and a busy card's: chipsharp_hardware.h's bounds (docs/hardware/sd-bus.md says where they
// come from), in the data timer's card clocks and, a little later, by the base's clock
#define COMMAND_MICROSECONDS 20000u
#define READ_MILLISECONDS 300u
#define BUSY_MILLISECONDS 600u
#define EXTRA_MICROSECONDS 50000u

#define BLOCK_WORDS 128u
#define HALF_FIFO_WORDS 8u                      // the FIFO is 16 words (55.5.4, "Data FIFO")

#define ALL_FLAGS (SDMMC1_ICR_CCRCFAILC_MASK | SDMMC1_ICR_DCRCFAILC_MASK | SDMMC1_ICR_CTIMEOUTC_MASK \
    | SDMMC1_ICR_DTIMEOUTC_MASK | SDMMC1_ICR_TXUNDERRC_MASK | SDMMC1_ICR_RXOVERRC_MASK | SDMMC1_ICR_CMDRENDC_MASK \
    | SDMMC1_ICR_CMDSENTC_MASK | SDMMC1_ICR_DATAENDC_MASK | SDMMC1_ICR_DHOLDC_MASK | SDMMC1_ICR_DBCKENDC_MASK \
    | SDMMC1_ICR_DABORTC_MASK | SDMMC1_ICR_BUSYD0ENDC_MASK)
#define DATA_ERRORS (SDMMC1_STAR_DCRCFAIL_MASK | SDMMC1_STAR_DTIMEOUT_MASK | SDMMC1_STAR_TXUNDERR_MASK \
    | SDMMC1_STAR_RXOVERR_MASK | SDMMC1_STAR_DABORT_MASK)
#define ACTIVE (SDMMC1_STAR_CPSMACT_MASK | SDMMC1_STAR_DPSMACT_MASK)

static u8 open;
static u32 clkcr;       // SDMMC_CLKCR as it should be: the divider, the lines, the flow control
static u32 clock_hz;    // SDMMC_CK's hertz
static u32 answer[4];   // the last answer, its lowest 32 bits first

// Between two writes of POWER, CLKCR or CMDR: seven sdmmc_hclk periods (55.10.1, 55.10.2, 55.10.4), 35 ns. Eight reads of
// a register over AHB3 take longer.
static void settle(void)
{
    for (u32 i = 0; i < 8u; i++)
    {
        (void)SDMMC1_POWER;
    }
}

// Waits a number of the card's clocks, at least.
static void wait_clocks(u32 clocks)
{
    ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)(clocks * 1000000u / clock_hz) + 1);
}

// Waits until one of flags is set in SDMMC_STAR, or the time is over: SDMMC_STAR as it was read last. The time is taken
// before the flags, so an interrupt in between costs no flag.
static u32 wait_for(u32 flags, u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        u32 status = SDMMC1_STAR;
        if ((status & flags) != 0 || now >= end)
        {
            return status;
        }
    }
}

// Whether the card has let go of data 0 (its pin's level is in IDR in the alternate function too: RM0433 11.3.12).
static int is_released(void)
{
    return (STM32_IDR(DATA0_PIN) & STM32_MASK(DATA0_PIN)) != 0;
}

// SDMMC1 reset and set up again as clkcr says, with the power on (PWRCTRL 11: the card is clocked), and the 74 clocks in
// which it takes no command (55.6.7). It must be configured before the power is on.
static void start(void)
{
    u32 mask = armv7m_mask();
    RCC_AHB3RSTR |= RCC_AHB3RSTR_SDMMC1RST_MASK;
    (void)RCC_AHB3RSTR;
    RCC_AHB3RSTR &= ~RCC_AHB3RSTR_SDMMC1RST_MASK;
    (void)RCC_AHB3RSTR;
    armv7m_unmask(mask);
    SDMMC1_CLKCR = clkcr;
    settle();
    SDMMC1_POWER = SDMMC1_POWER_PWRCTRL(3);
    settle();
    wait_clocks(80);
}

// After an error: SDMMC1 anew. Gives the error back.
static chipsharp_i32 failed(chipsharp_i32 error)
{
    start();
    return error;
}

// Waits until neither path works, which CLKCR, DTIMER, DLENR and DCTRL need to be written (55.10.2, 55.10.7 to 55.10.9);
// a controller that stays at it is reset.
static void idle(void)
{
    u64 end = armv7m_microseconds() + COMMAND_MICROSECONDS;
    while ((SDMMC1_STAR & ACTIVE) != 0)
    {
        if (armv7m_microseconds() >= end)
        {
            start();
            return;
        }
    }
}

static void check_open(void)
{
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: The SD bus is not open: call SdBus.Open(44, 50, 40, "
            "41, 42, 43) first.", 0, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 pin, chipsharp_i32 right, const char *message)
{
    if (pin != right)
    {
        chipsharp_hardware_failure(message, pin, 0, 0, 0);
    }
}

// The divider for the fastest SDMMC_CK at or below hertz: 2 * CLKDIV = 100 MHz / hertz, rounded up.
static void divide(u32 hertz)
{
    u32 divider = hertz >= FASTEST_HZ ? 2u : (KERNEL_HZ / 2u + hertz - 1u) / hertz;
    clock_hz = KERNEL_HZ / (2u * divider);
    clkcr = (clkcr & ~SDMMC1_CLKCR_CLKDIV_MASK) | SDMMC1_CLKCR_CLKDIV(divider);
}

void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3)
{
    check_pin(clock, CLOCK_PIN, "System.ArgumentException: Pin {0} is not the SD bus's clock pin: on the STM32H743VI it is "
        "pin 44 (PC12). (Parameter 'clock')");
    check_pin(command, COMMAND_PIN, "System.ArgumentException: Pin {0} is not the SD bus's command pin: on the STM32H743VI "
        "it is pin 50 (PD2). (Parameter 'command')");
    check_pin(data0, DATA0_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 0: on the "
        "STM32H743VI it is pin 40 (PC8). (Parameter 'data0')");
    check_pin(data1, DATA1_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 1: on the "
        "STM32H743VI it is pin 41 (PC9). (Parameter 'data1')");
    check_pin(data2, DATA2_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 2: on the "
        "STM32H743VI it is pin 42 (PC10). (Parameter 'data2')");
    check_pin(data3, DATA3_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 3: on the "
        "STM32H743VI it is pin 43 (PC11). (Parameter 'data3')");

    u32 mask = armv7m_mask();
    RCC_AHB3ENR |= RCC_AHB3ENR_SDMMC1EN_MASK;
    (void)RCC_AHB3ENR;
    armv7m_unmask(mask);
    (void)SDMMC1_POWER;                         // a read of the peripheral lets its clock start (RM0433 8.5.10)

    clkcr = SDMMC1_CLKCR_HWFC_EN_MASK;          // one line (WIDBUS 00)
    divide(START_HZ);
    answer[0] = answer[1] = answer[2] = answer[3] = 0;

    // the lines first, as inputs of a controller in reset (it lets them float: the pull-ups hold them high), then the clock
    const u8 lines[5] = { COMMAND_PIN, DATA0_PIN, DATA1_PIN, DATA2_PIN, DATA3_PIN };
    for (u32 i = 0; i < 5u; i++)
    {
        stm32_alternate(lines[i], AF_SDMMC1, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_UP);
    }

    stm32_alternate(CLOCK_PIN, AF_SDMMC1, 0, STM32_SPEED_VERY_HIGH, STM32_PULL_NONE);
    start();
    open = 1;
}

void ChipSharp_Runtime_SdBusClose(void)
{
    if (!open)
    {
        return;
    }

    open = 0;
    const u8 pins[6] = { CLOCK_PIN, COMMAND_PIN, DATA0_PIN, DATA1_PIN, DATA2_PIN, DATA3_PIN };
    for (u32 i = 0; i < 6u; i++)
    {
        stm32_mode(pins[i], STM32_MODE_INPUT);
        stm32_pull(pins[i], STM32_PULL_NONE);
    }

    // the reset stops the card's clock (PWRCTRL is only ever left that way)
    u32 mask = armv7m_mask();
    RCC_AHB3RSTR |= RCC_AHB3RSTR_SDMMC1RST_MASK;
    (void)RCC_AHB3RSTR;
    RCC_AHB3RSTR &= ~RCC_AHB3RSTR_SDMMC1RST_MASK;
    RCC_AHB3ENR &= ~RCC_AHB3ENR_SDMMC1EN_MASK;
    armv7m_unmask(mask);
}

chipsharp_i32 ChipSharp_Runtime_SdBusClock(chipsharp_i32 hertz)
{
    check_open();
    if (hertz < (chipsharp_i32)SLOWEST_HZ)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An SD bus clock of {0} Hz is not one the "
            "STM32H743VI makes: it makes 100 MHz / 4 to 2046, 25 MHz to 48876 Hz. (Parameter 'hertz')", hertz, 0, 0, 0);
    }

    idle();
    divide((u32)hertz);
    SDMMC1_CLKCR = clkcr;
    settle();
    return (chipsharp_i32)clock_hz;
}

void ChipSharp_Runtime_SdBusWidth(chipsharp_i32 lines)
{
    check_open();
    idle();
    clkcr = (clkcr & ~SDMMC1_CLKCR_WIDBUS_MASK) | SDMMC1_CLKCR_WIDBUS(lines == 4 ? 1 : 0);
    SDMMC1_CLKCR = clkcr;
    settle();
}

// A command and its answer (55.10.4). WAITRESP: 00 no answer, 01 a short one, 10 a short one with no CRC, 11 a long one.
// CMDTRANS starts the data path too: at the end of the command for a read, of the answer for a write.
static chipsharp_i32 send(u32 index, u32 argument, chipsharp_i32 kind, u32 with_data)
{
    u32 wait = kind == ANSWER_NONE ? 0 : kind == ANSWER_LONG ? 3u : kind == ANSWER_SHORT_NO_CRC ? 2u : 1u;
    SDMMC1_ICR = ALL_FLAGS;
    SDMMC1_ARGR = argument;
    SDMMC1_CMDR = SDMMC1_CMDR_CMDINDEX(index) | SDMMC1_CMDR_WAITRESP(wait) | SDMMC1_CMDR_CPSMEN_MASK | with_data;
    settle();
    if (kind == ANSWER_NONE)
    {
        return (wait_for(SDMMC1_STAR_CMDSENT_MASK, COMMAND_MICROSECONDS) & SDMMC1_STAR_CMDSENT_MASK) != 0 ? DONE
            : CONTROLLER;
    }

    u32 status = wait_for(SDMMC1_STAR_CMDREND_MASK | SDMMC1_STAR_CCRCFAIL_MASK | SDMMC1_STAR_CTIMEOUT_MASK,
        COMMAND_MICROSECONDS);
    if ((status & SDMMC1_STAR_CTIMEOUT_MASK) != 0)
    {
        return NO_RESPONSE;
    }

    if ((status & (SDMMC1_STAR_CMDREND_MASK | SDMMC1_STAR_CCRCFAIL_MASK)) == 0)
    {
        return CONTROLLER;
    }

    // RESP1R has a short answer's 32 bits, or a long one's highest; RESP4R a long one's lowest (55.10.6)
    if (kind == ANSWER_LONG)
    {
        answer[3] = SDMMC1_RESP1R;
        answer[2] = SDMMC1_RESP2R;
        answer[1] = SDMMC1_RESP3R;
        answer[0] = SDMMC1_RESP4R;
    }
    else
    {
        answer[0] = SDMMC1_RESP1R;
        answer[1] = answer[2] = answer[3] = 0;
    }

    if ((status & SDMMC1_STAR_CCRCFAIL_MASK) != 0
        || ((kind == ANSWER_SHORT || kind == ANSWER_SHORT_BUSY)
            && (SDMMC1_RESPCMDR & SDMMC1_RESPCMDR_RESPCMD_MASK) != index))
    {
        return RESPONSE_CRC;
    }

    return DONE;
}

chipsharp_i32 ChipSharp_Runtime_SdBusCommand(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_i32 response)
{
    check_open();
    // the data path watches a card that is busy after an answer (55.5.4), against DTIMER, which it lets be written while
    // it is idle only: a card still busy from before keeps the time it had
    if ((SDMMC1_STAR & ACTIVE) == 0)
    {
        SDMMC1_DTIMER = clock_hz / 1000u * BUSY_MILLISECONDS;
    }

    chipsharp_i32 result = send((u32)index, argument, response, 0);
    if (result == CONTROLLER)
    {
        return failed(CONTROLLER);
    }

    if (result == DONE && response == ANSWER_SHORT_BUSY)
    {
        // the card may pull data 0 low up to two clocks after its answer (55.6.6, BUSYD0's second sample): eight first
        wait_clocks(8);
        u64 end = armv7m_microseconds() + BUSY_MILLISECONDS * 1000u;
        for (;;)
        {
            u64 now = armv7m_microseconds();
            if (is_released())
            {
                break;
            }

            if (now >= end)
            {
                return BUSY;
            }
        }
    }

    return result;
}

chipsharp_u32 ChipSharp_Runtime_SdBusResponse(chipsharp_i32 word)
{
    return answer[(u32)word & 3u];
}

// What the flags of a block's end say; DONE when none of them is an error. The data timer runs for a card that does not
// answer a block it was sent and for one that is busy too long: data 0 tells them apart.
static chipsharp_i32 data_error(u32 status)
{
    return (status & (SDMMC1_STAR_TXUNDERR_MASK | SDMMC1_STAR_RXOVERR_MASK | SDMMC1_STAR_DABORT_MASK)) != 0 ? CONTROLLER
        : (status & SDMMC1_STAR_DCRCFAIL_MASK) != 0 ? DATA_CRC
        : (status & SDMMC1_STAR_DTIMEOUT_MASK) != 0 ? DATA_TIMEOUT
        : DONE;
}

// The data path set for one block of 512 bytes (DBLOCKSIZE 9, DTMODE 00) through the FIFO: the timer and the length first
// (55.10.9). DTEN stays 0: the command starts it.
static void data_ready(u32 milliseconds, u32 direction)
{
    idle();
    SDMMC1_IDMACTRLR = 0;
    SDMMC1_DTIMER = clock_hz / 1000u * milliseconds;
    SDMMC1_DLENR = BLOCK_WORDS * 4u;
    SDMMC1_DCTRL = SDMMC1_DCTRL_DBLOCKSIZE(9) | direction;
}

chipsharp_i32 ChipSharp_Runtime_SdBusRead(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;                                // 512: the library checked it
    check_open();
    data_ready(READ_MILLISECONDS, SDMMC1_DCTRL_DTDIR_MASK);
    chipsharp_i32 result = send((u32)index, argument, ANSWER_SHORT, SDMMC1_CMDR_CMDTRANS_MASK);
    if (result != DONE)
    {
        return failed(result);
    }

    // half a FIFO at a time; the last half is there when the block is over, and DATAEND comes once it is taken
    u32 words = 0;
    u64 end = armv7m_microseconds() + READ_MILLISECONDS * 1000u + EXTRA_MICROSECONDS;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        u32 status = SDMMC1_STAR;
        result = data_error(status);
        if (result != DONE)
        {
            return failed(result);
        }

        if ((status & SDMMC1_STAR_RXFIFOHF_MASK) != 0 && words < BLOCK_WORDS)
        {
            for (u32 i = 0; i < HALF_FIFO_WORDS; i++)
            {
                u32 word = SDMMC1_FIFOR;
                __builtin_memcpy(data + 4u * words, &word, sizeof word);
                words++;
            }
        }
        else if ((status & SDMMC1_STAR_DATAEND_MASK) != 0)
        {
            return words == BLOCK_WORDS ? DONE : failed(CONTROLLER);
        }
        else if (now >= end)
        {
            return failed(CONTROLLER);
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_SdBusWrite(chipsharp_i32 index, chipsharp_u32 argument, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;
    check_open();
    data_ready(BUSY_MILLISECONDS, 0);
    chipsharp_i32 result = send((u32)index, argument, ANSWER_SHORT, SDMMC1_CMDR_CMDTRANS_MASK);
    if (result != DONE)
    {
        return failed(result);
    }

    u32 words = 0;
    u64 end = armv7m_microseconds() + BUSY_MILLISECONDS * 1000u + EXTRA_MICROSECONDS;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        u32 status = SDMMC1_STAR;
        result = data_error(status);
        if (result != DONE)
        {
            return failed(result == DATA_TIMEOUT && !is_released() ? BUSY : result);
        }

        if ((status & SDMMC1_STAR_TXFIFOHE_MASK) != 0 && words < BLOCK_WORDS)
        {
            for (u32 i = 0; i < HALF_FIFO_WORDS; i++)
            {
                u32 word;
                __builtin_memcpy(&word, data + 4u * words, sizeof word);
                SDMMC1_FIFOR = word;
                words++;
            }
        }
        else if ((status & SDMMC1_STAR_DATAEND_MASK) != 0)
        {
            return words != BLOCK_WORDS ? failed(CONTROLLER) : is_released() ? DONE : failed(BUSY);
        }
        else if (now >= end)
        {
            return failed(is_released() ? CONTROLLER : BUSY);
        }
    }
}
