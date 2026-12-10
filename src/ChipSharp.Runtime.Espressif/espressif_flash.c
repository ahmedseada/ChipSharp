// ChipSharp runtime for Espressif's RISC-V chips (the ESP32-C3, C5 and C6): a program too big for the SRAM, whose own
// code runs from the flash and whose constants are read from there, through the cache (src/ChipSharp.Abstractions/
// CodeInFlashRuntime.cs). The chip's runtime adds this file, and chipsharp_code_in_flash.h with the chip's cache and MMU
// in it (the ESP_FLASH_ defines below), to such a program's build only; every other program is built without them, its
// code and constants in the SRAM as the ROM loads them.
//
//   esp_flash_start      (chipsharp_chip_init, first) the flash mapped and the cache on before anything of the
//                        program runs
//
// Each chip has one cache for both buses (the C3's "ICache", the C5's and C6's L1 cache) and one MMU of 64 KB pages
// (ESP-IDF's ext_mem_defs.h): the C3's 128 entries map 0x42000000 (instructions) and 0x3c000000 (data) alike, at
// 0x600c5000 (an entry the flash's page number, bit 8 set for one that maps nothing); the C6's 256 and the C5's 512 map
// the one window at 0x42000000 for both, written through SPI0's MMU_ITEM_INDEX and MMU_ITEM_CONTENT (an entry valid with
// bit 9 on the C6, bit 10 on the C5), their page size in MMU_POWER_CTRL (0: 64 KB). So the code and the constants never
// share a page: the constants start in the page after the code's (the linker script, "link.flash.sharedPages"). The
// runtime, every interrupt's entry and handler among it, stays in the SRAM, its variables and constants too; what runs
// while the cache is suspended (Storage's flash calls) is the runtime's alone.
//
// Who maps the flash. The ROM loads only the image's RAM segments (Name.rom.bin at the ROM's boot offset, its header
// counting those alone: espressif_flash_image.h): then this file maps the code and the constants, as ESP-IDF's
// second-stage bootloader maps an app's (bootloader_init.c bootloader_init_ext_mem: the page size, cache_hal_init;
// bootloader_utility.c set_cache_and_start_app: the cache off, every entry invalid, each segment's pages from the 64 KB
// page of its address on, both buses open, the cache on): the cache off and on through the ROM (ESP-IDF's cache_ll.h:
// Cache_Disable_ICache and Cache_Enable_ICache, the C5's Cache_Disable_Cache and Cache_Enable_Cache, no autoload), every
// line invalidated after, whatever the boot left in it, and the buses' SHUT bits cleared (cache_ll_l1_enable_bus). On
// the C3 SPI0's and SPI1's dummy phase as its bootloader sets it (bootloader_flash_set_dummy_out: FDUMMY_OUT, D_POL,
// Q_POL); the flash's mode and clock stay as the ROM set them from the image's header. Behind ESP-IDF's bootloader
// (Name.bin at 0x10000) the bootloader has mapped the app's flash segments, which its header counts, before it jumped
// here: the mapping and the cache stay as they are. Not tried on a board: the sequence is ESP-IDF's; Espressif's QEMU,
// which runs the ROM, maps the flash as the MMU says.

#include <stdint.h>
#include "espressif_flash_image.h"

// The end of the image in the flash, which Storage's area starts after (espressif_storage.c): set here when the ROM
// loaded the program, 0 when ESP-IDF's bootloader did.
unsigned int chipsharp_flash_image_end;

__attribute__((noreturn)) void chipsharp_halt_failure(void);

#define PAGE 0x10000u
#define REGISTER(address) (*(volatile uint32_t *)(address))

typedef void (*rom_disable)(void);
typedef void (*rom_enable)(uint32_t autoload);
typedef void (*rom_invalidate)(void);

// One MMU entry: the flash's page, or none
static void mmu_entry(unsigned int entry, uint32_t value)
{
#ifdef ESP_FLASH_MMU_TABLE
    REGISTER(ESP_FLASH_MMU_TABLE + 4u * entry) = value;
#else
    REGISTER(ESP_FLASH_MMU_INDEX) = entry;
    REGISTER(ESP_FLASH_MMU_CONTENT) = value;
#endif
}

// bytes from vaddr mapped to the flash from offset flash on, each 64 KB page to the flash's page
static void map(unsigned int vaddr, unsigned int flash, unsigned int bytes)
{
    unsigned int first = vaddr & ~(PAGE - 1u);
    unsigned int pages = (vaddr + bytes - first + PAGE - 1u) / PAGE;
    unsigned int entry = (first & ESP_FLASH_WINDOW_MASK) / PAGE;
    for (unsigned int i = 0; i < pages; i++)
    {
        mmu_entry(entry + i, (flash / PAGE + i) | ESP_FLASH_MMU_VALID);
    }
}

void esp_flash_start(void)
{
    esp_flash_image image;
    int found = esp_flash_image_find(&image);
    if (found < 0)
    {
        chipsharp_halt_failure(); // the program's image is there, but not its code: a flash written only in part
    }

    if (found == 0)
    {
        return; // ESP-IDF's bootloader mapped the app and left the cache on
    }

    ((rom_disable)ESP_FLASH_CACHE_DISABLE)();
#ifdef ESP_FLASH_MMU_PAGE_SIZE
    REGISTER(ESP_FLASH_MMU_PAGE_SIZE) &= ~ESP_FLASH_MMU_PAGE_SIZE_MASK; // 64 KB pages
#endif
    for (unsigned int i = 0; i < ESP_FLASH_MMU_ENTRIES; i++)
    {
        mmu_entry(i, ESP_FLASH_MMU_INVALID);
    }

    if (image.constants != 0u)
    {
        map((unsigned int)__chipsharp_flash_constants_start, image.constants,
            (unsigned int)(__chipsharp_flash_constants_end - __chipsharp_flash_constants_start));
    }

    if (image.code != 0u)
    {
        map((unsigned int)__chipsharp_flash_code_start, image.code,
            (unsigned int)(__chipsharp_flash_code_end - __chipsharp_flash_code_start));
    }

    chipsharp_flash_image_end = image.end;
#ifdef ESP_FLASH_SPI0_CTRL
    REGISTER(ESP_FLASH_SPI0_CTRL) |= ESP_FLASH_DUMMY_OUT;
    REGISTER(ESP_FLASH_SPI1_CTRL) |= ESP_FLASH_DUMMY_OUT;
#endif
    REGISTER(ESP_FLASH_BUS) &= ~ESP_FLASH_BUS_SHUT;
    ((rom_enable)ESP_FLASH_CACHE_ENABLE)(0);
    ((rom_invalidate)ESP_FLASH_CACHE_INVALIDATE)();
}
