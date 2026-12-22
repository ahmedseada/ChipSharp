// ChipSharp runtime for Espressif's chips: ChipSharp.Hardware.SdBus's functions on the SD/MMC host of the ESP32 and the
// ESP32-S3, but SdBusOpen and SdBusClose, which are the chip's own, as its pins are. espressif_sdmmc.h, which has the host
// itself and says how a block goes, comes first; the chip's file includes both.
#ifndef ESPRESSIF_SDMMC_BUS_H
#define ESPRESSIF_SDMMC_BUS_H

chipsharp_i32 ChipSharp_Runtime_SdBusClock(chipsharp_i32 hertz)
{
    check_open();
    if (hertz < (chipsharp_i32)SLOWEST_HZ)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: An SD bus clock of {0} Hz is not one the " SD_CHIP " "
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
    width = SDHOST_CTYPE_CARD_WIDTH4(lines == 4 ? 1u << SD_CARD : 0u);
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
        if (SD_WAIT_COMMAND_DONE)
        {
            (void)wait_for(INT_COMMAND_DONE, microseconds_from_now(COMMAND_MICROSECONDS));
        }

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
        unsigned long long now = SD_TICKS();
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
        unsigned long long now = SD_TICKS();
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

#endif
