// ChipSharp runtime for the STM32H743VI (the WeAct board): the storage area (ChipSharp.Hardware.Storage). Freestanding,
// like stm32h743_runtime.c; only a program that uses Storage is built with this file (Stm32h743Runtime's
// IStorageRuntime).
//
// The area: the flash after the program, from the first 128 KB sector it leaves free to the end of the 2 MB (the linker
// script's __chipsharp_storage_start and _end): bank 1's last sectors and all of bank 2 (0x08100000-0x081FFFFF) while
// the program is under 1 MB. Read where it is (the D-cache is off: stm32h743_runtime.c turns on the I-cache only).
// Written through the embedded flash's interface (RM0433, 4.3.9 "FLASH program operations" and 4.3.10 "FLASH erase
// operations"), each bank through its own registers (FLASH_KEYR1, _CR1, _SR1, _CCR1; bank 2's 0x100 on): the two keys
// unlock its CR; SER, SNB and START erase a sector (parallelism x32, PSIZE 10: 2.7-3.6 V), QW polled until it is done;
// PG then eight 32-bit stores program a flash word of 32 bytes (256 bits and its ECC: a flash word is written once
// between erases, so a write's offset and length are multiples of 32), QW polled; the error flags checked and cleared
// (CCR), LOCK set again after. Write checks first that its bytes read 0xFF, and reads them back after; Erase reads its
// sectors back.
//
// What runs meanwhile: the code is in bank 1. An erase or write in bank 2 leaves it running, interrupts and all
// (read-while-write between the banks). One in bank 1 (a program under 896 KB gives the area some of bank 1 too) stalls
// the core's reads of bank 1, so the core and its interrupts wait: a 128 KB sector's erase takes 1.1 s (2.2 s at most),
// a flash word 130 us (260 at most) (the datasheet's tERASE128KB and tprog at x32).
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   131072
//   ChipSharp_Runtime_StorageWriteSize   32
//   ChipSharp_Runtime_StorageRead        from the flash where it is
//   ChipSharp_Runtime_StorageWrite       a flash word at a time, then read back
//   ChipSharp_Runtime_StorageErase       sector by sector, then read back

#include "stm32h743_chip.h"

#define ERASE_UNIT 0x20000u
#define WRITE_UNIT 32u

#define FLASH_BASE 0x08000000u
#define BANK_SIZE 0x100000u
#define REGISTERS 0x52002000u
#define BANK_REG(bank, offset) (*(volatile u32 *)(REGISTERS + 0x100u * (bank) + (offset)))
#define KEYR(bank) BANK_REG(bank, 0x04u)
#define CR(bank) BANK_REG(bank, 0x0cu)
#define SR(bank) BANK_REG(bank, 0x10u)
#define CCR(bank) BANK_REG(bank, 0x14u)
#define KEY1 0x45670123u
#define KEY2 0xcdef89abu
#define SR_BSY (1u << 0)
#define SR_QW (1u << 2)
#define SR_ERRORS 0x07ee0000u        // WRPERR, PGSERR, STRBERR, INCERR, OPERR, RDPERR, RDSERR, SNECCERR, DBECCERR
#define SR_EOP (1u << 16)
#define CR_LOCK (1u << 0)
#define CR_PG (1u << 1)
#define CR_SER (1u << 2)
#define CR_PSIZE_X32 (2u << 4)
#define CR_START (1u << 7)
#define CR_SNB(n) ((u32)(n) << 8)

static void wait_bank(u32 bank)
{
    while (SR(bank) & (SR_QW | SR_BSY))
    {
    }
}

// The bank's CR unlocked, the flags of the last operation cleared.
static void unlock(u32 bank)
{
    wait_bank(bank);
    if (CR(bank) & CR_LOCK)
    {
        KEYR(bank) = KEY1;
        KEYR(bank) = KEY2;
    }

    CCR(bank) = SR_EOP | SR_ERRORS;
}

// The bank's CR locked again; true when the operation raised no error.
static int finish(u32 bank)
{
    int done = (SR(bank) & SR_ERRORS) == 0;
    CCR(bank) = SR_EOP | SR_ERRORS;
    CR(bank) = CR_LOCK;
    return done;
}

