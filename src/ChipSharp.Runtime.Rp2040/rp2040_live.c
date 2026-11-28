// ChipSharp runtime for the Raspberry Pi RP2040: the live loader's hooks (chipsharp_live.h). Freestanding, like
// rp2040_runtime.c.
//
// The store: two slots of SLOT bytes in the board's flash, a region of its own after the firmware (the section
// .chipsharp_live, which the linker script puts last in flash and leaves out of the .uf2: flashing the firmware does
// not write it), 4 KB aligned as the flash erases. The VM reads the program where it is, through XIP.
//
// Writing the flash: with the boot ROM's functions (datasheet 2.8.3.1.3, "Flash Access"; found through its table with
// rom_table_lookup, 2.8.3): connect_internal_flash ('I','F'), flash_exit_xip ('E','X'), flash_range_erase ('R','E': 4 KB
// sectors, with the 64 KB block erase command pico-sdk gives it, 0xD8, where a whole block is erased), flash_range_program
// ('R','P': 256-byte pages), flash_flush_cache ('F','C'); then XIP goes back to what boot2 set up (its fast mode) by running
// a copy of boot2 in RAM, as pico-sdk's hardware_flash does (flash_enable_xip_via_boot2). While XIP is off no code or
// data in flash can be read: so that part runs from RAM (flash_op, in .data, which the start-up copies there), with the
// ROM's functions looked up before, the bytes to program in RAM, and interrupts off.
//
// The console's input: UART0's receive buffer (rp2040_uart.c, chipsharp_console_receive), GPIO 1 at 115200 baud.

#include "chipsharp_live.h"

#define SLOT (64u * 1024u)
#define SECTOR 4096u
#define PAGE 256u
#define CHUNK 256u

#define XIP_BASE 0x10000000u

// The boot ROM's table of functions and its lookup function, at fixed addresses (datasheet 2.8.3: 16-bit pointers).
#define ROM_FUNCTION_TABLE 0x14u
#define ROM_TABLE_LOOKUP 0x18u
#define ROM_CODE(a, b) ((unsigned int)(a) | ((unsigned int)(b) << 8))

#define BLOCK_SIZE (1u << 16)
#define BLOCK_ERASE 0xd8u

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// In rp2040_uart.c: the next byte of UART0's input, or -1.
chipsharp_i32 chipsharp_console_receive(void);

const struct chipsharp_live_store chipsharp_live_store = {SLOT, PAGE, PAGE, CHUNK, CHIPSHARP_LIVE_KIND_FLASH};

chipsharp_u8 chipsharp_live_hold[PAGE] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_unit[PAGE] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_frame[CHUNK + 4];

// The slots, in flash: never written by the program's stores, only through the ROM.
__attribute__((section(".chipsharp_live"), aligned(SECTOR))) static chipsharp_u8 store[2u * SLOT];

typedef void (*rom_void)(void);
typedef void (*rom_erase)(unsigned int offset, unsigned int count, unsigned int block_size, unsigned char block_command);
typedef void (*rom_program)(unsigned int offset, const unsigned char *data, unsigned int count);
typedef void *(*rom_lookup)(const unsigned short *table, unsigned int code);

// The ROM's functions, looked up once; in RAM, where flash_op reads them with XIP off.
static struct
{
    rom_void connect;
    rom_void exit_xip;
    rom_erase erase;
    rom_program program;
    rom_void flush;
} rom;

// boot2, copied from the start of flash: run from here, it puts XIP back as it was.
static unsigned int boot2[PAGE / 4];

static void *rom_function(unsigned int code)
{
    rom_lookup lookup = (rom_lookup)(unsigned int)*(const volatile unsigned short *)ROM_TABLE_LOOKUP;
    return lookup((const unsigned short *)(unsigned int)*(const volatile unsigned short *)ROM_FUNCTION_TABLE, code);
}

// Erases count bytes (data 0) or programs them from data, at offset in the flash. Runs from RAM, as does all it calls.
__attribute__((noinline, section(".data.chipsharp_live_flash"))) static void flash_op(unsigned int offset,
    const unsigned char *data, unsigned int count)
{
    rom.connect();
    rom.exit_xip();
    if (data == 0)
    {
        rom.erase(offset, count, BLOCK_SIZE, BLOCK_ERASE);
    }
    else
    {
        rom.program(offset, data, count);
    }

    rom.flush();
    ((rom_void)((unsigned int)boot2 + 1u))();
}

// flash_op, with the ROM's functions found and boot2 copied the first time, and interrupts off.
static void flash(unsigned int address, const unsigned char *data, unsigned int count)
{
    if (rom.connect == 0)
    {
        const unsigned int *from = (const unsigned int *)XIP_BASE;
        for (unsigned int i = 0; i < PAGE / 4; i++)
        {
            boot2[i] = from[i];
        }

        rom.connect = (rom_void)rom_function(ROM_CODE('I', 'F'));
        rom.exit_xip = (rom_void)rom_function(ROM_CODE('E', 'X'));
        rom.erase = (rom_erase)rom_function(ROM_CODE('R', 'E'));
        rom.program = (rom_program)rom_function(ROM_CODE('R', 'P'));
        rom.flush = (rom_void)rom_function(ROM_CODE('F', 'C'));
    }

    // called through a pointer: flash_op is in RAM, beyond a BL's reach from flash
    void (*volatile op)(unsigned int, const unsigned char *, unsigned int) = flash_op;
    unsigned int primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    op(address - XIP_BASE, data, count);
    __asm__ volatile("msr primask, %0" ::"r"(primask) : "memory");
}

static unsigned int slot_address(chipsharp_u8 slot)
{
    return (unsigned int)store + (unsigned int)slot * SLOT;
}

chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot)
{
    flash(slot_address(slot), 0, SECTOR);
    return 0;
}

chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes)
{
    unsigned int address = slot_address(slot) + offset;
    if (offset != 0 && offset % SECTOR == 0)
    {
        flash(address, 0, SECTOR);
    }

    flash(address, bytes, PAGE);
    // read back: a page that did not take its bytes (a worn or protected flash) is the store's failure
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
