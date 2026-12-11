// ChipSharp runtime for the Espressif ESP8266: the storage area (ChipSharp.Hardware.Storage) in the module's SPI flash. Only
// a program that uses Storage is built with it (Esp8266Runtime.Storage).
//
// The area: the flash after the program's code, from the first 4 KB sector after it to the end of the flash. The image
// is in the flash from offset 0: the part the ROM loads into IRAM and DRAM, then at 0x10000 the code that runs from the
// flash through the cache. The linker script gives the sector after that code (__chipsharp_storage_start, an address in
// the cache's map of the flash, which starts at 0x40200000 with flash offset 0). The end is the flash size in the image's
// header at offset 0 (byte 3's high nibble, esptool's FLASH_SIZES for the ESP8266: 0 512 KB, 1 256 KB, 2 1 MB, 3 and 5
// 2 MB, 4 and 6 4 MB, 8 8 MB, 9 16 MB; the board's "esp8266.flashSize"), as esp-open-rtos's start-up reads it, when the
// header there is the program's (its entry is chipsharp_reset). The cache maps the first megabyte only: the ROM's
// functions reach the whole flash. An image found nowhere (a debugger loaded the program) leaves no area: Size 0.
//
// The ROM's functions (the NONOS SDK's ld/eagle.rom.addr.v6.ld; read in the ROM's code, see below): SPIRead (0x40004b1c),
// SPIWrite (0x40004a4c), SPIEraseSector (0x40004a00), SPI_read_status (0x400043c8), SPIUnlock (0x40004878), and the
// cache's Cache_Read_Disable (0x400047f0) and Cache_Read_Enable (0x40004678). What the ROM's code does:
//   - SPIRead(address, words, length), SPIWrite(address, words, length) and SPIEraseSector(sector) load a pointer from
//     0x3fffc714 (the SDK's "flashchip") and take the flash chip's sizes from the struct it points to (esp_rom_spiflash_chip_t:
//     device_id, chip_size, block_size, sector_size, page_size, status_mask): each refuses an address past chip_size, and
//     SPIEraseSector a sector past chip_size / sector_size; SPIWrite programs 32 bytes per page program command, a word
//     multiple, after a write enable; each waits until the flash is idle again (its status register's WIP bit, read through
//     status_mask). They return 0 for OK. Words are read and written whole: a 4-byte aligned buffer, in RAM.
//   - They drive SPI0, the controller the cache reads the flash through (0x60000200), so the cache is off meanwhile, as the
//     SDKs have it (Cache_Read_Disable before, Cache_Read_Enable after); and with the cache off nothing in the flash can run:
//     the code that calls them is in IRAM (.iram.text, the target's "link.ramCode") and the interrupts are masked
//     (PS.INTLEVEL 1: every interrupt the runtime uses is level 1, and their handlers are in the flash).
//   - The pointer at 0x3fffc714 and the ROM's own struct (after it) are in the ROM's data, 0x3FFFC000-0x3FFFFFFF, which
//     ChipSharp's DRAM takes (the heap's top, or the stack of a program without one). So the runtime keeps its own struct
//     (chip, in its variables) and, with the interrupts masked, keeps the word at 0x3fffc714, points it at chip for the
//     ROM's call, and puts the word back after: the program's bytes there come back as they were, and the ROM's own data is
//     never needed. A call whose stack pointer is just above 0x3fffc714 is refused (the ROM's frames would be on that word):
//     a program without a heap whose stack is 14 KB deep.
//
// Write reads its bytes first (each must be 0xFF), writes through a buffer of words (a write of a few bytes is words of
// 0xFF with those bytes in them: programming 0xFF leaves a NOR flash's bit as it is), and reads them back; Erase erases one
// sector at a time and reads them back. Before the first write or erase, the flash's status register is read, and when its
// protection bits (BP0-BP2, TB, SEC: bits 2-6) are set, the ROM's SPIUnlock writes it 0.
//
// What runs meanwhile: nothing. Each of the ROM's calls holds the interrupts off: a 4 KB sector's erase (45 ms typical for a
// W25Q32-class part, 400 ms at most), 256 bytes written (8 page program commands: about 1 ms), 256 bytes read (a few
// microseconds). An interrupt that comes meanwhile waits; UART0's receive FIFO holds 128 bytes (11 ms at 115200 baud).
//
//   ChipSharp_Runtime_StorageSize        the area's end less its start, once the image is found
//   ChipSharp_Runtime_StorageEraseSize   4096
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        through the ROM, a buffer at a time
//   ChipSharp_Runtime_StorageWrite       checked erased, written a buffer at a time, read back
//   ChipSharp_Runtime_StorageErase       sector by sector, read back

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