static u32 bank_of(u32 address)
{
    return (address - FLASH_BASE) / BANK_SIZE;
}

// A 32-byte flash word at address (a multiple of 32) from bytes, as eight 32-bit stores.
static int program_unit(u32 address, const chipsharp_u8 *bytes)
{
    u32 bank = bank_of(address);
    volatile u32 *to = (volatile u32 *)address;
    unlock(bank);
    CR(bank) = CR_PG | CR_PSIZE_X32;
    __asm__ volatile("isb\n\tdsb" ::: "memory");
    for (u32 i = 0; i < WRITE_UNIT / 4u; i++)
    {
        to[i] = (u32)bytes[4 * i] | ((u32)bytes[4 * i + 1] << 8) | ((u32)bytes[4 * i + 2] << 16)
            | ((u32)bytes[4 * i + 3] << 24);
    }

    __asm__ volatile("isb\n\tdsb" ::: "memory");
    wait_bank(bank);
    return finish(bank);
}

// The 128 KB sector at address.
static int erase_unit(u32 address)
{
    u32 bank = bank_of(address);
    unlock(bank);
    CR(bank) = CR_SER | CR_SNB(((address - FLASH_BASE) % BANK_SIZE) / ERASE_UNIT) | CR_PSIZE_X32;
    CR(bank) |= CR_START;
    wait_bank(bank);
    return finish(bank);
}

// After a write or an erase: nothing to do (the D-cache is off; the I-cache never holds the area).
static void after_change(void)
{
}

// ---- the area, from the linker script (only a program that refers to them has them) ---------------------------------

extern chipsharp_u8 __chipsharp_storage_start[];
extern chipsharp_u8 __chipsharp_storage_end[];

static u32 area_size(void)
{
    return (u32)(__chipsharp_storage_end - __chipsharp_storage_start);
}

// True when count bytes from offset are inside the area (ChipSharp.Library checked it already: this keeps a mistaken
// call from writing anywhere else).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && (u32)offset <= area_size() && (u32)count <= area_size() - (u32)offset;
}

// True when every one of count bytes at at reads value.
static int all(const volatile chipsharp_u8 *at, u32 count, chipsharp_u8 value)
{
    for (u32 i = 0; i < count; i++)
    {
        if (at[i] != value)
        {
            return 0;
        }
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    return (chipsharp_i32)area_size();
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void)
{
    return (chipsharp_i32)ERASE_UNIT;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void)
{
    return (chipsharp_i32)WRITE_UNIT;
}

chipsharp_i32 ChipSharp_Runtime_StorageRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count))
    {
        return 0;
    }

    const volatile chipsharp_u8 *from = __chipsharp_storage_start + offset;
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = from[i];
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count) || ((u32)offset & (WRITE_UNIT - 1u)) != 0 || ((u32)count & (WRITE_UNIT - 1u)) != 0)
    {
        return 0;
    }

    // erased first: a unit that is not erased cannot be programmed again
    const volatile chipsharp_u8 *to = __chipsharp_storage_start + offset;
    if (!all(to, (u32)count, 0xFFu))
    {
        return 0;
    }

    for (u32 done = 0; done < (u32)count; done += WRITE_UNIT)
    {
        if (!program_unit((u32)(to + done), data + done))
        {
            return 0;
        }
    }

    after_change();
    // read back: bytes the flash did not take (a worn or protected flash) are the write's failure
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (to[i] != data[i])
        {
            return 0;
        }
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!inside(offset, length) || ((u32)offset & (ERASE_UNIT - 1u)) != 0 || ((u32)length & (ERASE_UNIT - 1u)) != 0)
    {
        return 0;
    }

    const volatile chipsharp_u8 *at = __chipsharp_storage_start + offset;
    for (u32 done = 0; done < (u32)length; done += ERASE_UNIT)
    {
        if (!erase_unit((u32)(at + done)))
        {
            return 0;
        }
    }

    after_change();
    return all(at, (u32)length, 0xFFu);
}
