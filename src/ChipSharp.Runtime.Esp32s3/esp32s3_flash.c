// ChipSharp runtime for the Espressif ESP32-S3: a program too big for the SRAM, whose own code runs from the flash and
// whose constants are read from there, through the instruction and data caches (src/ChipSharp.Abstractions/
// CodeInFlashRuntime.cs). Esp32s3Runtime adds this file, and chipsharp_code_in_flash.h, to such a program's build only;
// every other program is built without them, its code and constants in SRAM1 as the ROM loads them.
//
//   esp_flash_start      (chipsharp_chip_init, first) the caches set up and the flash mapped before anything of the
//                        program runs
//
// The program's code is on the instruction bus from 0x42000020 and its constants on the data bus from the 64 KB page
// after the code's, from 0x3C000020 + the code's pages (targets/chip/esp32s3.json "link.flash"): the two buses share the
// cache's MMU, 512 entries, entry n mapping page n of both windows (ESP-IDF's ext_mem_defs.h, mmu_ll.h: an entry holds
// the flash's 64 KB page number, bit 14 set for one that maps nothing, bit 15 for the PSRAM's), so the two may not share
// a page. On the esp32s3-n16r8, whose 8 MB of PSRAM are the first 128 pages (esp32s3_psram.c), the code starts at
// 0x42800020 and the constants after it, from entry 128; on the esp32s3-devkitc, whose PSRAM, when the module has one,
// may take the first 256 (16 MB), at 0x43000020, from entry 256. The runtime, every interrupt's entry and handler among it, stays
// in SRAM1, its variables and constants too; what runs while the caches are off or suspended (here, Storage's flash
// calls, the PSRAM's bring-up) is the runtime's alone.
//
// The caches (ESP-IDF's esp_system/port/cpu_start.c ext_mem_init, release v6.1, which every ESP-IDF app's start runs):
// both off (the ROM's Cache_Disable_ICache and Cache_Disable_DCache), their modes ESP-IDF's defaults (the ROM's
// rom_config_instruction_cache_mode: 16 KB, 8 ways, 32-byte lines, in SRAM0's first 16 KB, which the program does not
// use; rom_config_data_cache_mode: 32 KB, 8 ways, 32-byte lines, in SRAM2's upper half, as esp32s3_psram.c sets it: the
// heap has its lower half), both buses of both cores open (EXTMEM_ICACHE_CTRL1's and DCACHE_CTRL1's SHUT bits clear:
// cache_ll_l1_enable_bus), both on (Cache_Enable_ICache, Cache_Enable_DCache, no autoload) and every line invalidated
// (Cache_Invalidate_ICache_All, Cache_Invalidate_DCache_All), whatever the boot left in them.
//
// Who maps the flash. The ROM loads only the image's RAM segments (Name.rom.bin at 0x0, its header counting those alone:
// espressif_flash_image.h): then this file maps the code and the constants, as ESP-IDF's second-stage bootloader maps an
// app's (bootloader_utility.c, set_cache_and_start_app: every entry invalid, mmu_ll_unmap_all; each segment's pages from
// the 64 KB page of its address on), with the caches off; and sets SPI0's and SPI1's reads of the quad flash as that
// bootloader does (bootloader_flash_config_esp32s3.c: bootloader_flash_set_dummy_out, FDUMMY_OUT, Q_POL and D_POL in
// SPI_MEM_CTRL; bootloader_flash_cs_timing_config, CS_HOLD and CS_SETUP with no extra time). The flash's mode and clock
// stay as the ROM set them from the image's header. Behind ESP-IDF's bootloader (Name.bin at 0x10000: Wokwi, a board
// with its factory bootloader) the bootloader has mapped the app's flash segments, which its header counts, before it
// jumped here: the mapping stays as it is, and only the caches' modes are set. Not tried on a board: the sequence is
// ESP-IDF's; Espressif's QEMU, which runs the ROM, maps the flash as the MMU says.

#include "esp32s3_registers.h"
#include "espressif_flash_image.h"

// The end of the image in the flash, which Storage's area starts after (espressif_storage.c): set here when the ROM
// loaded the program (the ROM-direct image's flash segments come after its RAM's checksum), 0 when ESP-IDF's bootloader
// did (Storage then finds the app's end from its header, which counts every segment).
unsigned int chipsharp_flash_image_end;

