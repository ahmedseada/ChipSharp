// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"): the storage area,
// ChipSharp.Hardware.Storage (and so Settings and StorageBlocks, ChipSharp.Components' parts that keep their data there),
// in a program that uses Wifi (Wi-Fi wave 2, piece E3). The freestanding build's src/ChipSharp.Runtime.Espressif/
// espressif_storage.c, with the same answers, checks and results, on a data partition of ESP-IDF's partition table.
//
// The area: the partition labelled "storage" (type data, subtype "undefined", 0x06), which the generated partition table
// has from the end of the 1.5 MB app partition to the end of the flash, the same for every program of the board
// (src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs: Partitions, AppPartitionBytes, StorageLabel). It ends where the
// freestanding build's area ends (the end of the flash), so Settings, which keeps its two units at the area's end, finds
// its values in the same sectors in both builds. A table without it (a flash too small for both) leaves no area: Size 0.
//
// Why ESP-IDF's partition API (esp_partition_read, esp_partition_write, esp_partition_erase_range: ESP-IDF v6.1.1's
// components/esp_partition/include/esp_partition.h) and not the ROM's flash functions the freestanding build calls, nor
// the SPI1 LL: under ESP-IDF the flash is ESP-IDF's, and core 0 runs ESP-IDF's code and the Wi-Fi driver from it through
// the cache while the program's task runs on core 1, and the Wi-Fi driver writes the flash too (its PHY calibration data
// in NVS: espidf_wifi.c's nvs_flash_init). A flash operation needs the cache of both cores off, or no code fetched from the
// flash meanwhile, and the other flash users held off: ESP-IDF's esp_flash layer, under the partition API, does exactly
// that for every caller, through one lock (components/spi_flash/spi_flash_os_func_app.c: spi1_start and spi1_end, the
// cache disabled with spi_flash_disable_interrupts_caches_and_other_cpu, components/spi_flash/cache_utils.c, which stalls
// the other core in IRAM and masks the interrupts not allocated as IRAM-safe; ESP-IDF's "SPI Flash API" guide,
// "Concurrency Constraints for Flash on SPI1"). Code of ChipSharp's own that did this would race ESP-IDF's.
//
// The program's [Interrupt] handlers while the flash is busy. On a board whose PSRAM runs the program (the ESP32-S3 N16R8:
// its sdkconfig has CONFIG_SPIRAM_XIP_FROM_PSRAM, src/ChipSharp.Runtime.EspIdf/sdkconfig.psram.esp32s3), ESP-IDF keeps the
// cache on during a flash operation (spi1_start: "XIP from PSRAM/RAM app: cache accesses go to PSRAM/RAM, not flash",
// when no flash page is mapped; components/spi_flash/include/esp_private/flash_mmap.h MMAP_EXECUTABLES_FROM_FLASH), and
// the handlers run as at any other time (ESP-IDF's external-ram guide, "Execute In Place (XiP) from PSRAM": "For ISRs,
// ISR callbacks and data which might be accessed during this period, you do not need to place them in internal RAM").
// On the others (the S3 DevKitC-1, the ESP32-DevKitC, the ESP32-CAM, whose ESP32 cannot run code from its PSRAM: ESP-IDF's
// soc_caps.h has no SOC_SPIRAM_XIP_SUPPORTED for it) the program's code and constants are read from the flash through the
// cache, which is off while a sector is erased or a piece written: the handlers' interrupts (allocated without
// ESP_INTR_FLAG_IRAM: their code is the program's, in the flash) wait, and run as soon as it is done; an event is late, not
// lost (a pin's edges while it waits are one event, as two edges before a handler always are; bytes on a serial port wait
// in its 128-byte FIFO). So each call here keeps those times short: an erase is one 4 KB sector at a time (45 ms typical
// for a W25Q-class part, 400 ms at most), a write PIECE bytes at a time, with the cache and every interrupt back in
// between. The freestanding build with its heap in PSRAM holds its interrupts off in the same places
// (espressif_storage.c's quiet and loud).
//
// Every byte goes through a buffer in internal RAM, as in the freestanding build: the program's bytes may be in an
// object in the PSRAM (the S3 N16R8's and the ESP32-CAM's heap: espidf_psram.c), which the cache reads only while it is
// on (ESP-IDF would copy them through a buffer of its own: components/spi_flash/esp_flash_api.c, esp_flash_write's
// "buffer not in internal RAM" path). Write reads its bytes first (each must be 0xFF) and reads them back after; Erase
// erases one sector at a time and reads them back.
//
//   ChipSharp_Runtime_StorageSize        the partition's size
//   ChipSharp_Runtime_StorageEraseSize   4096 (the partition's erase_size, the flash's sector)
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        a piece at a time through the buffer
//   ChipSharp_Runtime_StorageWrite       checked erased, written a piece at a time, read back
//   ChipSharp_Runtime_StorageErase       sector by sector, read back
//
// They are calls of the program's task (the contract's Wait functions: an [Interrupt] handler cannot call them,
// src/ChipSharp.Abstractions/HardwareContract.cs), which waits in each while the flash works; from an interrupt, where
// ESP-IDF's flash lock cannot be taken, they fail (0) and touch nothing.

