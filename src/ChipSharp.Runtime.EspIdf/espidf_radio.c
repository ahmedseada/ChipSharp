// The chip's one Wi-Fi radio shared by the station, the access point and ESP-NOW (espidf_radio.h says who uses this file
// and why): the only file of a program that uses WifiAccessPoint or EspNow that starts ESP-IDF's Wi-Fi driver, sets its
// mode, stops it and gives its memory back.
//
// Sources: ESP-IDF v6.1.1, components/esp_wifi/include/esp_wifi.h (esp_wifi_init, line 410; esp_wifi_set_mode, line 438;
// esp_wifi_start, lines 453-467, "If mode is WIFI_MODE_APSTA, it creates soft-AP and station control block and starts
// soft-AP and station"; esp_wifi_stop, lines 470-480; esp_wifi_deinit, lines 413-422, "Free all resource allocated in
// esp_wifi_init"; esp_wifi_set_config, line 1055, "can be called only when specified interface is enabled") and
// src/wifi_init.c (esp_wifi_init twice is ESP_ERR_INVALID_STATE, lines 374-377; esp_wifi_deinit of a driver not stopped
// ESP_ERR_WIFI_NOT_STOPPED, lines 208-211; no call of esp_netif, which only an interface with an IP stack needs, so
// ESP-NOW alone has none); docs/en/api-guides/wifi-driver/overview.rst (the modes, lines 403-420).
//
// The mode follows who uses the radio: the station or ESP-NOW alone WIFI_MODE_STA, the access point alone WIFI_MODE_AP,
// both WIFI_MODE_APSTA. When the driver runs already, esp_wifi_set_mode starts the interface it adds and stops the one it
// takes away, each with its event (WIFI_EVENT_AP_START, WIFI_EVENT_AP_STOP, ...), and leaves the other alone. ESP-IDF's
// guide says that of esp_wifi_start and esp_wifi_stop only (overview.rst, lines 267-275 and 342-350), so only a board
// shows it; the waits for those events all end.
//
// The time a start may take: esp_wifi_start waits for the PHY's calibration, which QEMU's ESP32-S3, having no radio, never
// ends (the Wi-Fi study, 2.8), and it takes no time limit. (QEMU's ESP32 has not even the PHY's clock bits: ESP-IDF stops
// the chip there with an assertion of its own, components/esp_phy/src/phy_init.c, line 294, as for Wifi.) So it runs in a task of its own, waited for START_MS at most: past that
// the start failed (ESP_ERR_TIMEOUT), and the radio is left alone until the chip restarts: esp_wifi_start holds the
// driver's lock, so every other call of the driver would wait as long as it does (seen in QEMU). Should that start end
// late after all, the task stops the driver again.
//
// What stays after everybody stopped: ESP-IDF's event loop and its task, NVS, and lwIP's task once a network interface
// was made (esp_netif_deinit is not supported: components/esp_netif/lwip/esp_netif_lwip.c, lines 610-624). The driver's
// buffers and its task go (esp_wifi_deinit).
//
// Threads: the program's task alone calls these functions.
#include "espidf_radio.h"

#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

int chipsharp_radio_can_wait(void)
{
#if defined(__XTENSA__)
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    unsigned int level = ps & 0xfu;
#elif defined(__riscv)
    unsigned int status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    unsigned int level = (status & 0x8u) == 0; // mstatus.MIE off: the interrupts held off
#else
    unsigned int level = 0;
#endif
    return !xPortInIsrContext() && level == 0 && xTaskGetSchedulerState() == taskSCHEDULER_RUNNING;
}

#if CHIPSHARP_NET_wifi

#include "freertos/semphr.h"
#include "esp_event.h"
#include "esp_log.h"
#include "nvs_flash.h"

static const char *const TAG = "chipsharp_radio";

// the longest a start may take: a first start calibrates the PHY whole, well under a second (esp_phy)
#define START_MS 10000
// the start's task: esp_wifi_start hands the work to the driver's own task and waits, as from ESP-IDF's main task, whose
// stack is 3,584 bytes (esp_system/Kconfig, ESP_MAIN_TASK_STACK_SIZE)
#define START_STACK 4096
// the longest the event loop's queue may stay full
#define POST_MS 1000
// how often an interface is asked to go down before ESP-IDF's refusal is believed, and the pause between
#define MODE_TRIES 5
#define MODE_PAUSE_MS 20

