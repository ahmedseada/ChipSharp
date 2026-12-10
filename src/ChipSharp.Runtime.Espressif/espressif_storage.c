// ChipSharp runtime for Espressif's chips: the storage area (ChipSharp.Hardware.Storage) in the module's SPI flash, for
// the ESP32-C3, C5, C6, S3 and the ESP32. Freestanding, like espressif_runtime.c, and on its own: it needs nothing of the
// shared layer's but the ROM header beside it (espressif_storage_rom.h, which the chip's runtime writes:
// EspressifRuntime.Storage), so the ESP32's runtime, which is not on the layer, has it too. Only a program that uses
// Storage is built with it.
//
// The area: the flash after the program's own image, from its first free 4 KB sector to the end of the flash. These chips
// map no flash for ChipSharp (the ROM loaded the whole image into SRAM), so the runtime finds the image in the flash
// itself: at the ROM's boot offset (ESP_IMAGE_ROM_OFFSET: 0x0, the C5's 0x2000), where chipsharp flash writes the
// ROM-direct image, or else at 0x10000, where ESP-IDF's bootloader starts an app (Wokwi, a board with its factory
// bootloader). The image there is the program's when its header's entry is chipsharp_reset. Its end is esptool's: the
// 24-byte header, each segment's 8-byte header and bytes, a checksum byte at the end of a 16-byte block, and the image's
// SHA-256 (32 bytes) when the header says it is appended. The flash's size is the header's too (byte 3's high nibble: 1
// MB times 2 to its power, the board's "esp.flashSize"), and the ROM's flash functions are told it first
// (rom_spiflash_legacy_data's chip_size, as ESP-IDF's bootloader_flash_update_size does), as they refuse an address past
// the size they have. An image found nowhere (the program was loaded otherwise, by a debugger) leaves no area: Size 0.
//
// The ROM's reads are set to the plain 03h read first (esp_rom_spiflash_config_readmode, as ESP-IDF's start-up of an app
// the ROM loaded into RAM sets the mode, bootloader_flash_hardware_init): one data line and no dummy cycles, which
// every flash takes at the ROM's clock, whatever mode the ROM booted in. Nothing else reads the flash (nothing is
// mapped), so the mode slows nothing but Storage's reads. (In the ROM's DIO mode, Espressif's QEMU gives the ESP32-C6's
// reads one byte late.) The ESP32's ROM has no such function (ESP-IDF replaces it): its reads stay as the ROM left them,
// and so does its write protection, as ESP-IDF replaces its SPIUnlock too (its status register write does not suit every
// flash): a protected flash shows as a write that does not read back.
//
// The flash is erased, written and read with the ROM's functions (ESP-IDF's esp_rom/<chip>/ld/<chip>.rom.ld;
// esp_rom_spiflash.h says what they take: a sector's number; a 4-byte aligned address, length and buffer; 0 for OK),
// after esp_rom_spiflash_unlock (the status register's write protection off), as the ESP32-C5's live loader
// (esp32c5_live.c) and esptool's flasher stub write flash; the ESP32's pages are written here, through two of its ROM's
// functions, as its SPIWrite would spoil them behind ESP-IDF's bootloader (write_pages below). Every byte goes through
// a buffer of words in SRAM: the ROM takes whole aligned words, and a write of a few bytes is words of 0xFF with those
// bytes in them (programming 0xFF leaves a NOR flash's bit as it is). Write reads its bytes first (each must be 0xFF)
// and reads them back after; Erase erases one sector at a time and reads them back.
//
// What runs meanwhile: the program's code and data are all in SRAM and nothing is mapped from the flash, so the code and
// the interrupts go on while the ROM waits for the flash (a 4 KB sector's erase: 45 ms typical for a W25Q-class part,
// 400 ms at most; a 256-byte page's write 0.4 ms); only the program, which waits in the call, is held up. But on a board
// whose heap is in PSRAM (one of the heap's regions in the data cache's window, ESP_PSRAM_WINDOW: the ESP32-S3 N16R8,
// the ESP32-CAM), the PSRAM and the flash share the SPI lines: around each of the ROM's calls the interrupts are masked (a
// handler could read an object) and the cache is stopped, then started again: the S3's data cache suspended (the ROM's
// Cache_Suspend_DCache, then a wait for it to be idle, as ESP-IDF does; it keeps its lines, dirty ones too), the ESP32's
// PRO CPU cache switched off once idle (DPORT's PRO_CACHE_CTRL, as ESP-IDF's spi_flash_disable_cache does; the APP CPU
// is never started). The ROM only ever gets the buffer here, in SRAM, never the program's bytes, which may be in an object
// in PSRAM. Interrupts are then held off for each sector's erase.
//
//   ChipSharp_Runtime_StorageSize        the area's end less its start, once the image is found
//   ChipSharp_Runtime_StorageEraseSize   4096
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        through the ROM, a buffer at a time
//   ChipSharp_Runtime_StorageWrite       checked erased, written a buffer at a time, read back
//   ChipSharp_Runtime_StorageErase       sector by sector, read back