#include <stdint.h>
#include "freertos/FreeRTOS.h"
#include "esp_partition.h"
#include "chipsharp_espidf.h"

#define SECTOR 4096u // the flash's sector, the partition's erase_size (esp_partition_t's erase_size: SPI_FLASH_SEC_SIZE)
#define PIECE 256u   // the bytes of the buffer in internal RAM: a page of the flash, the freestanding build's CHUNK

// The partition's label (EspIdfProject.StorageLabel)
#define STORAGE_LABEL "storage"

static uint32_t buffer[PIECE / 4];
static const esp_partition_t *area;
static unsigned char looked;

// The partition, found the first time (ESP-IDF reads its table once, then keeps it: esp_partition.c's
// esp_partition_find); null when the table has none.
static const esp_partition_t *find_area(void)
{
    if (!looked)
    {
        looked = 1;
        area = esp_partition_find_first(ESP_PARTITION_TYPE_DATA, ESP_PARTITION_SUBTYPE_ANY, STORAGE_LABEL);
    }

    return area;
}

// True when count bytes from offset are inside the area and the caller may wait for the flash (ChipSharp.Library
// checked the range already: this keeps a mistaken call from writing anywhere else).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    if (xPortInIsrContext())
    {
        return 0;
    }

    const esp_partition_t *partition = find_area();
    unsigned int size = partition != NULL ? (unsigned int)partition->size : 0u;
    return partition != NULL && offset >= 0 && count >= 0 && (unsigned int)offset <= size
        && (unsigned int)count <= size - (unsigned int)offset;
}

// The area from offset on, count bytes, a piece at a time: each piece read into buffer, then check(the piece's bytes,
// its length, its offset from the start) says whether to go on.
static int each_piece(unsigned int offset, unsigned int count, int (*check)(const unsigned char *, unsigned int,
    unsigned int, const void *), const void *context)
{
    unsigned int done = 0;
    while (done < count)
    {
        unsigned int take = count - done < PIECE ? count - done : PIECE;
        if (esp_partition_read(area, offset + done, buffer, take) != ESP_OK
            || !check((const unsigned char *)buffer, take, done, context))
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

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    const esp_partition_t *partition = find_area();
    return partition != NULL ? (chipsharp_i32)partition->size : 0;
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
    return inside(offset, count) && each_piece((unsigned int)offset, (unsigned int)count, copy_out, data);
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count) || !each_piece((unsigned int)offset, (unsigned int)count, all_erased, 0))
    {
        return 0;
    }

    // a piece at a time, never across a 256-byte page of the flash (a page program's limit: ESP-IDF splits there too)
    unsigned int done = 0;
    while (done < (unsigned int)count)
    {
        unsigned int at = (unsigned int)offset + done;
        unsigned int room = PIECE - (at % PIECE);
        unsigned int take = (unsigned int)count - done < room ? (unsigned int)count - done : room;
        unsigned char *bytes = (unsigned char *)buffer;
        for (unsigned int i = 0; i < take; i++)
        {
            bytes[i] = data[done + i];
        }

        if (esp_partition_write(area, at, buffer, take) != ESP_OK)
        {
            return 0;
        }

        done += take;
    }

    // read back: bytes the flash did not take (a worn or protected flash) are the write's failure
    return each_piece((unsigned int)offset, (unsigned int)count, same_as, data);
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!inside(offset, length) || ((unsigned int)offset & (SECTOR - 1u)) != 0 || ((unsigned int)length & (SECTOR - 1u)) != 0)
    {
        return 0;
    }

    for (unsigned int done = 0; done < (unsigned int)length; done += SECTOR)
    {
        if (esp_partition_erase_range(area, (unsigned int)offset + done, SECTOR) != ESP_OK)
        {
            return 0;
        }
    }

    return each_piece((unsigned int)offset, (unsigned int)length, all_erased, 0);
}
