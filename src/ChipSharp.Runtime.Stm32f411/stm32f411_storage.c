// ChipSharp runtime for the STM32F411CE (the Black Pill): the storage area (ChipSharp.Hardware.Storage). Freestanding,
// like stm32f411_runtime.c; only a program that uses Storage is built with this file (Stm32f411Runtime's
// IStorageRuntime).
//
// The area: the flash after the program, from the first of the 128 KB sectors it leaves free to the end of the 512 KB
// (the linker script's __chipsharp_storage_start and _end): sectors 5, 6 and 7 at 0x08020000, 0x08040000 and 0x08060000
// (RM0383, 3.3 "Embedded flash memory": sectors 0-3 are 16 KB, 4 is 64 KB, 5-7 128 KB; the area never starts below
// sector 5, the target's "storage.from", so that it is in erase units of one size). Read where it is. Written through
// the flash interface (RM0383 3.5-3.6): KEYR's two keys unlock FLASH_CR; SER, SNB and STRT erase a sector, its
// parallelism x32 (PSIZE 10: 2.7-3.6 V); PG with PSIZE x8 programs a byte at a time; BSY polled after each, the error
// flags checked (and cleared), LOCK set again after. The data and instruction caches are reset after each change, as
// ST's HAL does after an erase (FLASH_FlushCaches): a line read before must not be read again. Write checks first that
// its bytes read 0xFF, and reads them back after; Erase reads its sectors back.
//
// What runs meanwhile: the code runs from this one bank, whose reads stall while it is busy, so the core and its
// interrupts wait: a 128 KB sector's erase takes 1 s (2 s at most), a byte 16 us (100 at most) (the datasheet's
// tERASE128KB at x32 and tprog). Serial bytes that arrive during an erase are lost.
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   131072
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        from the flash where it is
//   ChipSharp_Runtime_StorageWrite       a byte at a time, then read back
//   ChipSharp_Runtime_StorageErase       sector by sector, then read back

#include "stm32f411_chip.h"

#define ERASE_UNIT 0x20000u
#define WRITE_UNIT 1u

#define FIRST_BIG_SECTOR 5u          // sector 5 at 0x08020000, the first of 128 KB
#define FIRST_BIG_ADDRESS 0x08020000u
#define KEY1 0x45670123u
#define KEY2 0xcdef89abu
#define SR_EOP (1u << 0)
#define SR_ERRORS 0x1f2u             // OPERR, WRPERR, PGAERR, PGPERR, PGSERR, RDERR
#define SR_BSY (1u << 16)
#define CR_PG (1u << 0)
#define CR_SER (1u << 1)
#define CR_SNB(n) ((u32)(n) << 3)
#define CR_PSIZE_X8 (0u << 8)
#define CR_PSIZE_X32 (2u << 8)
#define CR_STRT (1u << 16)
#define CR_LOCK (1u << 31)
#define ACR_ICEN (1u << 9)
#define ACR_DCEN (1u << 10)
#define ACR_ICRST (1u << 11)
#define ACR_DCRST (1u << 12)

static void wait_flash(void)
{
    while (FLASH_SR & SR_BSY)
    {
    }
}

// FLASH_CR unlocked, the flags of the last operation cleared.
static void unlock(void)
{
    wait_flash();
    if (FLASH_CR & CR_LOCK)
    {
        FLASH_KEYR = KEY1;
        FLASH_KEYR = KEY2;
    }

    FLASH_SR = SR_EOP | SR_ERRORS;
}

// FLASH_CR locked again; true when the operation raised no error.
static int finish(void)
{
    int done = (FLASH_SR & SR_ERRORS) == 0;
    FLASH_CR = CR_LOCK;
    return done;
}

// A byte at address.
static int program_unit(u32 address, const chipsharp_u8 *bytes)
{
    unlock();
    FLASH_CR = CR_PG | CR_PSIZE_X8;
    *(volatile chipsharp_u8 *)address = bytes[0];
    wait_flash();
    return finish();
}

// The 128 KB sector at address.
static int erase_unit(u32 address)
{
    unlock();
    FLASH_CR = CR_SER | CR_SNB(FIRST_BIG_SECTOR + (address - FIRST_BIG_ADDRESS) / ERASE_UNIT) | CR_PSIZE_X32;
    FLASH_CR |= CR_STRT;
    wait_flash();
    return finish();
}

// After a write or an erase: the caches reset (each off, reset, then on again as it was).
static void after_change(void)
{
    u32 acr = FLASH_ACR;
    FLASH_ACR = acr & ~(ACR_ICEN | ACR_DCEN);
    FLASH_ACR = (acr & ~(ACR_ICEN | ACR_DCEN)) | ACR_ICRST | ACR_DCRST;
    FLASH_ACR = acr & ~(ACR_ICEN | ACR_DCEN | ACR_ICRST | ACR_DCRST);
    FLASH_ACR = acr;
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
