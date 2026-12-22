// ChipSharp runtime for the STM32F411CE: ChipSharp.Hardware.SdBus, the 4-bit SD bus of the chip's SDIO host (RM0383 Rev
// 4, chapter 21) with DMA2 (chapter 9). Only a program that uses SdBus has this file.
//
// Pins, all AF12 (DS10314 Rev 8, Table 9): the clock PB15 (31), the command line PA6 (6), data 0 PB7 (23) or PB4 (20),
// data 1 PA8 (8), data 2 PA9 (9), data 3 PB5 (21); on this package each line but data 0 has one pin. PA9 is USART1's TX
// too, so a board whose console is USART1 has no SD bus ("sdBus" of targets/board/blackpill-f411*.json). The command and
// data lines have the pins' pull-ups (PUPDR; 30 to 50 kOhm, DS10314 Table 53), which a card's bus needs so that no line
// floats, and push-pull outputs at OSPEEDR 10, the speed DS10314 6.3.24 gives SDIO's timing for.
//
// Clock: SDIOCLK is the PLL's Q output, 48 MHz here (stm32f411_runtime.c), and SDIO_CK = SDIOCLK / (CLKDIV + 2) (21.9.2):
// 24 MHz to 186.8 kHz. BYPASS (48 MHz) is not used: above the 25 MHz of a card's default speed. PWRSAV stays 0, so the
// clock runs between commands too, which a card that is busy needs. The bus's condition PCLK2 >= 3/8 of SDIO_CK (21.3)
// holds: 96 MHz.
//
// The errata (ES0287 Rev 6): 2.3.1, the hardware flow control gives glitches on SDIO_CK and wrong data: HWFC_EN stays 0,
// so the FIFO must be served in time, which is why a block goes through DMA2; 2.3.2, CCRCFAIL is set for an answer that
// has no CRC (R3): such an answer counts as one; 2.3.3, NEGEDGE must stay 0; 2.3.5, an underrun the host does not see
// needs clocks far from these (PCLK2 and SDIOCLK three periods each, 94 ns, against the 333 ns of a FIFO word at 24 MHz
// and 4 lines).
//
// A block. DMA2's stream 6 on channel 4 (Table 28; stream 3 has SDIO too, and SPI1's TX), the peripheral its flow
// controller, a word at a time in bursts of 4 on SDIO_FIFO's side (21.3.2, step 4), a byte at a time on the memory's, so
// that the program's 512 bytes can be anywhere in the SRAM, at any address (the DMA's FIFO packs them; its threshold is
// full, as three quarters is forbidden with bursts of 4 words: 9.3.12). SDIO's last request ends the stream, which
// clears EN and sets TCIF6 (9.3.15). A read starts the data path before the command, as the
// card may send its block right after its answer; a write starts it after the answer (21.3.2, step 5 d). A write counts
// as done when the card has said that the CRC was right (DBCKEND), the data path has seen it let go of data 0 (its Busy
// state, 21.3.1) and the pin reads high.
//
// After any error the DMA stream is stopped and SDIO is reset (RCC_APB2RSTR.SDIORST) and set up as it was, so that the
// FIFO, the data path and every flag start anew. Every wait has an end, in microseconds of the base's clock.

#include "stm32f411_chip.h"

#define SDIOCLK_HZ 48000000u
#define FASTEST_HZ (SDIOCLK_HZ / 2u)            // CLKDIV 0
#define SLOWEST_HZ (SDIOCLK_HZ / 257u + 1u)     // CLKDIV 255; the division has a remainder
#define START_HZ 400000                         // a card's identification clock, at most

#define CLOCK_PIN 31
#define COMMAND_PIN 6
#define DATA0_PIN 23
#define DATA0_OTHER_PIN 20
#define DATA1_PIN 8
#define DATA2_PIN 9
#define DATA3_PIN 21
#define AF_SDIO 12u                             // DS10314 Table 9, "AF12: SDIO"
#define SPEED_SDIO 2u                           // OSPEEDR 10 (DS10314 6.3.24)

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

// The waits. A command's: its 48 bits, the 64 clocks SDIO waits for an answer (21.3.1, CTIMEOUT) and an answer's 136 bits
// are 1.3 ms at the slowest clock. A block read's and a busy card's: chipsharp_hardware.h's bounds (docs/hardware/
// sd-bus.md says where they come from), in the data timer's card clocks and, a little later, by the base's clock
#define COMMAND_MICROSECONDS 20000u
#define READ_MILLISECONDS 300u
#define BUSY_MILLISECONDS 600u
#define EXTRA_MICROSECONDS 50000u
#define DMA_MICROSECONDS 10000u