#include "chipsharp_hardware.h"
#include "espressif_storage_rom.h"

// A program too big for the SRAM runs its code from the flash (chipsharp_code_in_flash.h, which only such a build has):
// the cache is stopped around every one of the ROM's calls, as for a heap in PSRAM (the code and the constants are
// unreadable meanwhile; this file, the runtime's, is in SRAM), and the area starts after the image's flash segments, which
// a ROM-direct image has after its checksum (chipsharp_flash_image_end, found by the start-up).
#if __has_include("chipsharp_code_in_flash.h")
#include "chipsharp_code_in_flash.h"
#define CACHE_IN_USE() (1 || heap_in_psram())
#else
#define CACHE_IN_USE() heap_in_psram()
#endif

#define SECTOR 4096u
#define CHUNK 256u           // the bytes of the buffer in SRAM
#define APP_OFFSET 0x10000u  // where ESP-IDF's bootloader starts an app (its partition table's factory app)
#define IMAGE_MAGIC 0xe9u
#define IMAGE_HEADER 24u     // esp_image_header_t: 8 bytes, then the 16-byte extended header
#define SEGMENT_HEADER 8u    // esp_image_segment_header_t: the load address, the length
#define HASH_BYTES 32u       // the SHA-256 after the checksum, when byte 23 (hash_appended) is 1

// The ROM's functions (esp_rom_spiflash.h).
typedef int (*rom_erase_sector)(unsigned int sector);
typedef int (*rom_write)(unsigned int address, const unsigned int *source, int length);
typedef int (*rom_read)(unsigned int address, unsigned int *destination, int length);
typedef int (*rom_unlock)(void);
typedef int (*rom_config_readmode)(int mode);
#define ROM_ERASE_SECTOR ((rom_erase_sector)ESP_ROM_SPIFLASH_ERASE_SECTOR)
#define ROM_WRITE ((rom_write)ESP_ROM_SPIFLASH_WRITE)
#define ROM_READ ((rom_read)ESP_ROM_SPIFLASH_READ)
#define ROM_UNLOCK ((rom_unlock)ESP_ROM_SPIFLASH_UNLOCK)
#define ROM_CONFIG_READMODE ((rom_config_readmode)ESP_ROM_SPIFLASH_CONFIG_READMODE)
#define SLOW_READ 5          // ESP_ROM_SPIFLASH_SLOWRD_MODE: 03h, one data line, no dummy cycles

// The ROM's flash chip (esp_rom_spiflash_chip_t): device_id, chip_size, block_size, sector_size, page_size,
// status_mask; rom_spiflash_legacy_data (a pointer at ESP_ROM_SPIFLASH_LEGACY_DATA) points to one, first in its struct.
typedef struct
{
    unsigned int device_id;
    unsigned int chip_size;
    unsigned int block_size;
    unsigned int sector_size;
    unsigned int page_size;
    unsigned int status_mask;
} rom_flash_chip;

// The program's entry, which the ROM jumped to: the image's header names it.
void chipsharp_reset(void);

static unsigned int buffer[CHUNK / 4];
static unsigned int area_start;
static unsigned int area_end;
static unsigned char looked;
static unsigned char unlocked;

#if ESP_STORAGE_CACHE
// Where the heap's regions start, from the linker script: the first, and those "link.heap" lists after it (up to eight
// in all); a program without a heap, or with fewer regions, has none of the others (0 here).
extern char __chipsharp_heap_start[] __attribute__((weak));
extern char __chipsharp_heap1_start[] __attribute__((weak));
extern char __chipsharp_heap2_start[] __attribute__((weak));
extern char __chipsharp_heap3_start[] __attribute__((weak));
extern char __chipsharp_heap4_start[] __attribute__((weak));
extern char __chipsharp_heap5_start[] __attribute__((weak));
extern char __chipsharp_heap6_start[] __attribute__((weak));
extern char __chipsharp_heap7_start[] __attribute__((weak));

#define CACHE_STATE (*(volatile unsigned int *)ESP_CACHE_STATE)

