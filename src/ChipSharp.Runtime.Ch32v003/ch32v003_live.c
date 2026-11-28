// ChipSharp runtime for the WCH CH32V003: the live loader's hooks (chipsharp_live.h). Freestanding, like
// ch32v003_runtime.c.
//
// The store: two slots of SLOT bytes in the chip's 16 KB of flash, a region of its own after the firmware (the section
// .chipsharp_live, which the linker script puts last in flash and leaves out of the image), on 64-byte pages: the flash's
// fast erase and fast programming work a page at a time (CH32V003 Reference Manual, 16 "Flash memory and user option
// bytes": FTER, FTPG, the page's buffer, BUFRST and BUFLOAD), after KEYR's keys and MODEKEYR's unlock them, as
// ch32v003fun's examples/flashtest writes it. The core waits while the flash is busy (BSY); the code runs from flash,
// whose reads stall until then. The VM reads the program where it is.
//
// The console's input: USART1's receive buffer (ch32v003_usart.c, chipsharp_console_receive), PD6 at the console's speed.

#include "chipsharp_live.h"

// 1 KB a slot: the store takes 2 KB of the chip's 16 KB, the loader itself 5 KB more
#define SLOT 1024u
#define PAGE 64u
#define CHUNK 64u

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
#define CTLR_STRT (1u << 6)
#define CTLR_LOCK (1u << 7)
#define CTLR_FLOCK (1u << 15)
#define CTLR_PAGE_PG (1u << 16)
#define CTLR_PAGE_ER (1u << 17)
#define CTLR_BUF_LOAD (1u << 18)
#define CTLR_BUF_RST (1u << 19)

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// In ch32v003_usart.c: the next byte of USART1's input, or -1.
chipsharp_i32 chipsharp_console_receive(void);

const struct chipsharp_live_store chipsharp_live_store = {SLOT, PAGE, PAGE, CHUNK, CHIPSHARP_LIVE_KIND_FLASH};

chipsharp_u8 chipsharp_live_hold[PAGE] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_unit[PAGE] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_frame[CHUNK + 4];

// The slots, in flash: written only through the flash controller.
__attribute__((section(".chipsharp_live"), aligned(PAGE))) static chipsharp_u8 store[2u * SLOT];

static void wait_flash(void)
{
    while (REG(FLASH_STATR) & STATR_BSY)
    {
    }
}

// The keys: CTLR, then fast programming, unlocked.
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

// Locks the flash again, and says whether the operation was refused (WRPRTERR); EOP and WRPRTERR cleared.
static chipsharp_u8 finish(void)
{
    chipsharp_u8 refused = (REG(FLASH_STATR) & STATR_WRPRTERR) != 0;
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
}

static chipsharp_u8 program_page(unsigned int address, const chipsharp_u8 *bytes)
{
    volatile unsigned int *to = (volatile unsigned int *)address;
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
    return finish();
}

static unsigned int slot_address(chipsharp_u8 slot)
{
    return (unsigned int)store + (unsigned int)slot * SLOT;
}

chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot)
{
    erase_page(slot_address(slot));
    return finish();
}

chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes)
{
    unsigned int address = slot_address(slot) + offset;
    // every page but the slot's first (clear erased it) is erased just before it is programmed
    if (offset != 0)
    {
        erase_page(address);
        if (finish())
        {
            return 1;
        }
    }

    unlock();
    if (program_page(address, bytes))
    {
        return 1;
    }

    const chipsharp_u8 *written = (const chipsharp_u8 *)address;
    for (unsigned int i = 0; i < PAGE; i++)
    {
        if (written[i] != bytes[i])
        {
            return 1;
        }
    }

    return 0;
}

void chipsharp_live_store_read(chipsharp_u8 slot, chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count)
{
    const chipsharp_u8 *from = (const chipsharp_u8 *)(slot_address(slot) + offset);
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
