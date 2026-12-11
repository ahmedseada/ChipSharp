// ChipSharp runtime for Espressif's chips: where a program that runs its code from the flash (one too big for the SRAM:
// src/ChipSharp.Abstractions/CodeInFlashRuntime.cs) has its code and constants in the flash, for the chip's start-up
// file that maps them (esp32_flash.c, ...) and for Storage (espressif_storage.c, whose area starts after the image).
// Only such a build has this header, with the chip's chipsharp_code_in_flash.h, which the chip's runtime writes.
//
// The ROM-direct image (Name.rom.bin, at the ROM's boot offset, ESP_FLASH_IMAGE_OFFSET) is esptool's elf2image
// --ram-only-header's layout: its header counts the segments the ROM loads into the SRAM, whose checksum and SHA-256
// follow them; after those, for each of the program's two flash segments (the code, the constants), a padding segment
// (address 0) and the segment, its bytes at a flash offset whose remainder in the MMU's 64 KB page is its address'
// (src/ChipSharp.Image.Esp/EspImageFormat.cs). The ROM never sees those two, so the start-up finds them: the image at
// ESP_FLASH_IMAGE_OFFSET is the program's when its header's entry is chipsharp_reset (else ESP-IDF's bootloader is
// there, which started the program as the app at 0x10000 and mapped the app's flash segments itself, as it does every
// app's); then each segment's 8-byte header (its address, its length) is read through the ROM's SPI flash read
// (esp_rom_spiflash.h: a 4-byte aligned address and length, 0 for OK), the counted ones, the checksum at the end of a
// 16-byte block (and a SHA-256 when the header says one is appended), then the others as long as they are padding or
// the program's: those whose address is where the linker script put the code (__chipsharp_flash_code_start) and the
// constants (__chipsharp_flash_constants_start). The ROM's read refuses an address past the flash size it has (2 MB
// after the S3's ROM boot, checked in Espressif's QEMU), so the header's (byte 3's high nibble: 1 MB times 2 to its
// power, the board's "esp.flashSize") is given to it first, as ESP-IDF's bootloader_flash_update_size does.

#ifndef ESPRESSIF_FLASH_IMAGE_H
#define ESPRESSIF_FLASH_IMAGE_H

#include "chipsharp_code_in_flash.h"

#define ESP_FLASH_IMAGE_MAGIC 0xe9u
#define ESP_FLASH_IMAGE_HEADER 24u // esp_image_header_t: 8 bytes, then the 16-byte extended header
#define ESP_FLASH_SEGMENT_HEADER 8u
#define ESP_FLASH_HASH 32u
#define ESP_FLASH_MOST_SEGMENTS 16u // what an image's header counts at most (ESP_IMAGE_MAX_SEGMENTS)

// From the linker script: where the program's code and constants are in the cache's windows.
extern char __chipsharp_flash_code_start[];
extern char __chipsharp_flash_code_end[];
extern char __chipsharp_flash_constants_start[];
extern char __chipsharp_flash_constants_end[];

// The program's entry, which the ROM jumped to: the image's header names it.
void chipsharp_reset(void);

// What the start-up found: the flash offsets of the code's and the constants' bytes, and where the image ends.
typedef struct
{
    unsigned int code;
    unsigned int constants;
    unsigned int end;
} esp_flash_image;

// The ROM's flash chip (esp_rom_spiflash_chip_t): device_id, chip_size, ...
typedef struct
{
    unsigned int device_id;
    unsigned int chip_size;
} esp_flash_rom_chip;

// count bytes of the flash at address into words, through the ROM; true when it read them.
static int esp_flash_read(unsigned int address, unsigned int *words, unsigned int count)
{
    return ((int (*)(unsigned int, unsigned int *, int))ESP_FLASH_ROM_READ)(address, words, (int)count) == 0;
}

// The segment at address at: one of the program's flash segments noted in image; true when it is padding or one of them.
static int esp_flash_note(esp_flash_image *image, unsigned int address, unsigned int at)
{
    if (address == (unsigned int)__chipsharp_flash_code_start && __chipsharp_flash_code_end > __chipsharp_flash_code_start)
    {
        image->code = at + ESP_FLASH_SEGMENT_HEADER;
        return 1;
    }

    if (address == (unsigned int)__chipsharp_flash_constants_start
        && __chipsharp_flash_constants_end > __chipsharp_flash_constants_start)
    {
        image->constants = at + ESP_FLASH_SEGMENT_HEADER;
        return 1;
    }

    return address == 0u;
}

// True when every one of the program's flash segments that has bytes was found.
static int esp_flash_found(const esp_flash_image *image)
{
    return (image->code != 0u || __chipsharp_flash_code_end == __chipsharp_flash_code_start)
        && (image->constants != 0u || __chipsharp_flash_constants_end == __chipsharp_flash_constants_start);
}

// The program's image at ESP_FLASH_IMAGE_OFFSET (above): 1 when it is there and both its flash segments were found, 0
// when another image is there (ESP-IDF's bootloader), -1 when the program's is there but its flash segments are not.
static int esp_flash_image_find(esp_flash_image *image)
{
    unsigned int header[ESP_FLASH_IMAGE_HEADER / 4u];
    unsigned int base = ESP_FLASH_IMAGE_OFFSET;
    image->code = 0u;
    image->constants = 0u;
    image->end = 0u;
    if (!esp_flash_read(base, header, ESP_FLASH_IMAGE_HEADER) || (header[0] & 0xffu) != ESP_FLASH_IMAGE_MAGIC
        || header[1] != (unsigned int)chipsharp_reset)
    {
        return 0;
    }

    unsigned int size_code = header[0] >> 28;
    if (size_code <= 7u)
    {
#if ESP_FLASH_ROM_CHIP_IS_STRUCT
        ((volatile esp_flash_rom_chip *)ESP_FLASH_ROM_CHIP)->chip_size = 0x100000u << size_code; // the ESP32's g_rom_flashchip
#else
        (*(esp_flash_rom_chip *volatile *)ESP_FLASH_ROM_CHIP)->chip_size = 0x100000u << size_code;
#endif
    }

    unsigned int counted = (header[0] >> 8) & 0xffu;
    unsigned int hashed = header[5] >> 24;
    unsigned int at = base + ESP_FLASH_IMAGE_HEADER;
    unsigned int segment[2];
    for (unsigned int i = 0; i < counted; i++)
    {
        if (!esp_flash_read(at, segment, ESP_FLASH_SEGMENT_HEADER))
        {
            return -1;
        }

        esp_flash_note(image, segment[0], at);
        at += ESP_FLASH_SEGMENT_HEADER + segment[1];
    }

    // the checksum at the end of a 16-byte block (esptool's align_file_position, then the byte), the hash after it
    at = base + ((at - base + 1u + 15u) & ~15u) + (hashed == 1u ? ESP_FLASH_HASH : 0u);
    for (unsigned int i = 0; i < ESP_FLASH_MOST_SEGMENTS && !esp_flash_found(image); i++)
    {
        if (!esp_flash_read(at, segment, ESP_FLASH_SEGMENT_HEADER) || !esp_flash_note(image, segment[0], at))
        {
            break;
        }

        at += ESP_FLASH_SEGMENT_HEADER + segment[1];
    }

    image->end = at;
    return esp_flash_found(image) ? 1 : -1;
}

#endif
