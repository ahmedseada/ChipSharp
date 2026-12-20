// Version 0 of the espidf-xtensa runtime's glue (Wi-Fi wave 1's interface commit): the Wi-Fi prototype's
// chipsharp_idf.c as main 9288525's probe built it (D:/Projects/Embedded/ChipSharp-research/wifi-prototype/
// results-2026-12-20/main-9288525/component/chipsharp_idf.c), renamed, with the generated component's
// chipsharp_espidf.h in place of chipsharp_hardware.h (it includes it), so that GCC checks the glue's symbols
// against it. Wave 1's runtime piece completes it.
//
// Prototype: ChipSharp's ESP-IDF runtime glue (what an "-idf" board's runtime would be). The program's objects come
// from chipsharp (esp-clang, -mcpu=esp32s3 -mlongcalls); this file, built by ESP-IDF's GCC, gives them what the
// freestanding esp32s3 runtime gave and ESP-IDF now owns:
//
//   the task        the program (chipsharp_entry) runs in one FreeRTOS task with a static stack, so that the code
//                   generator's stack checks have a link-time limit (__chipsharp_stack_limit, inside that stack) and
//                   the collector knows the stack's top
//   the heap        a static block of HEAP_BYTES (what the linker script's heap region was)
//   the stack scan  ESP-IDF's xthal_window_spill puts every register window of this task on its stack, then the
//                   scan runs from the stack pointer less 16 to the stack's top; it refuses to run in any other task
//                   or in an interrupt (only this task's stack holds the program's references)
//   the console     stdout, ESP-IDF's console (UART0 by default on the S3)
//   the failures    .NET's messages (espressif_failures.c, chipsharp's object), then abort(): ESP-IDF's panic handler
#include <stdio.h>
#include <stdint.h>
#include <stdlib.h>
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "esp_heap_caps.h"
#include "esp_system.h"
#include "xtensa/hal.h"
#include "chipsharp_espidf.h"

#define STACK_BYTES (16 * 1024)
#define STACK_MARGIN 1536 // below the limit: room for chipsharp_stack_overflow's message
#define HEAP_BYTES (64 * 1024)

// the task's stack (StackType_t is a byte in ESP-IDF's FreeRTOS: sizes are in bytes)
StackType_t chipsharp_task_stack[STACK_BYTES] __attribute__((aligned(16)));
static StaticTask_t chipsharp_task_tcb;
static TaskHandle_t chipsharp_task;
static char chipsharp_heap_block[HEAP_BYTES] __attribute__((aligned(16)));

// the code generator's stack checks compare the stack pointer with this symbol's address
__asm__(".global __chipsharp_stack_limit\n\t.set __chipsharp_stack_limit, chipsharp_task_stack + 1536");

void chipsharp_idf_report(const char *when)
{
    printf("[idf] %s: free heap %u bytes (internal %u), lowest so far %u\n", when, (unsigned)esp_get_free_heap_size(),
        (unsigned)heap_caps_get_free_size(MALLOC_CAP_INTERNAL), (unsigned)esp_get_minimum_free_heap_size());
}

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    fwrite(bytes, 1, count, stdout);
    fflush(stdout);
}

void chipsharp_failure_write(const char *text, chipsharp_count count)
{
    chipsharp_console_write(text, count);
}

__attribute__((noreturn)) void chipsharp_halt_failure(void)
{
    fflush(stdout);
    printf("\n[idf] the program failed: abort()\n");
    abort();
}

__attribute__((noreturn)) void ChipSharp_Runtime_StackOverflow(void);

// called by a function whose stack check found the stack pointer below __chipsharp_stack_limit: the margin below it
// is still this task's stack, so the message can be written from here
__attribute__((noreturn)) void chipsharp_stack_overflow(void)
{
    ChipSharp_Runtime_StackOverflow();
}

void chipsharp_heap_memory(char **start, char **end)
{
    *start = chipsharp_heap_block;
    *end = chipsharp_heap_block + HEAP_BYTES;
}

__attribute__((noreturn)) void ChipSharp_Runtime_HeapInInterrupt(void);

void chipsharp_heap_check_thread(void)
{
    if (xPortInIsrContext() || xTaskGetCurrentTaskHandle() != chipsharp_task)
    {
        ChipSharp_Runtime_HeapInInterrupt();
    }
}

static unsigned scans;

__attribute__((noinline)) void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to))
{
    xthal_window_spill();
    uintptr_t *sp;
    __asm__ volatile("mov %0, a1" : "=r"(sp) : : "memory");
    scans++;
    scan(sp - 4, (uintptr_t *)(chipsharp_task_stack + STACK_BYTES));
}

static void chipsharp_task_main(void *argument)
{
    (void)argument;
    printf("[idf] chipsharp task on core %d, stack %u bytes at %p\n", xPortGetCoreID(), (unsigned)STACK_BYTES,
        (void *)chipsharp_task_stack);
    int code = (int)chipsharp_entry();
    printf("[idf] the program ended (%d): %u collections' stack scans, stack high-water mark %u bytes free\n", code,
        scans, (unsigned)uxTaskGetStackHighWaterMark(NULL));
    chipsharp_idf_report("at the end");
    vTaskDelete(NULL);
}

void chipsharp_start_task(void)
{
    chipsharp_idf_report("app_main");
    // core 1: ESP-IDF's Wi-Fi task is pinned to core 0 by default (CONFIG_ESP_WIFI_TASK_PINNED_TO_CORE_0)
    chipsharp_task = xTaskCreateStaticPinnedToCore(chipsharp_task_main, "chipsharp", STACK_BYTES, NULL, 5,
        chipsharp_task_stack, &chipsharp_task_tcb, 1);
}

// main 9288525: a program that catches exceptions spills the register windows first (chipsharp_catch.c's try_enter calls this)
void chipsharp_spill_registers(void) { xthal_window_spill(); }