static unsigned users;   // who uses the radio: RADIO_STATION, RADIO_POINT, RADIO_NOW
static uint8_t there;    // esp_wifi_init was done, and not undone since
static uint8_t running;  // esp_wifi_start was done, and esp_wifi_stop not since
static uint8_t dead;     // a start did not end in START_MS

static portMUX_TYPE start_lock = portMUX_INITIALIZER_UNLOCKED;
static StaticSemaphore_t start_done_memory;
static SemaphoreHandle_t start_done;
static esp_err_t start_result; // under start_lock, with the two below
static uint8_t start_ended;
static uint8_t start_given_up;

int chipsharp_radio_ok(const char *what, esp_err_t err)
{
    if (err == ESP_OK)
    {
        return 1;
    }

    ESP_LOGW(TAG, "%s: %s", what, esp_err_to_name(err));
    return 0;
}

int chipsharp_radio_uses(unsigned user)
{
    return (users & user) != 0;
}

int chipsharp_radio_dead(void)
{
    return dead;
}

// Whole periods of configTICK_RATE_HZ rounded up, and one more, as the period now in has begun before now
// (espidf_wifi.c's ticks_for).
uint64_t chipsharp_radio_ticks(int64_t milliseconds)
{
    return ((uint64_t)milliseconds * configTICK_RATE_HZ + 999) / 1000 + 1;
}

// In pieces of less than portMAX_DELAY, which is "for ever" (espidf_wifi.c's wait_ticks).
int chipsharp_radio_wait(EventGroupHandle_t group, EventBits_t bits, uint64_t ticks)
{
    while (ticks > 0)
    {
        TickType_t piece = ticks >= (uint64_t)portMAX_DELAY ? portMAX_DELAY - 1 : (TickType_t)ticks;
        TickType_t before = xTaskGetTickCount();
        if ((xEventGroupWaitBits(group, bits, pdFALSE, pdTRUE, piece) & bits) == bits)
        {
            return 1;
        }

        TickType_t waited = xTaskGetTickCount() - before;
        ticks -= waited < ticks ? waited : ticks;
    }

    return (xEventGroupGetBits(group) & bits) == bits;
}

esp_err_t chipsharp_radio_init(void)
{
    if (dead)
    {
        return ESP_ERR_TIMEOUT;
    }

    if (there)
    {
        return ESP_OK;
    }

    esp_err_t err = esp_event_loop_create_default();
    if (err != ESP_OK && err != ESP_ERR_INVALID_STATE) // INVALID_STATE: it is there already
    {
        return err;
    }

    // NVS for the PHY's calibration data, as espidf_wifi.c's start has it (ESP-IDF's examples do so)
    err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        nvs_flash_erase();
        err = nvs_flash_init();
    }

    if (err != ESP_OK)
    {
        return err;
    }

    wifi_init_config_t config = WIFI_INIT_CONFIG_DEFAULT();
    err = esp_wifi_init(&config);
    if (err != ESP_OK)
    {
        return err; // it undid its own steps (wifi_init.c's _deinit)
    }

    // names and passwords stay in RAM (sdkconfig.wifi turns Wi-Fi's NVS off too)
    err = esp_wifi_set_storage(WIFI_STORAGE_RAM);
    if (err != ESP_OK)
    {
        esp_wifi_deinit();
        return err;
    }

    there = 1;
    if (chipsharp_access_point_lock != NULL)
    {
        chipsharp_access_point_lock();
    }

    return ESP_OK;
}

static void start_task(void *argument)
{
    (void)argument;
    esp_err_t err = esp_wifi_start();
    portENTER_CRITICAL(&start_lock);
    int late = start_given_up;
    start_result = err;
    start_ended = 1;
    portEXIT_CRITICAL(&start_lock);
    if (!late)
    {
        xSemaphoreGive(start_done);
    }
    else if (err == ESP_OK)
    {
        esp_wifi_stop(); // the program was told that the start failed: nothing goes on the air behind its back
    }

    vTaskDelete(NULL);
}

