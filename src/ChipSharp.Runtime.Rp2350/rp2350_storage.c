// ChipSharp runtime for the Raspberry Pi RP2350: the storage area (ChipSharp.Hardware.Storage). rp2040_storage.c with the
// RP2350's bootrom; only a program that uses Storage is built with this file (Rp2350Runtime's IStorageRuntime).
//
// The area: the board's flash after the program, from the first 4 KB sector the image leaves free to the end of the
// flash (the linker script's __chipsharp_storage_start and _end: the board's "memory.flash.size", 4 MB on the
// RP2350-Zero). The flash is read where it is, through XIP (memory-mapped at 0x10000000).
//
// Writing it (datasheet 5.4.8, the bootrom's flash functions, and 5.4.8.9's call sequence): the functions are found with
// rom_table_lookup (the 16-bit pointer at 0x16) for Secure Arm code (RT_FLAG_FUNC_ARM_SEC, 0x0004: the core runs Secure,
// rp2350_runtime.c): connect_internal_flash ('I','F'), flash_exit_xip ('E','X'), flash_range_erase ('R','E': a 4 KB
// sector at a time here), flash_range_program ('R','P': a 256-byte page), flash_flush_cache ('F','C'); then the XIP setup
// function the bootrom saved in the first 256 bytes of boot RAM (5.2.7: it restores the read mode and clock divisor the
// bootrom found, the mode the program runs in), copied to SRAM and run there, as boot RAM is never executable. While
// the QMI is in direct mode an XIP access is a bus fault: so that part runs from RAM (flash_op, in .data, which the
// start-up copies there), with the functions looked up before, the bytes to program in RAM (page: the program's bytes
// may be constants in flash), and interrupts off (PRIMASK: every handler is in flash). ChipSharp never starts core 1.
// No PSRAM is on CS1 on the RP2350-Zero. On a board whose heap is in a PSRAM there (the Pico Plus 2), a program with a
// heap has rp2350_psram.h, and flash_op then cleans the XIP cache before the bootrom's functions (whose flush would drop
// the PSRAM's writes the cache holds) and keeps the QMI's window 1 (which flash_exit_xip sets to a 03h read): see that
// header, and pico-sdk's flash_rp2350_save_qmi_cs1. Every other program is built as before.
//
// Write checks first that every byte it writes reads 0xFF, programs whole pages padded with 0xFF (which leaves the
// other bytes as they are), and reads them all back; Erase erases one sector at a time and reads it back.
//
// How long: interrupts are off for each sector's erase and each page's program, as on the RP2040 (a W25Q-class flash:
// 45 ms typical and 400 ms at most for a sector, 0.4 ms and 3 ms for a page; the RP2350-Zero's P25Q32SH by its own
// datasheet), and on between them.
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   4096
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        from XIP
//   ChipSharp_Runtime_StorageWrite       page by page through the bootrom, then read back
//   ChipSharp_Runtime_StorageErase       sector by sector through the bootrom, then read back

#include "rp2350_chip.h"

#if __has_include("rp2350_psram.h")
// the heap in the board's PSRAM on the QMI's CS1, in a program with a heap: the build's marker (Rp2350Runtime adds the
// header to such a program alone)
#include "rp2350_psram.h"
#define RP2350_STORAGE_PSRAM 1
#endif

#define XIP_BASE 0x10000000u
#define SECTOR 4096u
#define PAGE 256u

// The bootrom's lookup function (5.4.1: a 16-bit pointer at 0x16) and the flag of functions for Secure Arm code.
#define ROM_TABLE_LOOKUP 0x16u
#define RT_FLAG_FUNC_ARM_SEC 0x0004u
#define ROM_CODE(a, b) ((u32)(a) | ((u32)(b) << 8))

// Boot RAM, where the bootrom saved the XIP setup function (its first 256 bytes: 5.2.7).
#define BOOTRAM_BASE 0x400e0000u
#define XIP_SETUP_SIZE 256u

// flash_range_erase's block: none fits in one sector, so the bootrom erases with the 4 KB sector command
#define BLOCK_SIZE (1u << 16)
#define BLOCK_ERASE 0xd8u