static unsigned int quiet_interrupts;
static unsigned int quiet_autoload;
#ifdef ESP_FLASH_SUSPEND_ICACHE
// the S3's instruction cache too, in a build whose code runs from the flash (chipsharp_code_in_flash.h)
static unsigned int quiet_icache;
#endif

#if __has_include("chipsharp_heap_optional.h")
// a PSRAM the board's module may not have (the S3 DevKitC-1's, the ESP32-DevKitC's): in the heap only when it answered
// at the heap's start (the chip's psram file says)
extern volatile unsigned char chipsharp_psram_joined;
#endif

// True when a region of the heap is in PSRAM, behind the cache: the ESP32-CAM's first (then SRAM1), the S3 N16R8's.
static int heap_in_psram(void)
{
#if __has_include("chipsharp_heap_optional.h")
    if (!chipsharp_psram_joined)
    {
        return 0;
    }
#endif

    const char *const starts[] = {__chipsharp_heap_start, __chipsharp_heap1_start, __chipsharp_heap2_start,
        __chipsharp_heap3_start, __chipsharp_heap4_start, __chipsharp_heap5_start, __chipsharp_heap6_start,
        __chipsharp_heap7_start};
    for (unsigned int i = 0; i < sizeof starts / sizeof starts[0]; i++)
    {
        unsigned int start = (unsigned int)starts[i];
        if (start >= ESP_PSRAM_WINDOW && start < ESP_PSRAM_WINDOW_END)
        {
            return 1;
        }
    }

    return 0;
}
#endif

#if ESP_STORAGE_CACHE == 1
// the ESP32-S3: its data cache through the ROM
typedef unsigned int (*rom_suspend_dcache)(void);
typedef void (*rom_resume_dcache)(unsigned int autoload);
#define ROM_SUSPEND_DCACHE ((rom_suspend_dcache)ESP_ROM_SUSPEND_DCACHE)
#define ROM_RESUME_DCACHE ((rom_resume_dcache)ESP_ROM_RESUME_DCACHE)
#elif ESP_STORAGE_CACHE == 2
// the ESP32: its PRO CPU's cache, DPORT_PRO_CACHE_CTRL's PRO_CACHE_ENABLE
#define CACHE_CTRL (*(volatile unsigned int *)ESP_CACHE_CTRL)
#endif

#if ESP_ROM_SPI_WRITE_ENABLE
// The ESP32's writes (write_pages), in place of its ROM's SPIWrite. SPIWrite puts each 32 bytes in SPI1's W0-W7 and
// only then calls SPI_write_enable, whose status reads (the flash's WEL bit, then idle) are user commands that read
// into W0 once the ROM's dummy length for SPI1 is not 0 (g_rom_spiflash_dummy_len_plus[1], which ESP-IDF's bootloader
// sets for a 40 or 80 MHz flash: an app behind it, Wokwi, the factory bootloader): the first word of every 32 bytes
// would be written as the status, 0x00000002. ESP-IDF's own copy (esp_rom_spiflash_program_page_internal) enables the
// write first; so does this: for each piece of at most 32 bytes inside a 256-byte page, SPI_write_enable, the address
// and length, the words, the page program command (SPI_FLASH_PP), then Wait_SPI_Idle; with SPI1 set as SPIWrite sets it
// first (no dummy phase, 24-bit addresses). The ROM's two functions take its flash chip (g_rom_flashchip) and return 0
// for OK.
typedef int (*rom_chip_call)(void *chip);
#define ROM_WRITE_ENABLE ((rom_chip_call)ESP_ROM_SPI_WRITE_ENABLE)
#define ROM_WAIT_IDLE ((rom_chip_call)ESP_ROM_SPI_WAIT_IDLE)
#define SPI1_CMD (*(volatile unsigned int *)0x3FF42000u)
#define SPI1_ADDR (*(volatile unsigned int *)0x3FF42004u)
#define SPI1_USER (*(volatile unsigned int *)0x3FF4201Cu)
#define SPI1_USER1 (*(volatile unsigned int *)0x3FF42020u)
#define SPI1_W ((volatile unsigned int *)0x3FF42080u)
#define SPI_FLASH_PP (1u << 25)
#define SPI_USR_DUMMY (1u << 29)
#define SPI_ADDR_BITS_24 (23u << 26) // USER1's USR_ADDR_BITLEN