#define COMMAND_FLAGS (SDIO_ICR_CCRCFAILC_MASK | SDIO_ICR_CTIMEOUTC_MASK | SDIO_ICR_CMDRENDC_MASK | SDIO_ICR_CMDSENTC_MASK)
#define DATA_FLAGS (SDIO_ICR_DCRCFAILC_MASK | SDIO_ICR_DTIMEOUTC_MASK | SDIO_ICR_TXUNDERRC_MASK | SDIO_ICR_RXOVERRC_MASK \
    | SDIO_ICR_DATAENDC_MASK | SDIO_ICR_STBITERRC_MASK | SDIO_ICR_DBCKENDC_MASK)
#define DATA_ERRORS (SDIO_STA_DCRCFAIL_MASK | SDIO_STA_DTIMEOUT_MASK | SDIO_STA_TXUNDERR_MASK | SDIO_STA_RXOVERR_MASK \
    | SDIO_STA_STBITERR_MASK)
#define STREAM_FLAGS (DMA2_HIFCR_CTCIF6_MASK | DMA2_HIFCR_CHTIF6_MASK | DMA2_HIFCR_CTEIF6_MASK \
    | DMA2_HIFCR_CDMEIF6_MASK | DMA2_HIFCR_CFEIF6_MASK)

static u8 open;
static u8 data0_pin;
static u32 clkcr;       // SDIO_CLKCR as it should be: the divider, the lines, the clock on
static u32 clock_hz;    // SDIO_CK's hertz
static u32 answer[4];   // the last answer, its lowest 32 bits first

// Between two writes of POWER, CLKCR, CMD or DCTRL: three SDIOCLK and two PCLK2 periods (21.9.1, 21.9.4, 21.9.9), 84 ns,
// and seven HCLK for POWER and CLKCR, 73 ns. Eight reads of a register over APB2 take longer.
static void settle(void)
{
    for (u32 i = 0; i < 8u; i++)
    {
        (void)SDIO_POWER;
    }
}

// Waits until one of flags is set in SDIO_STA, or the time is over: SDIO_STA as it was read last. The time is taken
// before the flags, so an interrupt in between costs no flag.
static u32 wait_for(u32 flags, u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        u32 status = SDIO_STA;
        if ((status & flags) != 0 || now >= end)
        {
            return status;
        }
    }
}

// Waits until the card lets go of data 0 (its pin's level is in IDR in the alternate function too: RM0383 8.3.11).
static chipsharp_i32 released(void)
{
    u64 end = armv7m_microseconds() + BUSY_MILLISECONDS * 1000u;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        if ((STM32_IDR(data0_pin) & STM32_MASK(data0_pin)) != 0)
        {
            return DONE;
        }

        if (now >= end)
        {
            return BUSY;
        }
    }
}

// The stream off: EN cleared, then read until it is 0, as the transfer under way ends first (9.3.17).
static void dma_stop(void)
{
    DMA2_S6CR &= ~DMA2_S6CR_EN_MASK;
    u64 end = armv7m_microseconds() + DMA_MICROSECONDS;
    while ((DMA2_S6CR & DMA2_S6CR_EN_MASK) != 0 && armv7m_microseconds() < end)
    {
    }
}

// The stream between SDIO's FIFO and the 512 bytes at data. DIR 00 is the peripheral to memory, 01 memory to peripheral;
// NDTR is the peripheral's to count when it is the flow controller.
static void dma_start(const chipsharp_u8 *data, u32 to_card)
{
    dma_stop();
    DMA2_HIFCR = STREAM_FLAGS;
    DMA2_S6PAR = SDIO_FIFO_ADDRESS;
    DMA2_S6M0AR = (u32)data;
    DMA2_S6NDTR = 512u / 4u;
    DMA2_S6FCR = DMA2_S6FCR_DMDIS_MASK | DMA2_S6FCR_FTH(3);
    u32 settings = DMA2_S6CR_CHSEL(4) | DMA2_S6CR_PBURST(1) | DMA2_S6CR_PL(3) | DMA2_S6CR_PSIZE(2) | DMA2_S6CR_MSIZE(0)
        | DMA2_S6CR_MINC_MASK | DMA2_S6CR_DIR(to_card) | DMA2_S6CR_PFCTRL_MASK;
    DMA2_S6CR = settings;
    __asm__ volatile("dsb" : : : "memory");     // the program's bytes are in the SRAM before the DMA reads them
    DMA2_S6CR = settings | DMA2_S6CR_EN_MASK;
}