// The area, from the linker script (only a program that refers to them has them).
extern chipsharp_u8 __chipsharp_storage_start[];
extern chipsharp_u8 __chipsharp_storage_end[];

typedef void (*rom_void)(void);
typedef void (*rom_erase)(u32 offset, u32 count, u32 block_size, unsigned char block_command);
typedef void (*rom_program)(u32 offset, const unsigned char *data, u32 count);
typedef void *(*rom_lookup)(u32 code, u32 mask);

// The bootrom's functions, looked up once; in RAM, where flash_op reads them with XIP off.
static struct
{
    rom_void connect;
    rom_void exit_xip;
    rom_erase erase;
    rom_program program;
    rom_void flush;
} rom;

// The XIP setup function, copied from boot RAM: run from here, it puts XIP back as it was.
static u32 xip_setup[XIP_SETUP_SIZE / 4];

// The page being programmed, in RAM.
static chipsharp_u8 page[PAGE] __attribute__((aligned(4)));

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

static void *rom_function(u32 code)
{
    rom_lookup lookup = (rom_lookup)(u32)*(const volatile unsigned short *)ROM_TABLE_LOOKUP;
    return lookup(code, RT_FLAG_FUNC_ARM_SEC);
}

// Erases count bytes (data 0) or programs them from data, at offset in the flash. Runs from RAM, as does all it calls.
__attribute__((noinline, section(".data.chipsharp_storage_flash"))) static void flash_op(u32 offset,
    const unsigned char *data, u32 count)
{
#if defined(RP2350_STORAGE_PSRAM)
    rp2350_psram_window window;
    rp2350_psram_before_flash(&window); // the PSRAM's writes out of the cache, window 1 kept
#endif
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
    ((rom_void)((u32)xip_setup + 1u))();
#if defined(RP2350_STORAGE_PSRAM)
    rp2350_psram_after_flash(&window); // window 1 as it was: the PSRAM, still in QPI, reads and writes as before
#endif
}

// flash_op at an address in XIP's window, with the bootrom's functions found and the XIP setup function copied the
// first time, and interrupts off.
static void flash(u32 address, const unsigned char *data, u32 count)
{
    if (rom.connect == 0)
    {
        const volatile u32 *from = (const volatile u32 *)BOOTRAM_BASE;
        for (u32 i = 0; i < XIP_SETUP_SIZE / 4; i++)
        {
            xip_setup[i] = from[i];
        }

        rom.connect = (rom_void)rom_function(ROM_CODE('I', 'F'));
        rom.exit_xip = (rom_void)rom_function(ROM_CODE('E', 'X'));
        rom.erase = (rom_erase)rom_function(ROM_CODE('R', 'E'));
        rom.program = (rom_program)rom_function(ROM_CODE('R', 'P'));
        rom.flush = (rom_void)rom_function(ROM_CODE('F', 'C'));
    }

    // called through a pointer: flash_op is in RAM, beyond a BL's reach from flash
    void (*volatile op)(u32, const unsigned char *, u32) = flash_op;
    u32 primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    op(address - XIP_BASE, data, count);
    __asm__ volatile("dsb\n\tisb\n\tmsr primask, %0" ::"r"(primask) : "memory");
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

    u32 address = (u32)to;
    u32 done = 0;
    while (done < (u32)count)
    {
        u32 start = address & ~(PAGE - 1u);
        u32 skip = address - start;
        u32 take = PAGE - skip < (u32)count - done ? PAGE - skip : (u32)count - done;
        for (u32 i = 0; i < PAGE; i++)
        {
            page[i] = 0xFFu;
        }

        for (u32 i = 0; i < take; i++)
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
    if (!inside(offset, length) || ((u32)offset & (SECTOR - 1u)) != 0 || ((u32)length & (SECTOR - 1u)) != 0)
    {
        return 0;
    }

    const volatile chipsharp_u8 *at = __chipsharp_storage_start + offset;
    for (chipsharp_i32 done = 0; done < length; done += (chipsharp_i32)SECTOR)
    {
        flash((u32)(at + done), 0, SECTOR);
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