static int write_pages(unsigned int address, const unsigned int *source, int length)
{
    void *chip = (void *)ESP_ROM_SPIFLASH_LEGACY_DATA;
    SPI1_USER &= ~SPI_USR_DUMMY;
    SPI1_USER1 = (SPI1_USER1 & 0x03FFFFFFu) | SPI_ADDR_BITS_24;
    unsigned int left = (unsigned int)length;
    while (left > 0)
    {
        unsigned int room = 256u - (address & 255u);
        unsigned int take = left < 32u ? left : 32u;
        take = take < room ? take : room;
        if (ROM_WRITE_ENABLE(chip) != 0)
        {
            return 1;
        }

        SPI1_ADDR = (address & 0xFFFFFFu) | (take << 24);
        for (unsigned int i = 0; i < (take + 3u) / 4u; i++)
        {
            SPI1_W[i] = source[i];
        }

        SPI1_CMD = SPI_FLASH_PP;
        while (SPI1_CMD != 0)
        {
        }

        if (ROM_WAIT_IDLE(chip) != 0)
        {
            return 1;
        }

        address += take;
        source += take / 4u;
        left -= take;
    }

    return 0;
}
#else
#define write_pages ROM_WRITE
#endif

#ifdef ESP_FLASH_CACHE_SUSPEND
// A RISC-V chip's build whose code runs from the flash (chipsharp_code_in_flash.h): around each of the ROM's calls the
// interrupts masked (mstatus' MIE, as the RISC-V runtime masks them) and the cache suspended (the ROM's
// Cache_Suspend_ICache, the C5's Cache_Suspend_Cache: ESP-IDF's cache_ll_l1_suspend_cache), then resumed and MIE back.
static unsigned int flash_mstatus;
static unsigned int flash_autoload;

static void flash_quiet(void)
{
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(flash_mstatus) : : "memory");
    flash_autoload = ((unsigned int (*)(void))ESP_FLASH_CACHE_SUSPEND)();
}

static void flash_loud(void)
{
    ((void (*)(unsigned int))ESP_FLASH_CACHE_RESUME)(flash_autoload);
    __asm__ volatile("csrs mstatus, %0" : : "r"(flash_mstatus & 8u) : "memory");
}
#endif

#ifdef ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS
// The ESP32's ROM reads (and its status reads in write_pages' SPI_write_enable and Wait_SPI_Idle) add the dummy cycles
// of g_rom_spiflash_dummy_len_plus[1] to SPI1's commands: in DIO mode its read has a dummy phase of exactly that many
// clocks (ESP-IDF's copy, esp_rom_spiflash_read_data). They make up for the time the data take through the GPIO matrix
// at SPI1's clock: 0 up to 26 MHz, 1 at 40, 2 at 80 (ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS_*). ESP-IDF's bootloader sets
// them for the header's speed with the APB at 80 MHz (bootloader_flash_dummy_config: 1 for the ESP32's "40m", SPI1 at
// 40 MHz); this runtime then runs the APB at the crystal's 40 MHz (esp32_runtime.c), which halves SPI1's clock (its
// divider counts the APB's cycles: SPI_CLOCK), so a read behind that bootloader would sample one clock late. So before
// each of Storage's calls (quiet) they are set for the clock SPI1 has then: the APB, or the APB over (CLKDIV_PRE + 1) *
// (CLKCNT_N + 1); the ESP32-CAM's PSRAM bring-up runs SPI1 at the APB's 40 MHz. After the ROM's own boot they are 0
// and SPI1 runs at 20 MHz: nothing changes.
static void dummy_for_clock(void)
{
    unsigned int clock = *(volatile unsigned int *)ESP_SPI1_CLOCK;
    unsigned int hz = (clock & 0x80000000u) != 0
        ? ESP_APB_HZ
        : ESP_APB_HZ / (((clock >> 18) & 0x1fffu) + 1u) / (((clock >> 12) & 0x3fu) + 1u);
    ((volatile unsigned char *)ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS)[1] = hz >= 80000000u ? 2u : hz >= 40000000u ? 1u : 0u;
}
#endif

// Before one of the ROM's flash calls: with the heap in PSRAM, the interrupts masked (level 3 and below, as the Xtensa
// runtime masks them) and the cache stopped; on the ESP32, the ROM's dummy cycles for SPI1's clock.
static void quiet(void)
{
#ifdef ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS
    dummy_for_clock();
#endif
#if ESP_STORAGE_CACHE
    if (CACHE_IN_USE())
    {
        __asm__ volatile("rsil %0, 3" : "=r"(quiet_interrupts) : : "memory");
#if ESP_STORAGE_CACHE == 1
        quiet_autoload = ROM_SUSPEND_DCACHE();
#endif
        while ((CACHE_STATE & ESP_CACHE_STATE_MASK) != ESP_CACHE_STATE_IDLE)
        {
        }

#ifdef ESP_FLASH_SUSPEND_ICACHE
        quiet_icache = ((unsigned int (*)(void))ESP_FLASH_SUSPEND_ICACHE)();
        while ((CACHE_STATE & ESP_FLASH_ICACHE_STATE_MASK) != ESP_FLASH_ICACHE_STATE_IDLE)
        {
        }
#endif

#if ESP_STORAGE_CACHE == 2
        CACHE_CTRL &= ~ESP_CACHE_ENABLE;
#endif
    }
#endif
#ifdef ESP_FLASH_CACHE_SUSPEND
    flash_quiet();
#endif
}

