// ChipSharp runtime for the Espressif ESP32-C3: the application description (ESP-IDF's esp_app_desc_t), the S3's.
//
// ESP-IDF's second-stage bootloader (what Wokwi, and a board still flashed with ESP-IDF's bootloader, runs before an app
// at flash offset 0x10000) and its tools find this structure at the start of the image's first segment, the
// lowest-addressed one: on the C3, as on the S3, DRAM (the data-bus address after the code), so the linker script puts
// this section first in the constants' region (the target's "link.head", with "region": "dram"). The C3's bootloader
// checks its eFuse block revisions (bootloader_common_check_efuse_blk_validity: every chip but the ESP32) and does not
// read its MMU page size (SOC_MMU_PAGE_SIZE_CONFIGURABLE is not the C3's), and ChipSharp's image writer
// (ChipSharp.Image.Esp) makes the image an app for the bootloader only when the first segment starts with it. The ROM,
// which loads the image from flash offset 0x0 itself, ignores it: it is plain data in the segment.
//
// The layout is esp_app_desc.h's (components/esp_app_format, release/v5.5 and v6.1.1), 256 bytes:
//   0   magic_word 0xABCD5432      4   secure_version 0 (no anti-rollback)      8   reserv1[2]
//   16  version[32]                48  project_name[32]                        80  time[16]
//   96  date[16]                   112 idf_ver[32]                             144 app_elf_sha256[32]
//   176 min_efuse_blk_rev_full     178 max_efuse_blk_rev_full                  180 mmu_page_size (log2)
//   181 reserv3[3]                 184 reserv2[18]
// The image writer (ChipSharp.Image.Esp) fills in the two fields only it knows: project_name (the program's name) and
// app_elf_sha256 (the SHA-256 of the .elf, as esptool's elf2image --elf-sha256-offset does). The rest is fixed text, so
// a build is reproducible: the compile time and date are 00:00:00 and "Jan  1 1970", not the build's.
//
//   - min_efuse_blk_rev_full 0 and max_efuse_blk_rev_full 65535: both mean "not set" (bootloader_common_loader.c,
//     IS_FIELD_SET(rev) is rev != 0 && rev != 65535), so no chip's eFuse block revision is refused.
//   - mmu_page_size 16: 64 KB, the C3's flash MMU page (soc/esp32c3/Kconfig.mmu: MMU_PAGE_SIZE_64KB, its only one), as
//     ESP-IDF writes it; the bootloader does not read it.

#include <stdint.h>

typedef struct
{
    uint32_t magic_word;
    uint32_t secure_version;
    uint32_t reserv1[2];
    char version[32];
    char project_name[32];
    char time[16];
    char date[16];
    char idf_ver[32];
    uint8_t app_elf_sha256[32];
    uint16_t min_efuse_blk_rev_full;
    uint16_t max_efuse_blk_rev_full;
    uint8_t mmu_page_size;
    uint8_t reserv3[3];
    uint32_t reserv2[18];
} esp_app_desc_t;

_Static_assert(sizeof(esp_app_desc_t) == 256, "esp_app_desc_t is 256 bytes");

__attribute__((section(".esp_app_desc"), used, aligned(16)))
const esp_app_desc_t chipsharp_esp_app_desc =
{
    .magic_word = 0xABCD5432u,
    .secure_version = 0,
    .version = "1.0",
    .project_name = "chipsharp",
    .time = "00:00:00",
    .date = "Jan  1 1970",
    .idf_ver = "ChipSharp",
    .min_efuse_blk_rev_full = 0,
    .max_efuse_blk_rev_full = 65535,
    .mmu_page_size = 16,
};
