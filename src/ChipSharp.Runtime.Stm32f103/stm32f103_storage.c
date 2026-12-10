// ChipSharp runtime for the STM32F103C8 (the Blue Pill): the storage area (ChipSharp.Hardware.Storage). Freestanding,
// like stm32f103_runtime.c; only a program that uses Storage is built with this file (Stm32f103Runtime's
// IStorageRuntime).
//
// The area: the flash after the program, from the first 1 KB page it leaves free to the end of the 64 KB (the linker
// script's __chipsharp_storage_start and _end), read where it is. Written through the flash program and erase
// controller (RM0008, 3.3.3 "Flash memory organization" and the PM0075 programming manual): KEYR's two keys unlock
// FLASH_CR, PER with AR and STRT erases a page, PG with a 16-bit store programs a half-word (so a write's offset and length
// are even), BSY polled after each, PGERR and WRPRTERR checked, LOCK set again after. The HSI the controller needs is
// on (the start-up keeps it). A half-word that is not 0xFFFF cannot be programmed (PGERR), so Write checks first that its
// bytes read 0xFF, and reads them back after; Erase reads its pages back.
//
// What runs meanwhile: the code runs from this one bank, whose reads stall while it is busy, so the core and its
// interrupts wait: 20 to 40 ms for each page erased, 52.5 us (70 at most) for each half-word (the datasheet's tERASE and
// tprog).
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   1024
//   ChipSharp_Runtime_StorageWriteSize   2
//   ChipSharp_Runtime_StorageRead        from the flash where it is
//   ChipSharp_Runtime_StorageWrite       a half-word at a time, then read back
//   ChipSharp_Runtime_StorageErase       page by page, then read back

#include "stm32f103_chip.h"

#define ERASE_UNIT 1024u
#define WRITE_UNIT 2u

#define KEY1 0x45670123u
#define KEY2 0xcdef89abu
#define SR_BSY (1u << 0)
#define SR_PGERR (1u << 2)
#define SR_WRPRTERR (1u << 4)
#define SR_EOP (1u << 5)
#define CR_PG (1u << 0)
#define CR_PER (1u << 1)
#define CR_STRT (1u << 6)
#define CR_LOCK (1u << 7)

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

    FLASH_SR = SR_EOP | SR_PGERR | SR_WRPRTERR;
}

// FLASH_CR locked again; true when the operation was not refused.
static int finish(void)
{
    int done = (FLASH_SR & (SR_PGERR | SR_WRPRTERR)) == 0;
    FLASH_CR = CR_LOCK;
    return done;
}

// A half-word at address (even) from two bytes.
static int program_unit(u32 address, const chipsharp_u8 *bytes)
{
    unlock();
    FLASH_CR = CR_PG;
    *(volatile unsigned short *)address = (unsigned short)(bytes[0] | (bytes[1] << 8));
    wait_flash();
    return finish();
}

// The 1 KB page at address.
static int erase_unit(u32 address)
{
    unlock();
    FLASH_CR = CR_PER;
    FLASH_AR = address;
    FLASH_CR = CR_PER | CR_STRT;
    wait_flash();
    return finish();
}

// After a write or an erase: nothing to do (the prefetch buffer follows the flash).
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