// Waits until the stream has moved everything (the peripheral said so and the DMA's FIFO is empty: EN reads 0).
static chipsharp_i32 dma_finish(void)
{
    u64 end = armv7m_microseconds() + DMA_MICROSECONDS;
    for (;;)
    {
        u64 now = armv7m_microseconds();
        if ((DMA2_S6CR & DMA2_S6CR_EN_MASK) == 0)
        {
            break;
        }

        if (now >= end)
        {
            return CONTROLLER;
        }
    }

    __asm__ volatile("dsb" : : : "memory");     // the bytes the DMA wrote are the ones read from here on
    return (DMA2_HISR & (DMA2_HISR_TEIF6_MASK | DMA2_HISR_TCIF6_MASK)) == DMA2_HISR_TCIF6_MASK ? DONE : CONTROLLER;
}

// SDIO reset and set up again as clkcr says, with the power on (PWRCTRL 11: the card is clocked).
static void start(void)
{
    u32 mask = armv7m_mask();
    RCC_APB2RSTR |= RCC_APB2RSTR_SDIORST_MASK;
    (void)RCC_APB2RSTR;
    RCC_APB2RSTR &= ~RCC_APB2RSTR_SDIORST_MASK;
    (void)RCC_APB2RSTR;
    armv7m_unmask(mask);
    SDIO_POWER = SDIO_POWER_PWRCTRL(3);
    settle();
    SDIO_CLKCR = clkcr;
    settle();
}

// After an error: the DMA first, then SDIO. Gives the error back.
static chipsharp_i32 failed(chipsharp_i32 error)
{
    dma_stop();
    start();
    return error;
}

static void check_open(void)
{
    if (!open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: The SD bus is not open: call SdBus.Open(31, 6, 23, "
            "8, 9, 21) first.", 0, 0, 0, 0);
    }
}

static void check_pin(chipsharp_i32 pin, chipsharp_i32 right, const char *message)
{
    if (pin != right)
    {
        chipsharp_hardware_failure(message, pin, 0, 0, 0);
    }
}

// The divider for the fastest SDIO_CK at or below hertz: CLKDIV + 2 = 48 MHz / hertz, rounded up.
static void divide(u32 hertz)
{
    u32 divider = hertz >= FASTEST_HZ ? 2u : (SDIOCLK_HZ + hertz - 1u) / hertz;
    clock_hz = SDIOCLK_HZ / divider;
    clkcr = (clkcr & ~SDIO_CLKCR_CLKDIV_MASK) | SDIO_CLKCR_CLKDIV(divider - 2u);
}

void ChipSharp_Runtime_SdBusOpen(chipsharp_i32 clock, chipsharp_i32 command, chipsharp_i32 data0, chipsharp_i32 data1,
    chipsharp_i32 data2, chipsharp_i32 data3)
{
    check_pin(clock, CLOCK_PIN, "System.ArgumentException: Pin {0} is not the SD bus's clock pin: on the STM32F411CE it is "
        "pin 31 (PB15). (Parameter 'clock')");
    check_pin(command, COMMAND_PIN, "System.ArgumentException: Pin {0} is not the SD bus's command pin: on the STM32F411CE "
        "it is pin 6 (PA6). (Parameter 'command')");
    if (data0 != DATA0_OTHER_PIN)
    {
        check_pin(data0, DATA0_PIN, "System.ArgumentException: Pin {0} is not a pin of the SD bus's data line 0: on the "
            "STM32F411CE it is pin 23 (PB7) or 20 (PB4). (Parameter 'data0')");
    }

    check_pin(data1, DATA1_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 1: on the "
        "STM32F411CE it is pin 8 (PA8). (Parameter 'data1')");
    check_pin(data2, DATA2_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 2: on the "
        "STM32F411CE it is pin 9 (PA9). (Parameter 'data2')");
    check_pin(data3, DATA3_PIN, "System.ArgumentException: Pin {0} is not the pin of the SD bus's data line 3: on the "
        "STM32F411CE it is pin 21 (PB5). (Parameter 'data3')");

    stm32_clock_on(&RCC_APB2ENR, RCC_APB2ENR_SDIOEN_MASK);
    stm32_clock_on(&RCC_AHB1ENR, RCC_AHB1ENR_DMA2EN_MASK);
    dma_stop();
    data0_pin = (u8)data0;
    clkcr = SDIO_CLKCR_CLKEN_MASK;              // one line (WIDBUS 00)
    divide(START_HZ);
    answer[0] = answer[1] = answer[2] = answer[3] = 0;
    start();

    const u8 lines[5] = { COMMAND_PIN, data0_pin, DATA1_PIN, DATA2_PIN, DATA3_PIN };
    for (u32 i = 0; i < 5u; i++)
    {
        stm32_alternate(lines[i], AF_SDIO, 0, SPEED_SDIO);
        stm32_pull(lines[i], STM32_PULL_UP);
    }

    stm32_alternate(CLOCK_PIN, AF_SDIO, 0, SPEED_SDIO);
    open = 1;
}

