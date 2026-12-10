// ChipSharp runtime for the WCH CH32V003: the storage area (ChipSharp.Hardware.Storage). Freestanding, like
// ch32v003_runtime.c; only a program that uses Storage is built with this file (Ch32v003Runtime's IStorageRuntime).
//
// The area: the chip's 16 KB of flash after the program, from the first 64-byte page the image leaves free to the end
// (the linker script's __chipsharp_storage_start and _end), read where it is. Written through the flash controller as
// the live loader writes it (ch32v003_live.c; CH32V003 Reference Manual, 16 "Flash memory and user option bytes"):
// KEYR's keys unlock it, MODEKEYR's its fast modes. An erase is a 64-byte page's fast erase (FTER, 2.4 ms typical, 3.1 ms
// at most: datasheet 3.3.8). A write goes a half-word at a time by standard programming (PG, a 16-bit store, 2.4 ms
// each), so its offset and length are even; a whole erased page written at once is one fast page programming instead
// (FTPG: the page's buffer loaded a word at a time, then programmed in one go). Write checks first that its bytes read
// 0xFF and reads them back after; Erase reads its pages back. The flash is locked again after each.
//
// What runs meanwhile: the code runs from this flash, whose reads stall while it is busy, so the core and its interrupts
// wait: up to 3.1 ms for each page erased or half-word (or whole page) written.
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   64
//   ChipSharp_Runtime_StorageWriteSize   2
//   ChipSharp_Runtime_StorageRead        from the flash where it is
//   ChipSharp_Runtime_StorageWrite       half-words (or whole pages), then read back
//   ChipSharp_Runtime_StorageErase       page by page, then read back

#include "chipsharp_hardware.h"

#define PAGE 64u
#define HALF 2u

#define REG(address) (*(volatile unsigned int *)(address))

#define FLASH_KEYR 0x40022004u
#define FLASH_STATR 0x4002200cu
#define FLASH_CTLR 0x40022010u
#define FLASH_ADDR 0x40022014u
#define FLASH_MODEKEYR 0x40022024u
#define FLASH_KEY1 0x45670123u
#define FLASH_KEY2 0xcdef89abu

#define STATR_BSY (1u << 0)
#define STATR_WRPRTERR (1u << 4)
#define STATR_EOP (1u << 5)
#define CTLR_PG (1u << 0)
#define CTLR_STRT (1u << 6)
#define CTLR_LOCK (1u << 7)
#define CTLR_FLOCK (1u << 15)
#define CTLR_PAGE_PG (1u << 16)
#define CTLR_PAGE_ER (1u << 17)
#define CTLR_BUF_LOAD (1u << 18)
#define CTLR_BUF_RST (1u << 19)

// The area, from the linker script (only a program that refers to them has them).
extern chipsharp_u8 __chipsharp_storage_start[];
extern chipsharp_u8 __chipsharp_storage_end[];

static unsigned int area_size(void)
{
    return (unsigned int)(__chipsharp_storage_end - __chipsharp_storage_start);
}

// True when count bytes from offset are inside the area (ChipSharp.Library checked it already).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && (unsigned int)offset <= area_size()
        && (unsigned int)count <= area_size() - (unsigned int)offset;
}

static void wait_flash(void)
{
    while (REG(FLASH_STATR) & STATR_BSY)
    {
    }
}

// The keys: CTLR, then the fast modes, unlocked.
static void unlock(void)
{
    if (REG(FLASH_CTLR) & CTLR_LOCK)
    {
        REG(FLASH_KEYR) = FLASH_KEY1;
        REG(FLASH_KEYR) = FLASH_KEY2;
    }

    if (REG(FLASH_CTLR) & CTLR_FLOCK)
    {
        REG(FLASH_MODEKEYR) = FLASH_KEY1;
        REG(FLASH_MODEKEYR) = FLASH_KEY2;
    }
}

// Locks the flash again; true when the operation was refused (WRPRTERR); EOP and WRPRTERR cleared.
static int finish(void)
{
    int refused = (REG(FLASH_STATR) & STATR_WRPRTERR) != 0;
    REG(FLASH_STATR) = STATR_EOP | STATR_WRPRTERR;
    REG(FLASH_CTLR) = CTLR_LOCK | CTLR_FLOCK;
    return refused;
}

static void erase_page(unsigned int address)
{
    unlock();
    REG(FLASH_CTLR) = CTLR_PAGE_ER;
    REG(FLASH_ADDR) = address;
    REG(FLASH_CTLR) = CTLR_PAGE_ER | CTLR_STRT;
    wait_flash();
    finish();
}

// A whole page at address from bytes, by fast page programming.
static void program_page(unsigned int address, const chipsharp_u8 *bytes)
{
    volatile unsigned int *to = (volatile unsigned int *)address;
    unlock();
    REG(FLASH_CTLR) = CTLR_PAGE_PG;
    REG(FLASH_CTLR) = CTLR_PAGE_PG | CTLR_BUF_RST;
    wait_flash();
    for (unsigned int i = 0; i < PAGE / 4; i++)
    {
        to[i] = (unsigned int)bytes[4 * i] | ((unsigned int)bytes[4 * i + 1] << 8) | ((unsigned int)bytes[4 * i + 2] << 16)
            | ((unsigned int)bytes[4 * i + 3] << 24);
        REG(FLASH_CTLR) = CTLR_PAGE_PG | CTLR_BUF_LOAD;
        wait_flash();
    }

    REG(FLASH_ADDR) = address;
    REG(FLASH_CTLR) = CTLR_PAGE_PG | CTLR_STRT;
    wait_flash();
    finish();
}

// A half-word at address (even) from two bytes, by standard programming.
static void program_half(unsigned int address, const chipsharp_u8 *bytes)
{
    unlock();
    REG(FLASH_CTLR) = CTLR_PG;
    *(volatile unsigned short *)address = (unsigned short)(bytes[0] | (bytes[1] << 8));
    wait_flash();
    finish();
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    return (chipsharp_i32)area_size();
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void)
{
    return (chipsharp_i32)PAGE;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void)
{
    return (chipsharp_i32)HALF;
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
    if (!inside(offset, count) || ((unsigned int)offset & (HALF - 1u)) != 0 || ((unsigned int)count & (HALF - 1u)) != 0)
    {
        return 0;
    }

    // erased first: a half-word that is not 0xFFFF cannot be programmed again
    const volatile chipsharp_u8 *to = __chipsharp_storage_start + offset;
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (to[i] != 0xFFu)
        {
            return 0;
        }
    }

    unsigned int done = 0;
    while (done < (unsigned int)count)
    {
        unsigned int address = (unsigned int)to + done;
        if ((address & (PAGE - 1u)) == 0 && (unsigned int)count - done >= PAGE)
        {
            program_page(address, data + done);
            done += PAGE;
        }
        else
        {
            program_half(address, data + done);
            done += HALF;
        }
    }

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
    if (!inside(offset, length) || ((unsigned int)offset & (PAGE - 1u)) != 0 || ((unsigned int)length & (PAGE - 1u)) != 0)
    {
        return 0;
    }

    const volatile chipsharp_u8 *at = __chipsharp_storage_start + offset;
    for (chipsharp_i32 done = 0; done < length; done += (chipsharp_i32)PAGE)
    {
        erase_page((unsigned int)(at + done));
    }

    for (chipsharp_i32 i = 0; i < length; i++)
    {
        if (at[i] != 0xFFu)
        {
            return 0;
        }
    }

    return 1;
}