// After it: the cache and the interrupts back.
static void loud(void)
{
#if ESP_STORAGE_CACHE
    if (CACHE_IN_USE())
    {
#if ESP_STORAGE_CACHE == 1
#ifdef ESP_FLASH_RESUME_ICACHE
        ((void (*)(unsigned int))ESP_FLASH_RESUME_ICACHE)(quiet_icache);
#endif
        ROM_RESUME_DCACHE(quiet_autoload);
#else
        CACHE_CTRL |= ESP_CACHE_ENABLE;
#endif
        __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(quiet_interrupts) : "memory");
    }
#endif
#ifdef ESP_FLASH_CACHE_RESUME
    flash_loud();
#endif
}

// count bytes (a multiple of 4, at most CHUNK) of the flash at address (4-byte aligned) into buffer; true when the ROM
// read them.
static int read_buffer(unsigned int address, unsigned int count)
{
    quiet();
    int result = ROM_READ(address, buffer, (int)count);
    loud();
    return result == 0;
}

// The program's image at base: the area after it, true when the header there is the program's.
static int find_image(unsigned int base)
{
    if (!read_buffer(base, IMAGE_HEADER))
    {
        return 0;
    }

    unsigned int magic = buffer[0] & 0xffu;
    unsigned int segments = (buffer[0] >> 8) & 0xffu;
    unsigned int size_code = buffer[0] >> 28;
    unsigned int hashed = buffer[5] >> 24;
    if (magic != IMAGE_MAGIC || buffer[1] != (unsigned int)chipsharp_reset || size_code > 7u)
    {
        return 0;
    }

    unsigned int at = base + IMAGE_HEADER;
    for (unsigned int i = 0; i < segments; i++)
    {
        if (!read_buffer(at, SEGMENT_HEADER))
        {
            return 0;
        }

        at += SEGMENT_HEADER + buffer[1];
    }

    // the checksum at the end of a 16-byte block (esptool's align_file_position, then the byte), the hash after it
    unsigned int end = ((at - base + 1u + 15u) & ~15u) + base + (hashed == 1u ? HASH_BYTES : 0u);
#if __has_include("chipsharp_code_in_flash.h")
    // a ROM-direct image's code and constants after its checksum (the start-up found them)
    end = chipsharp_flash_image_end > end ? chipsharp_flash_image_end : end;
#endif
    unsigned int size = 0x100000u << size_code;
#if ESP_ROM_FLASHCHIP_IS_STRUCT
    ((volatile rom_flash_chip *)ESP_ROM_SPIFLASH_LEGACY_DATA)->chip_size = size; // the ESP32's g_rom_flashchip itself
#else
    (*(rom_flash_chip *volatile *)ESP_ROM_SPIFLASH_LEGACY_DATA)->chip_size = size;
#endif
    area_start = (end + SECTOR - 1u) & ~(SECTOR - 1u);
    area_end = size > area_start ? size : area_start;
    return 1;
}

// The area, found the first time; the ROM's reads set to 03h first.
static void find_area(void)
{
    if (!looked)
    {
        looked = 1;
#if ESP_ROM_SPIFLASH_CONFIG_READMODE && !__has_include("chipsharp_code_in_flash.h")
        quiet();
        ROM_CONFIG_READMODE(SLOW_READ);
        loud();
#endif
        if (!find_image(ESP_IMAGE_ROM_OFFSET))
        {
            find_image(APP_OFFSET);
        }
    }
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

static void unlock(void)
{
    if (!unlocked)
    {
#if ESP_ROM_SPIFLASH_UNLOCK
        quiet();
        ROM_UNLOCK();
        loud();
#endif
        unlocked = 1;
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

        quiet();
        int result = write_pages(start, buffer, (int)length);
        loud();
        if (result != 0)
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
        quiet();
        int result = ROM_ERASE_SECTOR((address + done) / SECTOR);
        loud();
        if (result != 0)
        {
            return 0;
        }
    }

    return each_piece(address, (unsigned int)length, all_erased, 0);
}