void ChipSharp_Runtime_SdBusClose(void)
{
    if (!open)
    {
        return;
    }

    open = 0;
    dma_stop();
    SDIO_CLKCR = 0;
    settle();
    SDIO_POWER = 0;                             // the card's clock stops
    settle();
    const u8 pins[6] = { CLOCK_PIN, COMMAND_PIN, data0_pin, DATA1_PIN, DATA2_PIN, DATA3_PIN };
    for (u32 i = 0; i < 6u; i++)
    {
        stm32_mode(pins[i], STM32_MODE_INPUT);
        stm32_pull(pins[i], STM32_PULL_NONE);
    }

    u32 mask = armv7m_mask();
    RCC_APB2ENR &= ~RCC_APB2ENR_SDIOEN_MASK;
    armv7m_unmask(mask);
}

chipsharp_i32 ChipSharp_Runtime_SdBusClock(chipsharp_i32 hertz)
{
    check_open();
    if (hertz < (chipsharp_i32)SLOWEST_HZ)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An SD bus clock of {0} Hz is not one the "
            "STM32F411CE makes: it makes 48 MHz / 2 to 257, 24 MHz to 186771 Hz. (Parameter 'hertz')", hertz, 0, 0, 0);
    }

    divide((u32)hertz);
    SDIO_CLKCR = clkcr;
    settle();
    return (chipsharp_i32)clock_hz;
}

void ChipSharp_Runtime_SdBusWidth(chipsharp_i32 lines)
{
    check_open();
    clkcr = (clkcr & ~SDIO_CLKCR_WIDBUS_MASK) | SDIO_CLKCR_WIDBUS(lines == 4 ? 1 : 0);
    SDIO_CLKCR = clkcr;
    settle();
}

// A command and its answer (21.3.1, the command path; 21.9.4). WAITRESP: 00 no answer, 01 a short one, 11 a long one. The
// command path keeps the eight clocks between commands itself.
static chipsharp_i32 send(u32 index, u32 argument, chipsharp_i32 kind)
{
    SDIO_ICR = COMMAND_FLAGS;
    SDIO_ARG = argument;
    SDIO_CMD = SDIO_CMD_CMDINDEX(index) | SDIO_CMD_WAITRESP(kind == ANSWER_NONE ? 0 : kind == ANSWER_LONG ? 3 : 1)
        | SDIO_CMD_CPSMEN_MASK;
    if (kind == ANSWER_NONE)
    {
        return (wait_for(SDIO_STA_CMDSENT_MASK, COMMAND_MICROSECONDS) & SDIO_STA_CMDSENT_MASK) != 0 ? DONE : CONTROLLER;
    }

    u32 status = wait_for(SDIO_STA_CMDREND_MASK | SDIO_STA_CCRCFAIL_MASK | SDIO_STA_CTIMEOUT_MASK, COMMAND_MICROSECONDS);
    if ((status & SDIO_STA_CTIMEOUT_MASK) != 0)
    {
        return NO_RESPONSE;
    }

    if ((status & (SDIO_STA_CMDREND_MASK | SDIO_STA_CCRCFAIL_MASK)) == 0)
    {
        return CONTROLLER;
    }

    // RESP1 has a short answer's 32 bits, or a long one's highest; RESP4 a long one's lowest (Table 123)
    if (kind == ANSWER_LONG)
    {
        answer[3] = SDIO_RESP1;
        answer[2] = SDIO_RESP2;
        answer[1] = SDIO_RESP3;
        answer[0] = SDIO_RESP4;
    }
    else
    {
        answer[0] = SDIO_RESP1;
        answer[1] = answer[2] = answer[3] = 0;
    }

    if (kind == ANSWER_SHORT_NO_CRC)
    {
        return DONE;                            // ES0287 2.3.2: CCRCFAIL says nothing here
    }

    if ((status & SDIO_STA_CCRCFAIL_MASK) != 0
        || (kind != ANSWER_LONG && (SDIO_RESPCMD & SDIO_RESPCMD_RESPCMD_MASK) != index))
    {
        return RESPONSE_CRC;
    }

    return DONE;
}

