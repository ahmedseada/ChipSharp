// ChipSharp.Hardware's ThreadNetwork in a program built with ESP-IDF (the ESP32-C6): what the port over OpenThread
// (src/ChipSharp.Runtime.Shared/chipsharp_thread_openthread.c, whose top says what each function here is for) needs of the
// chip: its IEEE 802.15.4 radio with ESP-IDF's OpenThread on it, started, locked and waited for.
//
// Sources: ESP-IDF v6.1.1, components/openthread: include/esp_openthread.h (esp_openthread_start), src/esp_openthread.cpp
// (it makes OpenThread's task and comes back when OpenThread is there), include/esp_openthread_lock.h (a mutex the same task
// may take again), src/esp_openthread_platform.cpp (the loop, which sleeps up to 10 seconds until one of its two event
// descriptors wakes it: src/esp_openthread_task_queue.c's, which otTaskletsSignalPending writes, and
// src/port/esp_openthread_radio.c's); examples/openthread/ot_cli/main/esp_ot_cli.c (the order of the start).
//
// One core: OpenThread's task runs above the program's (sdkconfig.thread), so a program that never waits does not hold the
// network up; while the program has the lock, OpenThread waits for it, and FreeRTOS lends the program OpenThread's priority
// so that nothing between them runs first (a mutex, not a semaphore). Interrupts.Off stops the radio's interrupt too: a
// message that comes then is sent again by the other board, a few times.
//
// The keys: ThreadNetwork.Create's come from the chip's random number generator (src/port/esp_openthread_radio.c,
// otPlatEntropyGet), which is truly random while the radio is on (docs/en/api-reference/system/random.rst names
// esp_openthread_init); it stays on here, since only a build with light sleep turns it off between messages
// (components/ieee802154/private_include/esp_ieee802154_util.h, IEEE802154_RF_DISABLE).
//
// What the board keeps (the network's credentials) is in the flash's "nvs" partition, not encrypted, where Wi-Fi's
// calibration data is too.

#include "sdkconfig.h"

#include "esp_err.h"
#include "esp_event.h"
#include "esp_log.h"
#include "esp_openthread.h"
#include "esp_openthread_lock.h"
#include "esp_openthread_types.h"
#include "esp_vfs_eventfd.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "nvs_flash.h"

// 1 in a program that uses Wi-Fi too (EspIdfThreadRuntime.cs).
#ifndef CHIPSHARP_THREAD_WIFI
#define CHIPSHARP_THREAD_WIFI 0
#endif

#if CHIPSHARP_THREAD_WIFI
#include "esp_coexist.h"
#endif

// The port's (see its top).
otInstance *chipsharp_openthread_begin(void);
void chipsharp_openthread_lock(void);
void chipsharp_openthread_unlock(void);
void chipsharp_openthread_wait(void);

/// Stops the program with <message> ("System.InvalidOperationException: ...": espressif_failures.c).
__attribute__((noreturn)) void chipsharp_fail(const char *message);

static const char *const TAG = "chipsharp_thread";

// how long a wait lets OpenThread's loop run
#define WAIT_MS 5

// OpenThread's task cannot run while the program holds the interrupts off, so what waits for it would wait for ever: the
// program stops with a message instead, as Net's and the Wi-Fi radio's members do (espidf_radio.h). A handler does not come
// here: chipsharp check refuses it.
static void may_wait(void)
{
    unsigned status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    if ((status & 0x8u) == 0 || xPortInIsrContext()) // MIE
    {
        chipsharp_fail("System.InvalidOperationException: ThreadNetwork waits for Thread's software, which it cannot do while "
                       "Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.");
    }
}

// A step of the start. A failed one is the board's or the build's fault, and no member of ThreadNetwork could work after it.
static void must(const char *step, esp_err_t err)
{
    if (err != ESP_OK)
    {
        ESP_LOGE(TAG, "%s: %s", step, esp_err_to_name(err));
        chipsharp_fail("System.InvalidOperationException: ThreadNetwork could not start the board's Thread radio; the line "
                       "above says which step of ESP-IDF failed.");
    }
}

otInstance *chipsharp_openthread_begin(void)
{
    may_wait();

    // the flash's settings: OpenThread's and the radio's calibration. A partition of an older format, or full, is started
    // afresh, as every ESP-IDF example does (espidf_wifi.c too)
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        must("nvs_flash_erase", nvs_flash_erase());
        err = nvs_flash_init();
    }

    must("nvs_flash_init", err);

    // ESP-IDF's OpenThread posts its changes of role there, and says so in the log each time when there is none
    err = esp_event_loop_create_default();
    must("esp_event_loop_create_default", err == ESP_ERR_INVALID_STATE ? ESP_OK : err); // Wi-Fi made it already

    // the loop's two (see the top)
    esp_vfs_eventfd_config_t descriptors = { .max_fds = 2 };
    must("esp_vfs_eventfd_register", esp_vfs_eventfd_register(&descriptors));

    // OpenThread keeps a pointer to it
    static esp_openthread_config_t config = {
        .platform_config = {
            .radio_config = { .radio_mode = RADIO_MODE_NATIVE },
            .host_config = { .host_connection_mode = HOST_CONNECTION_MODE_NONE },
            .port_config = { .storage_partition_name = "nvs", .netif_queue_size = 10, .task_queue_size = 10 },
        },
    };
    must("esp_openthread_start", esp_openthread_start(&config));

#if CHIPSHARP_THREAD_WIFI
    // Wi-Fi and Thread take turns on the one radio (examples/zigbee/esp_zigbee_gateway and examples/openthread/ot_br, which
    // ask for it beside Wi-Fi only; the first before Wi-Fi starts, the second after)
    must("esp_coex_wifi_i154_enable", esp_coex_wifi_i154_enable());
#endif

    return esp_openthread_get_instance();
}

void chipsharp_openthread_lock(void)
{
    may_wait();
    (void)esp_openthread_lock_acquire(portMAX_DELAY);
}

void chipsharp_openthread_unlock(void)
{
    esp_openthread_lock_release();
}

void chipsharp_openthread_wait(void)
{
    may_wait();
    vTaskDelay(pdMS_TO_TICKS(WAIT_MS));
}
