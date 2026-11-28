// ChipSharp runtime for the STM8S103F3: the live loader's hooks (chipsharp_live.h). Built with SDCC, like the rest of
// this runtime.
//
// The store: the chip's 640 bytes of data EEPROM at 0x4000, two slots of 320 bytes. Not the 8 KB of flash, which the
// firmware takes almost all of and SDCC's linker fills from its start with no room kept; the data EEPROM is the
// program's to write, a word at a time, in place (RM0016, "STM8S and STM8AF microcontroller families", 4.6.3 "Word
// programming": FLASH_CR2's WPRG and FLASH_NCR2's NWPRG, the four bytes of a word from a multiple of 4, EOP in
// FLASH_IAPSR when done, 6 ms; erasing is part of it), once its MASS keys are in (4.5.2: 0xAE then 0x56 to FLASH_DUKR,
// and DUL set in FLASH_IAPSR), and is locked again after (DUL cleared). The EEPROM is in the address space: the VM reads
// the program where it is.
//
// The console's input: UART1's receive buffer (stm8s103f3_uart.c, chipsharp_console_receive), PD6 at 115200 baud.

#include "chipsharp_live.h"
#include "stm8_runtime.h"

#define EEPROM 0x4000u
#define SLOT 320u
#define UNIT 4u
#define HOLD 32u
#define CHUNK 32u

#define REG(address) (*(volatile u8 *)(address))
#define FLASH_CR2 0x505Bu
#define FLASH_NCR2 0x505Cu
#define FLASH_IAPSR 0x505Fu
#define FLASH_DUKR 0x5064u
#define CR2_WPRG 0x40u
#define IAPSR_WR_PG_DIS 0x01u
#define IAPSR_EOP 0x04u
#define IAPSR_DUL 0x08u

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// In stm8s103f3_uart.c: the next byte of UART1's input, or -1.
chipsharp_i32 chipsharp_console_receive(void);

const struct chipsharp_live_store chipsharp_live_store = {SLOT, HOLD, UNIT, CHUNK, CHIPSHARP_LIVE_KIND_EEPROM};

chipsharp_u8 chipsharp_live_hold[HOLD];
chipsharp_u8 chipsharp_live_unit[UNIT];
chipsharp_u8 chipsharp_live_frame[CHUNK + 4];

static u16 slot_address(chipsharp_u8 slot)
{
    return EEPROM + (u16)slot * SLOT;
}

// Programs the word at address (a multiple of 4) with bytes; 0 when done.
static chipsharp_u8 program_word(u16 address, const chipsharp_u8 *bytes)
{
    u8 i;
    u8 status;
    volatile u8 *to = (volatile u8 *)address;
    REG(FLASH_DUKR) = 0xAE;
    REG(FLASH_DUKR) = 0x56;
    while ((REG(FLASH_IAPSR) & IAPSR_DUL) == 0)
    {
    }

    REG(FLASH_CR2) = CR2_WPRG;
    REG(FLASH_NCR2) = (u8)~CR2_WPRG;
    for (i = 0; i < UNIT; i++)
    {
        to[i] = bytes[i];
    }

    do
    {
        status = REG(FLASH_IAPSR);
    } while ((status & (IAPSR_EOP | IAPSR_WR_PG_DIS)) == 0);

    REG(FLASH_IAPSR) = (u8)(status & ~IAPSR_DUL);
    for (i = 0; i < UNIT; i++)
    {
        if (to[i] != bytes[i])
        {
            return 1;
        }
    }

    return (status & IAPSR_WR_PG_DIS) != 0;
}

chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot)
{
    // the image's length 0: no start-up takes the slot
    static const chipsharp_u8 zero[UNIT] = {0, 0, 0, 0};
    return program_word(slot_address(slot) + 4, zero);
}

chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes)
{
    return program_word(slot_address(slot) + (u16)offset, bytes);
}

void chipsharp_live_store_read(chipsharp_u8 slot, chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count)
{
    const chipsharp_u8 *from = (const chipsharp_u8 *)(slot_address(slot) + (u16)offset);
    while (count-- != 0)
    {
        *bytes++ = *from++;
    }
}

const chipsharp_u8 *chipsharp_live_store_map(chipsharp_u8 slot, chipsharp_u32 length)
{
    (void)length;
    return (const chipsharp_u8 *)(slot_address(slot) + CHIPSHARP_LIVE_SLOT_HEADER);
}

chipsharp_u32 chipsharp_live_capacity(void)
{
    return SLOT - CHIPSHARP_LIVE_SLOT_HEADER;
}

chipsharp_i32 chipsharp_live_receive(void)
{
    return chipsharp_console_receive();
}

void chipsharp_live_tick(void)
{
    ChipSharp_Runtime_DelayMicroseconds(100);
}
