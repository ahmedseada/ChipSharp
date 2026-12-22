// ChipSharp runtime of an ESP-IDF build (the runtime "espidf-xtensa"): the managed heap in the board's PSRAM, in a program
// that uses Wifi on a board whose "espIdf" block names a PSRAM ("psram": "octal" on the ESP32-S3 N16R8, its 8 MB; "quad" on
// the ESP32-CAM, its 4 MB): Wi-Fi wave 2, piece E3. The freestanding builds bring the PSRAM up themselves
// (src/ChipSharp.Runtime.Esp32s3/esp32s3_psram.c, src/ChipSharp.Runtime.Esp32/esp32_psram.c); under ESP-IDF the PSRAM, its
// SPI lines, the cache and its MMU are ESP-IDF's, so ESP-IDF brings it up and the heap is a block of it:
//
//   - ESP-IDF's PSRAM support (the runtime's sdkconfig.psram: CONFIG_SPIRAM, the mode from the block, ESP-IDF's
//     components/esp_psram) finds the PSRAM, tests it and maps it at start-up, before app_main (esp_system's cpu_start.c:
//     esp_psram_chip_init, then the memory test); a board without it stops there with ESP-IDF's "Failed to init external
//     RAM!" (CONFIG_SPIRAM_IGNORE_NOTFOUND off, ESP-IDF's default);
//   - CONFIG_SPIRAM_USE_CAPS_ALLOC gives it to ESP-IDF's heap as memory only heap_caps_malloc(..., MALLOC_CAP_SPIRAM) takes
//     (components/esp_psram/Kconfig.spiram.common: "malloc() stays internal by default"), so ESP-IDF, the Wi-Fi driver and
//     lwIP keep to the internal RAM as on a board without PSRAM, and none of it is taken before the program's heap;
//   - chipsharp_espidf_psram_heap, which espidf_xtensa.c's chipsharp_heap_memory calls (CHIPSHARP_HEAP_PSRAM in
//     espidf_xtensa_target.h), at the heap's start-up in the program's task (chipsharp_heap.c's initialization), takes the
//     largest free block of it, up to CHIPSHARP_HEAP_BYTES (the block's "heap"), for the heap's one region: the 8 MB (4 MB)
//     less what ESP-IDF keeps there (on the S3 N16R8 the program's code and constants, which ESP-IDF copies into the PSRAM
//     to run them from it: sdkconfig.psram.esp32s3's CONFIG_SPIRAM_XIP_FROM_PSRAM) and its allocator's own bytes.
//
// The garbage collector's mark stack and bitmaps (1/32 of the heap) and every object are then in the PSRAM; the static
// fields and the program's task's stack stay in the internal RAM. Objects in the PSRAM are read through the cache, as on
// the freestanding builds; on the ESP32 every store the program's objects (esp-clang's -mfix-esp32-psram-cache-issue,
// the ESP32-CAM's target flags) and ESP-IDF (CONFIG_SPIRAM_CACHE_WORKAROUND, ESP-IDF's default for the ESP32's revisions
// before 3) make is followed by a MEMW where the ESP32's PSRAM cache bug needs one. While the flash is written (Storage,
// espidf_storage.c; ESP-IDF's NVS) the ESP32's cache is off and the PSRAM unreadable: only the program's task, waiting in
// that call, and never an interrupt's handler, uses the heap (chipsharp_heap_check_thread), and Storage copies the
// program's bytes through a buffer in internal RAM.

#include <stddef.h>
#include <stdint.h>
#include "esp_heap_caps.h"
#include "chipsharp_espidf.h"
#include "espidf_xtensa_target.h"

// espressif_failures.c: a fatal error's whole line on the console, then the failure stop
__attribute__((noreturn)) void chipsharp_fatal(const char *message);

#define CAPS (MALLOC_CAP_SPIRAM | MALLOC_CAP_8BIT)
#define SLACK 4096u // what a second try leaves, should the largest block not be allocated whole

// Only a program that makes objects has a heap (CHIPSHARP_HEAP_PSRAM: EspIdfXtensaRuntime.TargetHeader); for any other the
// file, which is in every program of the board, has nothing
#if CHIPSHARP_HEAP_PSRAM
void chipsharp_espidf_psram_heap(char **start, char **end);

void chipsharp_espidf_psram_heap(char **start, char **end)
{
    // ESP-IDF's heap_caps_get_largest_free_block: "the largest free block of memory able to be allocated with the given
    // capabilities" (components/heap/include/esp_heap_caps.h); chipsharp_heap.c rounds the start up to its 8 bytes itself
    size_t largest = heap_caps_get_largest_free_block(CAPS);
    size_t bytes = largest < (size_t)CHIPSHARP_HEAP_BYTES ? largest : (size_t)CHIPSHARP_HEAP_BYTES;
    char *block = bytes > 0 ? heap_caps_malloc(bytes, CAPS) : NULL;
    if (block == NULL && bytes > SLACK)
    {
        bytes -= SLACK;
        block = heap_caps_malloc(bytes, CAPS);
    }

    if (block == NULL)
    {
        chipsharp_fatal("Fatal error. The heap is in the board's PSRAM, but ESP-IDF has none free: did it find a PSRAM "
            "at start-up?");
    }

    *start = block;
    *end = block + bytes;
}
#endif