// esp_wifi_start, waited for START_MS at most (see the top).
static esp_err_t start(void)
{
    if (start_done == NULL)
    {
        start_done = xSemaphoreCreateBinaryStatic(&start_done_memory);
    }

    start_ended = 0;
    start_given_up = 0;
    if (xTaskCreatePinnedToCore(start_task, "wifi_start", START_STACK, NULL, uxTaskPriorityGet(NULL), NULL,
            xPortGetCoreID()) != pdPASS)
    {
        return ESP_ERR_NO_MEM;
    }

    // until it ended or the time is over, whatever the semaphore says: one a start before gave late only wakes this
    TickType_t began = xTaskGetTickCount();
    TickType_t most = (TickType_t)chipsharp_radio_ticks(START_MS);
    int ended;
    int over;
    esp_err_t err;
    do
    {
        TickType_t spent = xTaskGetTickCount() - began;
        over = spent >= most;
        if (!over)
        {
            xSemaphoreTake(start_done, most - spent);
        }

        portENTER_CRITICAL(&start_lock);
        ended = start_ended;
        start_given_up = over && !ended;
        err = start_result;
        portEXIT_CRITICAL(&start_lock);
    } while (!ended && !over);

    if (!ended)
    {
        dead = 1;
        ESP_LOGW(TAG, "esp_wifi_start has not ended in %d s: the radio stays off until the chip restarts (QEMU has no "
            "radio, and never ends it)", START_MS / 1000);
        return ESP_ERR_TIMEOUT;
    }

    if (err == ESP_OK)
    {
        running = 1;
    }

    return err;
}

// The running driver's mode set, tried MODE_TRIES times: a mode that takes an interface away needs no memory, and a refusal
// would leave the access point on the air after the program stopped it. ESP-IDF's last answer.
static esp_err_t set_mode(wifi_mode_t mode)
{
    esp_err_t err = esp_wifi_set_mode(mode);
    for (int i = 1; err != ESP_OK && i < MODE_TRIES; i++)
    {
        vTaskDelay(pdMS_TO_TICKS(MODE_PAUSE_MS));
        err = esp_wifi_set_mode(mode);
    }

    return err;
}

static wifi_mode_t mode_of(unsigned who)
{
    int station = (who & (RADIO_STATION | RADIO_NOW)) != 0;
    int point = (who & RADIO_POINT) != 0;
    return station ? point ? WIFI_MODE_APSTA : WIFI_MODE_STA : point ? WIFI_MODE_AP : WIFI_MODE_NULL;
}

esp_err_t chipsharp_radio_add(unsigned user, wifi_config_t *point)
{
    if (dead)
    {
        return ESP_ERR_TIMEOUT;
    }

    wifi_mode_t before = mode_of(users);
    wifi_mode_t after = mode_of(users | user);
    esp_err_t err = after == before ? ESP_OK : esp_wifi_set_mode(after);
    if (err == ESP_OK && point != NULL)
    {
        err = esp_wifi_set_config(WIFI_IF_AP, point);
    }

    if (err == ESP_OK && !running)
    {
        err = start();
    }
    else if (err == ESP_OK && user == RADIO_STATION && after == before)
    {
        // the station's interface is up already, for ESP-NOW, which has no network interface: its start, whose event
        // esp_netif's station takes the interface up at (wifi_default.c, wifi_default_action_sta_start, lines 78-83), was
        // before Wifi made that. So it is told again: ESP-IDF's event, for ESP-IDF's handler
        err = esp_event_post(WIFI_EVENT, WIFI_EVENT_STA_START, NULL, 0, pdMS_TO_TICKS(POST_MS));
    }

    if (err == ESP_OK)
    {
        users |= user;
    }
    else if (running && after != before)
    {
        chipsharp_radio_ok("esp_wifi_set_mode", set_mode(before)); // as it was
    }

    return err;
}

int chipsharp_radio_remove(unsigned user)
{
    if ((users & user) == 0)
    {
        return 0;
    }

    wifi_mode_t before = mode_of(users);
    users &= ~user;
    wifi_mode_t after = mode_of(users);
    if (users == 0)
    {
        if (!chipsharp_radio_ok("esp_wifi_stop", esp_wifi_stop()))
        {
            return 0;
        }

        running = 0;
        return 1;
    }

    return after != before && chipsharp_radio_ok("esp_wifi_set_mode", set_mode(after));
}

void chipsharp_radio_release(void)
{
    if (there && !running && !dead && users == 0 && chipsharp_radio_ok("esp_wifi_deinit", esp_wifi_deinit()))
    {
        there = 0;
    }
}

#endif