__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The MMU (ESP-IDF's ext_mem_defs.h: DR_REG_MMU_TABLE, SOC_MMU_ENTRY_NUM, SOC_MMU_INVALID, SOC_MMU_VADDR_MASK)
#define MMU_ENTRY(n) (*(volatile uint32_t *)(0x600c5000u + 4u * (unsigned int)(n)))
#define MMU_ENTRIES 512u
#define MMU_INVALID 0x4000u
#define PAGE 0x10000u
#define WINDOW_MASK 0x1ffffffu

// The ROM's cache functions (esp_rom/esp32s3/ld/esp32s3.rom.ld; their arguments: esp32s3/rom/cache.h)
typedef uint32_t (*rom_disable)(void);
typedef void (*rom_enable)(uint32_t autoload);
typedef void (*rom_config)(uint32_t size, uint8_t ways, uint8_t line_size);
typedef void (*rom_invalidate)(void);
#define ROM_DISABLE_ICACHE ((rom_disable)0x4000186cu)
#define ROM_ENABLE_ICACHE ((rom_enable)0x40001878u)
#define ROM_DISABLE_DCACHE ((rom_disable)0x40001884u)
#define ROM_ENABLE_DCACHE ((rom_enable)0x40001890u)
#define ROM_CONFIG_ICACHE ((rom_config)0x40001a1cu)
#define ROM_CONFIG_DCACHE ((rom_config)0x40001a28u)
#define ROM_INVALIDATE_ICACHE ((rom_invalidate)0x400016d4u)
#define ROM_INVALIDATE_DCACHE ((rom_invalidate)0x400016e0u)

// ESP-IDF's Kconfig defaults (CONFIG_ESP32S3_INSTRUCTION_CACHE_16KB, _ICACHE_ASSOCIATED_WAYS 8, _INSTRUCTION_CACHE_LINE_32B;
// CONFIG_ESP32S3_DATA_CACHE_32KB, _DCACHE_ASSOCIATED_WAYS 8, _DATA_CACHE_LINE_32B)
#define ICACHE_SIZE 0x4000u
#define DCACHE_SIZE 0x8000u
#define CACHE_WAYS 8u
#define CACHE_LINE 32u

// bytes from vaddr mapped to the flash from offset flash on, each 64 KB page to the flash's page
static void map(unsigned int vaddr, unsigned int flash, unsigned int bytes)
{
    unsigned int first = vaddr & ~(PAGE - 1u);
    unsigned int pages = (vaddr + bytes - first + PAGE - 1u) / PAGE;
    unsigned int entry = (first & WINDOW_MASK) / PAGE;
    for (unsigned int i = 0; i < pages; i++)
    {
        MMU_ENTRY(entry + i) = flash / PAGE + i;
    }
}

void esp_flash_start(void)
{
    esp_flash_image image;
    ROM_DISABLE_ICACHE();
    ROM_DISABLE_DCACHE();
    int found = esp_flash_image_find(&image);
    if (found < 0)
    {
        chipsharp_halt_failure(); // the program's image is there, but not its code: a flash written only in part
    }

    ROM_CONFIG_ICACHE(ICACHE_SIZE, CACHE_WAYS, CACHE_LINE);
    ROM_CONFIG_DCACHE(DCACHE_SIZE, CACHE_WAYS, CACHE_LINE);
    if (found > 0)
    {
        // the ROM-direct image: the code and the constants mapped here
        for (unsigned int i = 0; i < MMU_ENTRIES; i++)
        {
            MMU_ENTRY(i) = MMU_INVALID;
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

        // SPI0's and SPI1's reads of the quad flash, as ESP-IDF's bootloader sets them (above)
        SPI0_CTRL |= SPI0_CTRL_FDUMMY_OUT_MASK | SPI0_CTRL_D_POL_MASK | SPI0_CTRL_Q_POL_MASK;
        SPI1_CTRL |= SPI1_CTRL_FDUMMY_OUT_MASK | SPI1_CTRL_D_POL_MASK | SPI1_CTRL_Q_POL_MASK;
        SPI0_CTRL2 &= ~(SPI0_CTRL2_CS_HOLD_TIME_MASK | SPI0_CTRL2_CS_SETUP_TIME_MASK);
        SPI0_USER |= SPI0_USER_CS_HOLD_MASK | SPI0_USER_CS_SETUP_MASK;
    }

    EXTMEM_ICACHE_CTRL1 &= ~(EXTMEM_ICACHE_CTRL1_ICACHE_SHUT_CORE0_BUS_MASK | EXTMEM_ICACHE_CTRL1_ICACHE_SHUT_CORE1_BUS_MASK);
    EXTMEM_DCACHE_CTRL1 &= ~(EXTMEM_DCACHE_CTRL1_DCACHE_SHUT_CORE0_BUS_MASK | EXTMEM_DCACHE_CTRL1_DCACHE_SHUT_CORE1_BUS_MASK);
    ROM_ENABLE_ICACHE(0);
    ROM_ENABLE_DCACHE(0);
    ROM_INVALIDATE_ICACHE();
    ROM_INVALIDATE_DCACHE();
}
