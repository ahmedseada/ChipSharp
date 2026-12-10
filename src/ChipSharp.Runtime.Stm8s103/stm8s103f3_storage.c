// ChipSharp runtime for the STM8S103F3: the storage area (ChipSharp.Hardware.Storage), the chip's 640 bytes of data
// EEPROM at 0x4000. Built with SDCC, like the rest of this runtime; only a program that uses Storage has this file
// (Stm8s103Runtime's IStorageRuntime).
//
// The area is the whole data EEPROM: the 8 KB of flash is the program's, and SDCC's linker fills it from its start. The
// EEPROM is in the address space, so it is read where it is. It is written as the live loader writes it
// (stm8s103f3_live.c; RM0016, "STM8S and STM8AF microcontroller families", 4.5.2 and 4.6): the MASS keys in (0xAE then
// 0x56 to FLASH_DUKR, then DUL set in FLASH_IAPSR), the bytes stored, EOP awaited in FLASH_IAPSR (each write erases and
// writes in one go, 6 ms), and locked again after (DUL cleared). A whole word (four bytes from a multiple of 4) is one
// word programming (FLASH_CR2's WPRG, FLASH_NCR2's NWPRG: 4.6.3), the bytes around it a byte programming each (4.6.2);
// a byte, or a word, that holds already what is written is not written again (less wear, less time). Each is read back.
// Erase writes 0xFF.
//
// While a write is under way the CPU waits (the STM8S103 has no read-while-write: its code in flash cannot be read
// meanwhile), so interrupts wait too: up to 6 ms for each byte or word written.
//
//   ChipSharp_Runtime_StorageSize        640
//   ChipSharp_Runtime_StorageEraseSize   1
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        from the EEPROM where it is
//   ChipSharp_Runtime_StorageWrite       the words and bytes that differ, each read back
//   ChipSharp_Runtime_StorageErase       0xFF into the words and bytes that are not, each read back

#include "chipsharp_hardware.h"
#include "stm8_runtime.h"

#define EEPROM 0x4000u
#define EEPROM_SIZE 640
#define WORD 4u

#define REG(address) (*(volatile u8 *)(address))
#define FLASH_CR2 0x505Bu
#define FLASH_NCR2 0x505Cu
#define FLASH_IAPSR 0x505Fu
#define FLASH_DUKR 0x5064u
#define CR2_WPRG 0x40u
#define IAPSR_WR_PG_DIS 0x01u
#define IAPSR_EOP 0x04u
#define IAPSR_DUL 0x08u

// count bytes (1, or WORD from a multiple of 4) at address from bytes, or value in each when bytes is 0, unless they
// hold them already; 1 when they read back so.
static chipsharp_i32 program(u16 address, const chipsharp_u8 *bytes, u8 value, u8 count)
{
    u8 i;
    u8 status;
    u8 same = 1;
    volatile u8 *to = (volatile u8 *)address;
    for (i = 0; i < count; i++)
    {
        if (to[i] != (bytes != 0 ? bytes[i] : value))
        {
            same = 0;
        }
    }

    if (same)
    {
        return 1;
    }

    REG(FLASH_DUKR) = 0xAE;
    REG(FLASH_DUKR) = 0x56;
    while ((REG(FLASH_IAPSR) & IAPSR_DUL) == 0)
    {
    }

    if (count == WORD)
    {
        REG(FLASH_CR2) = CR2_WPRG;
        REG(FLASH_NCR2) = (u8)~CR2_WPRG;
    }

    for (i = 0; i < count; i++)
    {
        to[i] = bytes != 0 ? bytes[i] : value;
    }

    do
    {
        status = REG(FLASH_IAPSR);
    } while ((status & (IAPSR_EOP | IAPSR_WR_PG_DIS)) == 0);

    REG(FLASH_IAPSR) = (u8)(status & ~IAPSR_DUL);
    for (i = 0; i < count; i++)
    {
        if (to[i] != (bytes != 0 ? bytes[i] : value))
        {
            return 0;
        }
    }

    return (status & IAPSR_WR_PG_DIS) == 0;
}

// count bytes at offset from data, or value in each when data is 0: whole words as words, the rest byte by byte.
static chipsharp_i32 store(chipsharp_i32 offset, const chipsharp_u8 *data, u8 value, chipsharp_i32 count)
{
    chipsharp_i32 done = 0;
    chipsharp_i32 stored = 1;
    while (done < count)
    {
        u16 address = (u16)(EEPROM + (u16)(offset + done));
        u8 take = (address & (WORD - 1u)) == 0 && count - done >= (chipsharp_i32)WORD ? WORD : 1;
        stored &= program(address, data != 0 ? data + done : 0, value, take);
        done += take;
    }

    return stored;
}

// True when count bytes from offset are inside the EEPROM (ChipSharp.Library checked it already).
static chipsharp_i32 inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && offset <= EEPROM_SIZE && count <= EEPROM_SIZE - offset;
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void) CHIPSHARP_REENTRANT
{
    return EEPROM_SIZE;
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void) CHIPSHARP_REENTRANT
{
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void) CHIPSHARP_REENTRANT
{
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count)
{
    chipsharp_i32 i;
    const volatile u8 *from = (const volatile u8 *)(u16)(EEPROM + (u16)offset);
    if (!inside(offset, count))
    {
        return 0;
    }

    for (i = 0; i < count; i++)
    {
        data[i] = from[i];
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    return inside(offset, count) && store(offset, data, 0, count);
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    return inside(offset, length) && store(offset, 0, 0xFF, length);
}