#define SECTOR 4096u
#define CHUNK 256u                  // the bytes of the buffer in RAM
#define FLASH_MAP 0x40200000u       // where the cache maps flash offset 0 (esptool's IROM_MAP_START)
#define IMAGE_MAGIC 0xe9u
#define PROTECTION 0x7cu            // the status register's BP0-BP2, TB and SEC

// The ROM (eagle.rom.addr.v6.ld)
#define ROM_SPI_READ 0x40004b1cu
#define ROM_SPI_WRITE 0x40004a4cu
#define ROM_SPI_ERASE_SECTOR 0x40004a00u
#define ROM_SPI_READ_STATUS 0x400043c8u
#define ROM_SPI_UNLOCK 0x40004878u
#define ROM_CACHE_READ_DISABLE 0x400047f0u
#define ROM_CACHE_READ_ENABLE 0x40004678u
#define ROM_FLASHCHIP 0x3fffc714u   // "flashchip": the pointer to the flash chip's struct
#define ROM_STACK 256u              // more than the ROM's deepest frames under these calls (SPIWrite's: 112 bytes)

typedef int (*rom_call)(unsigned int, unsigned int, unsigned int);
typedef void (*rom_cache_disable)(void);
typedef void (*rom_cache_enable)(unsigned int, unsigned int, unsigned int);

// The ROM's flash chip (esp_rom_spiflash_chip_t)
typedef struct
{
    unsigned int device_id;
    unsigned int chip_size;
    unsigned int block_size;
    unsigned int sector_size;
    unsigned int page_size;
    unsigned int status_mask;
} rom_flash_chip;

// The first 4 KB sector after the program's code, in the cache's map (the linker script, for a program that uses Storage).
extern char __chipsharp_storage_start[];

// The program's entry, which the ROM jumped to: the image's header names it.
void chipsharp_reset(void);

static rom_flash_chip chip;
static unsigned int buffer[CHUNK / 4];
static unsigned int status;
static unsigned int area_start;
static unsigned int area_end;
static unsigned char looked;
static unsigned char unlocked;

// One of the ROM's flash functions, called with a, b and c, with the interrupts masked, the cache off and the ROM's
// flashchip pointing at chip; its result. In IRAM, as everything it runs while the cache is off: the ROM's code, this,
// its literals; it reads and writes DRAM only.
__attribute__((section(".iram.text.chipsharp_esp8266_flash"), noinline))
static int flash(unsigned int function, unsigned int a, unsigned int b, unsigned int c)
{
    unsigned int sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp));
    if (sp > ROM_FLASHCHIP && sp - ROM_FLASHCHIP <= ROM_STACK)
    {
        return 1;
    }

    unsigned int ps;
    __asm__ volatile("rsil %0, 1" : "=r"(ps) : : "memory");
    volatile unsigned int *flashchip = (volatile unsigned int *)ROM_FLASHCHIP;
    unsigned int kept = *flashchip;
    *flashchip = (unsigned int)&chip;
    ((rom_cache_disable)ROM_CACHE_READ_DISABLE)();
    int result = ((rom_call)function)(a, b, c);
    ((rom_cache_enable)ROM_CACHE_READ_ENABLE)(0, 0, 1);
    *flashchip = kept;
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
    return result;
}

// count bytes (a multiple of 4, at most CHUNK) of the flash at address (4-byte aligned) into buffer; true when the ROM
// read them.
static int read_buffer(unsigned int address, unsigned int count)
{
    return flash(ROM_SPI_READ, address, (unsigned int)buffer, count) == 0;
}

// The flash's size from the header's code; 0 for a code esptool does not write.
static unsigned int flash_size(unsigned int code)
{
    switch (code)
    {
        case 0: return 0x80000u;
        case 1: return 0x40000u;
        case 2: return 0x100000u;
        case 3: case 5: return 0x200000u;
        case 4: case 6: return 0x400000u;
        case 8: return 0x800000u;
        case 9: return 0x1000000u;
        default: return 0;
    }
}

// The area, found the first time: the header at offset 0 read (the ROM told a sector's size first, room for it), the
// ROM then told the flash's size.
static void find_area(void)
{
    if (looked)
    {
        return;
    }

    looked = 1;
    chip.chip_size = SECTOR;
    chip.block_size = 0x10000u;
    chip.sector_size = SECTOR;
    chip.page_size = 256u;
    chip.status_mask = 0xffffu;
    if (!read_buffer(0, 8) || (buffer[0] & 0xffu) != IMAGE_MAGIC || buffer[1] != (unsigned int)chipsharp_reset)
    {
        return;
    }

    unsigned int size = flash_size(buffer[0] >> 28);
    unsigned int start = (unsigned int)__chipsharp_storage_start - FLASH_MAP;
    if (size == 0)
    {
        return;
    }

    chip.chip_size = size;
    area_start = start;
    area_end = size > start ? size : start;
}

