// ChipSharp runtime for the Raspberry Pi RP2040: the storage area (ChipSharp.Hardware.Storage). Freestanding, like
// rp2040_runtime.c; only a program that uses Storage is built with this file (Rp2040Runtime's IStorageRuntime).
//
// The area: the board's flash after the program, from the first 4 KB sector the image leaves free to the end of the
// flash (the linker script's __chipsharp_storage_start and _end: the board's "memory.flash.size", 2 MB on a Pico). The
// flash is read where it is, through XIP (memory-mapped at 0x10000000).
//
// Writing it: with the boot ROM's functions, as the live loader does (rp2040_live.c; datasheet 2.8.3.1.3, "Flash
// Access"; found through its table with rom_table_lookup, 2.8.3): connect_internal_flash ('I','F'), flash_exit_xip
// ('E','X'), flash_range_erase ('R','E': a 4 KB sector at a time here, the 0x20 command), flash_range_program ('R','P':
// a 256-byte page), flash_flush_cache ('F','C'); then XIP goes back to what boot2 set up (its fast mode) by running a
// copy of boot2 in RAM, as pico-sdk's hardware_flash does (flash_enable_xip_via_boot2). While XIP is off no code or
// data in flash can be read: so that part runs from RAM (flash_op, in .data, which the start-up copies there), with the
// ROM's functions looked up before, the bytes to program in RAM (page, which the program's bytes are copied into: they
// may be constants in flash), and interrupts off (PRIMASK: every handler is in flash). ChipSharp never starts core 1,
// which stays in the boot ROM's wait loop and reads no flash.
//
// The flash programs whole 256-byte pages and only clears bits, so a write of a few bytes is a page of 0xFF with those
// bytes in it: the other bytes stay as they are. Write checks first that every byte it writes reads 0xFF, and reads them
// all back after; Erase erases one sector at a time and reads it back.
//
// How long: interrupts are off for each sector's erase (the Pico's W25Q16JV: 45 ms typical, 400 ms at most) and each
// page's program (0.4 ms typical, 3 ms at most), and on between them. A timer event or a UART byte that comes meanwhile
// waits (UART0's FIFO holds 32 bytes, 2.8 ms at 115200 baud: more are lost); the USB console's host is told to wait.
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   4096
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        from XIP
//   ChipSharp_Runtime_StorageWrite       page by page through the ROM, then read back
//   ChipSharp_Runtime_StorageErase       sector by sector through the ROM, then read back

#include "chipsharp_hardware.h"

#define XIP_BASE 0x10000000u
#define SECTOR 4096u
#define PAGE 256u

// The boot ROM's table of functions and its lookup function, at fixed addresses (datasheet 2.8.3: 16-bit pointers).
#define ROM_FUNCTION_TABLE 0x14u
#define ROM_TABLE_LOOKUP 0x18u
#define ROM_CODE(a, b) ((unsigned int)(a) | ((unsigned int)(b) << 8))

// flash_range_erase's block: none fits in one sector, so the ROM erases with the 4 KB sector command
#define BLOCK_SIZE (1u << 16)
#define BLOCK_ERASE 0xd8u

// The area, from the linker script (only a program that refers to them has them).
extern chipsharp_u8 __chipsharp_storage_start[];
extern chipsharp_u8 __chipsharp_storage_end[];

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

// The page being programmed, in RAM.
static chipsharp_u8 page[PAGE] __attribute__((aligned(4)));

static unsigned int area_size(void)
{
    return (unsigned int)(__chipsharp_storage_end - __chipsharp_storage_start);
}

// True when count bytes from offset are inside the area (ChipSharp.Library checked it already: this keeps a mistaken
// call from writing anywhere else).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && (unsigned int)offset <= area_size()
        && (unsigned int)count <= area_size() - (unsigned int)offset;
}

static void *rom_function(unsigned int code)
{
    rom_lookup lookup = (rom_lookup)(unsigned int)*(const volatile unsigned short *)ROM_TABLE_LOOKUP;
    return lookup((const unsigned short *)(unsigned int)*(const volatile unsigned short *)ROM_FUNCTION_TABLE, code);
}

// Erases count bytes (data 0) or programs them from data, at offset in the flash. Runs from RAM, as does all it calls.
__attribute__((noinline, section(".data.chipsharp_storage_flash"))) static void flash_op(unsigned int offset,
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

// flash_op at an address in XIP's window, with the ROM's functions found and boot2 copied the first time, and
// interrupts off.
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

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    return (chipsharp_i32)area_size();
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void)
{
    return (chipsharp_i32)SECTOR;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void)
{
    return 1;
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
    if (!inside(offset, count))
    {
        return 0;
    }

    // erased first: a byte that is not 0xFF would take only the bits the new value clears
    const volatile chipsharp_u8 *to = __chipsharp_storage_start + offset;
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (to[i] != 0xFFu)
        {
            return 0;
        }
    }

    unsigned int address = (unsigned int)to;
    unsigned int done = 0;
    while (done < (unsigned int)count)
    {
        unsigned int start = address & ~(PAGE - 1u);
        unsigned int skip = address - start;
        unsigned int take = PAGE - skip < (unsigned int)count - done ? PAGE - skip : (unsigned int)count - done;
        for (unsigned int i = 0; i < PAGE; i++)
        {
            page[i] = 0xFFu;
        }

        for (unsigned int i = 0; i < take; i++)
        {
            page[skip + i] = data[done + i];
        }

        flash(start, page, PAGE);
        address += take;
        done += take;
    }

    // read back: a page that did not take its bytes (a worn or protected flash) is the write's failure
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
    if (!inside(offset, length) || ((unsigned int)offset & (SECTOR - 1u)) != 0 || ((unsigned int)length & (SECTOR - 1u)) != 0)
    {
        return 0;
    }

    const volatile chipsharp_u8 *at = __chipsharp_storage_start + offset;
    for (chipsharp_i32 done = 0; done < length; done += (chipsharp_i32)SECTOR)
    {
        flash((unsigned int)(at + done), 0, SECTOR);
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