chipsharp_i32 ChipSharp_Runtime_SdBusCommand(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_i32 response)
{
    check_open();
    chipsharp_i32 result = send((u32)index, argument, response);
    if (result == CONTROLLER)
    {
        return failed(CONTROLLER);
    }

    if (result == DONE && response == ANSWER_SHORT_BUSY)
    {
        // the card may pull data 0 low up to two clocks after its answer: eight of them first
        chipsharp_i32 wait = (chipsharp_i32)(8000000u / clock_hz) + 1;
        ChipSharp_Runtime_DelayMicroseconds(wait);
        result = released();
    }

    return result;
}

chipsharp_u32 ChipSharp_Runtime_SdBusResponse(chipsharp_i32 word)
{
    return answer[(u32)word & 3u];
}

// What the flags of a block's end say; DONE when none of them is an error.
static chipsharp_i32 data_error(u32 status)
{
    return (status & (SDIO_STA_TXUNDERR_MASK | SDIO_STA_RXOVERR_MASK)) != 0 ? CONTROLLER
        : (status & (SDIO_STA_DCRCFAIL_MASK | SDIO_STA_STBITERR_MASK)) != 0 ? DATA_CRC
        : (status & SDIO_STA_DTIMEOUT_MASK) != 0 ? DATA_TIMEOUT
        : DONE;
}

// The data path on for one block of 512 bytes (DBLOCKSIZE 9) through the DMA: the timer and the length first (21.9.9).
static void data_start(u32 milliseconds, u32 direction)
{
    SDIO_DTIMER = clock_hz / 1000u * milliseconds;
    SDIO_DLEN = 512u;
    SDIO_DCTRL = SDIO_DCTRL_DBLOCKSIZE(9) | SDIO_DCTRL_DMAEN_MASK | direction | SDIO_DCTRL_DTEN_MASK;
    settle();
}

chipsharp_i32 ChipSharp_Runtime_SdBusRead(chipsharp_i32 index, chipsharp_u32 argument, chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;                                // 512: the library checked it
    check_open();
    SDIO_ICR = DATA_FLAGS;
    dma_start(data, 0);
    data_start(READ_MILLISECONDS, SDIO_DCTRL_DTDIR_MASK);
    chipsharp_i32 result = send((u32)index, argument, ANSWER_SHORT);
    if (result != DONE)
    {
        return failed(result);
    }

    u32 status = wait_for(DATA_ERRORS | SDIO_STA_DBCKEND_MASK, READ_MILLISECONDS * 1000u + EXTRA_MICROSECONDS);
    result = data_error(status);
    if (result == DONE && (status & SDIO_STA_DBCKEND_MASK) == 0)
    {
        result = CONTROLLER;
    }

    if (result == DONE)
    {
        result = dma_finish();
    }

    // an overrun while the last words went out shows only now
    if (result == DONE)
    {
        result = data_error(SDIO_STA);
    }

    SDIO_DCTRL = 0;
    settle();
    return result == DONE ? DONE : failed(result);
}

chipsharp_i32 ChipSharp_Runtime_SdBusWrite(chipsharp_i32 index, chipsharp_u32 argument, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    (void)count;
    check_open();
    SDIO_ICR = DATA_FLAGS;
    dma_start(data, 1);
    chipsharp_i32 result = send((u32)index, argument, ANSWER_SHORT);
    if (result != DONE)
    {
        return failed(result);
    }

    data_start(BUSY_MILLISECONDS, 0);
    u32 status = wait_for(DATA_ERRORS | SDIO_STA_DBCKEND_MASK, BUSY_MILLISECONDS * 1000u + EXTRA_MICROSECONDS);
    result = data_error(status);
    if (result == DONE && (status & SDIO_STA_DBCKEND_MASK) == 0)
    {
        result = CONTROLLER;
    }

    // the card said the CRC was right: the data path stays in its Busy state (TXACT) while data 0 is low
    if (result == DONE)
    {
        u64 end = armv7m_microseconds() + BUSY_MILLISECONDS * 1000u + EXTRA_MICROSECONDS;
        for (;;)
        {
            u64 now = armv7m_microseconds();
            status = SDIO_STA;
            if ((status & DATA_ERRORS) != 0 || (status & SDIO_STA_TXACT_MASK) == 0)
            {
                result = data_error(status);
                result = result == DATA_TIMEOUT ? BUSY : result;
                break;
            }

            if (now >= end)
            {
                result = BUSY;
                break;
            }
        }
    }

    if (result == DONE)
    {
        result = dma_finish();
    }

    if (result == DONE)
    {
        result = released();
    }

    SDIO_DCTRL = 0;
    settle();
    return result == DONE ? DONE : failed(result);
}