// True when count bytes from offset are inside the area (ChipSharp.Library checked it already: this keeps a mistaken
// call from writing anywhere else).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    find_area();
    unsigned int size = area_end - area_start;
    return offset >= 0 && count >= 0 && (unsigned int)offset <= size && (unsigned int)count <= size - (unsigned int)offset;
}

// The flash from address on, count bytes, a piece at a time: each piece read into buffer (whole words around it), then
// check(piece's first byte in buffer, its length, its offset from address) says whether to go on.
static int each_piece(unsigned int address, unsigned int count, int (*check)(const unsigned char *, unsigned int,
    unsigned int, const void *), const void *context)
{
    unsigned int done = 0;
    while (done < count)
    {
        unsigned int at = address + done;
        unsigned int start = at & ~3u;
        unsigned int skip = at - start;
        unsigned int take = CHUNK - skip < count - done ? CHUNK - skip : count - done;
        if (!read_buffer(start, (skip + take + 3u) & ~3u) || !check((const unsigned char *)buffer + skip, take, done, context))
        {
            return 0;
        }

        done += take;
    }

    return 1;
}

static int copy_out(const unsigned char *bytes, unsigned int count, unsigned int done, const void *context)
{
    unsigned char *to = (unsigned char *)context + done;
    for (unsigned int i = 0; i < count; i++)
    {
        to[i] = bytes[i];
    }

    return 1;
}

static int all_erased(const unsigned char *bytes, unsigned int count, unsigned int done, const void *context)
{
    (void)done;
    (void)context;
    for (unsigned int i = 0; i < count; i++)
    {
        if (bytes[i] != 0xffu)
        {
            return 0;
        }
    }

    return 1;
}

static int same_as(const unsigned char *bytes, unsigned int count, unsigned int done, const void *context)
{
    const unsigned char *data = (const unsigned char *)context + done;
    for (unsigned int i = 0; i < count; i++)
    {
        if (bytes[i] != data[i])
        {
            return 0;
        }
    }

    return 1;
}

// The flash's write protection off, the first time, when its status register has any on.
static void unlock(void)
{
    if (!unlocked)
    {
        unlocked = 1;
        if (flash(ROM_SPI_READ_STATUS, (unsigned int)&chip, (unsigned int)&status, 0) == 0 && (status & PROTECTION) != 0)
        {
            flash(ROM_SPI_UNLOCK, 0, 0, 0);
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    find_area();
    return (chipsharp_i32)(area_end - area_start);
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
    return inside(offset, count) && each_piece(area_start + (unsigned int)offset, (unsigned int)count, copy_out, data);
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count))
    {
        return 0;
    }

    unsigned int address = area_start + (unsigned int)offset;
    if (!each_piece(address, (unsigned int)count, all_erased, 0))
    {
        return 0;
    }

    unlock();
    unsigned int done = 0;
    while (done < (unsigned int)count)
    {
        unsigned int at = address + done;
        unsigned int start = at & ~3u;
        unsigned int skip = at - start;
        unsigned int take = CHUNK - skip < (unsigned int)count - done ? CHUNK - skip : (unsigned int)count - done;
        unsigned int length = (skip + take + 3u) & ~3u; // whole words
        unsigned char *bytes = (unsigned char *)buffer;
        for (unsigned int i = 0; i < length; i++)
        {
            bytes[i] = 0xffu;
        }

        for (unsigned int i = 0; i < take; i++)
        {
            bytes[skip + i] = data[done + i];
        }

        if (flash(ROM_SPI_WRITE, start, (unsigned int)buffer, length) != 0)
        {
            return 0;
        }

        done += take;
    }

    // read back: bytes the flash did not take (a worn or protected flash) are the write's failure
    return each_piece(address, (unsigned int)count, same_as, data);
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!inside(offset, length) || ((unsigned int)offset & (SECTOR - 1u)) != 0 || ((unsigned int)length & (SECTOR - 1u)) != 0)
    {
        return 0;
    }

    unlock();
    unsigned int address = area_start + (unsigned int)offset;
    for (unsigned int done = 0; done < (unsigned int)length; done += SECTOR)
    {
        if (flash(ROM_SPI_ERASE_SECTOR, (address + done) / SECTOR, 0, 0) != 0)
        {
            return 0;
        }
    }

    return each_piece(address, (unsigned int)length, all_erased, 0);
}
