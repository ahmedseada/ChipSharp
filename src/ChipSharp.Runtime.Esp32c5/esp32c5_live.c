// ChipSharp runtime for the Espressif ESP32-C5: the live loader's hooks (chipsharp_live.h). Freestanding, like
// esp32c5_runtime.c.
//
// The store: two slots of SLOT bytes in the module's SPI flash at STORE (1 MB in: the ROM loads the image from 0x2000,
// and the image, all in SRAM, is far smaller; the first 2 MB, which every flash the module comes with has, and which
// the ROM's default chip size takes), 4 KB sectors. This runtime maps no flash (the program runs from SRAM, where the
// ROM loaded it), so the flash is erased, written and read with the ROM's functions (ESP-IDF's
// components/esp_rom/esp32c5/ld/esp32c5.rom.ld; esp_rom_spiflash.h has what they take: a sector's number; a 4-byte
// aligned address, length and buffer; ESP_ROM_SPIFLASH_RESULT_OK 0), after esp_rom_spiflash_unlock (the status
// register's write protection off), as esptool's flasher stub writes flash. The ROM's own data (rom_spiflash_legacy_data
// at 0x4085ffec) is in SRAM above the program's (esp32c5.json: the program's SRAM ends at 0x4085c5a0). The VM reads
// the program from a copy in SRAM.
//
// The console's input: the USB Serial/JTAG port's EP1 (esp32c5_usb.c, chipsharp_console_receive).

#include "chipsharp_live.h"

#define STORE 0x100000u
#define SLOT (32u * 1024u)
#define SECTOR 4096u
#define UNIT 256u
#define CHUNK 256u

// The ROM's functions, at their addresses in esp32c5.rom.ld.
typedef int (*rom_erase_sector)(unsigned int sector);
typedef int (*rom_write)(unsigned int address, const unsigned int *source, int length);
typedef int (*rom_read)(unsigned int address, unsigned int *destination, int length);
typedef int (*rom_unlock)(void);
#define ESP_ROM_SPIFLASH_ERASE_SECTOR ((rom_erase_sector)0x40000154u)
#define ESP_ROM_SPIFLASH_WRITE ((rom_write)0x4000015cu)
#define ESP_ROM_SPIFLASH_READ ((rom_read)0x40000160u)
#define ESP_ROM_SPIFLASH_UNLOCK ((rom_unlock)0x40000164u)

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// In esp32c5_usb.c: the next byte of the host's input, or -1.
chipsharp_i32 chipsharp_console_receive(void);

const struct chipsharp_live_store chipsharp_live_store = {SLOT, UNIT, UNIT, CHUNK, CHIPSHARP_LIVE_KIND_FLASH};

chipsharp_u8 chipsharp_live_hold[UNIT] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_unit[UNIT] __attribute__((aligned(4)));
chipsharp_u8 chipsharp_live_frame[CHUNK + 4];

// The copy the VM reads the program from.
static chipsharp_u8 program[SLOT - CHIPSHARP_LIVE_SLOT_HEADER] __attribute__((aligned(4)));

static unsigned int unlocked;

static unsigned int slot_address(chipsharp_u8 slot)
{
    return STORE + (unsigned int)slot * SLOT;
}

static chipsharp_u8 erase(unsigned int address)
{
    if (!unlocked)
    {
        ESP_ROM_SPIFLASH_UNLOCK();
        unlocked = 1;
    }

    return ESP_ROM_SPIFLASH_ERASE_SECTOR(address / SECTOR) != 0;
}

// count bytes from the flash at address into bytes, through 4-byte aligned words.
static void read_flash(unsigned int address, chipsharp_u8 *bytes, unsigned int count)
{
    unsigned int words[16];
    while (count != 0)
    {
        unsigned int start = address & ~3u;
        unsigned int skip = address - start;
        unsigned int take = sizeof words - skip < count ? sizeof words - skip : count;
        ESP_ROM_SPIFLASH_READ(start, words, (int)((skip + take + 3u) & ~3u));
        const chipsharp_u8 *from = (const chipsharp_u8 *)words + skip;
        for (unsigned int i = 0; i < take; i++)
        {
            bytes[i] = from[i];
        }

        bytes += take;
        address += take;
        count -= take;
    }
}

chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot)
{
    return erase(slot_address(slot));
}

chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes)
{
    unsigned int address = slot_address(slot) + offset;
    if (offset != 0 && offset % SECTOR == 0 && erase(address))
    {
        return 1;
    }

    if (ESP_ROM_SPIFLASH_WRITE(address, (const unsigned int *)bytes, UNIT) != 0)
    {
        return 1;
    }

    // read back, a piece at a time
    chipsharp_u8 written[32];
    for (unsigned int at = 0; at < UNIT; at += sizeof written)
    {
        read_flash(address + at, written, sizeof written);
        for (unsigned int i = 0; i < sizeof written; i++)
        {
            if (written[i] != bytes[at + i])
            {
                return 1;
            }
        }
    }

    return 0;
}

void chipsharp_live_store_read(chipsharp_u8 slot, chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count)
{
    read_flash(slot_address(slot) + offset, bytes, count);
}

const chipsharp_u8 *chipsharp_live_store_map(chipsharp_u8 slot, chipsharp_u32 length)
{
    read_flash(slot_address(slot) + CHIPSHARP_LIVE_SLOT_HEADER, program, length);
    return program;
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
