// ChipSharp.Hardware's Zigbee in a program built with ESP-IDF (the ESP32-C6): the port under the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_zigbee.c, whose top says what each function here is for), over Espressif's Zigbee
// stack on the chip's IEEE 802.15.4 radio.
//
// Sources: esp-zigbee-lib 2.1.1 (setup/tools.json has where it comes from): include/esp_zigbee.h (the start, the loop, its
// lock, the queue of work for the loop), include/ezbee/bdb.h (commissioning: joining and coming back), app_signals.h (what the
// stack says happened), secur.h (the install code), nwk.h, zha.h (the standard devices), zcl/zcl_common.h and
// zcl/zcl_general_cmd.h (values and reports). Espressif's two examples, esp-zigbee-sdk's on_off_light and temperature_sensor,
// have the order of the start.
//
// The stack runs in a task of its own, from the start to the stop, above the program's (TASK_PRIORITY): a program that never
// waits does not hold the network up. It has one lock, a mutex the same task may take again: the stack holds it while it
// works, so everything here that the stack calls (signal, action, commission) has it already, and the program takes it before
// it touches the stack. Every start makes the stack anew and every stop takes it down: a role is fixed from its start on, and
// the stack's memory is the program's while the radio is off.
//
// The code and the keys: CreateCode's bytes come from the chip's random number generator, which is truly random while a radio
// is on (ESP-IDF v6.1.1, docs/en/api-reference/system/random.rst), so chipsharp_zigbee_port_random has it on. An install code
// is given to the stack for the one start and forgotten here. What the board keeps (the network and its keys) is in the
// flash's "nvs" partition, not encrypted, where the radio's calibration data is too.

#include "sdkconfig.h"

#include <stdint.h>
#include <string.h>

#include "esp_err.h"
#include "esp_ieee802154.h"
#include "esp_log.h"
#include "esp_mac.h"
#include "esp_random.h"
#include "esp_timer.h"
#include "esp_zigbee.h"
#include "ezbee/nwk.h"
#include "ezbee/platform/datasets.h"
#include "ezbee/zdo/zdo_nwk_mgmt.h"
#include "ezbee/zha.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "nvs_flash.h"

// 1 in a program that uses Wi-Fi too (EspIdfZigbeeRuntime.cs).
#ifndef CHIPSHARP_ZIGBEE_WIFI
#define CHIPSHARP_ZIGBEE_WIFI 0
#endif

#if CHIPSHARP_ZIGBEE_WIFI
#include "esp_coexist.h"
#endif

// The core's (see its top).
int32_t chipsharp_zigbee_device_count(void);
int32_t chipsharp_zigbee_kind(int32_t device);
int32_t chipsharp_zigbee_value(int32_t device, int32_t attribute);
void chipsharp_zigbee_changed(int32_t now);
void chipsharp_zigbee_refused(void);
void chipsharp_zigbee_set(int32_t device, int32_t attribute, int32_t value);

void chipsharp_zigbee_port_random(uint8_t *data, int32_t count);

/// Stops the program with <message> ("System.InvalidOperationException: ...": espressif_failures.c).
__attribute__((noreturn)) void chipsharp_fail(const char *message);

static const char *const TAG = "chipsharp_zigbee";

// ZigbeeState's numbers, ZigbeeRole's, ZigbeeDevice's and ZigbeeAttribute's.
enum { STATE_OFF, STATE_SEARCHING, STATE_CONNECTED };
enum { ROLE_SLEEPY, ROLE_END_DEVICE, ROLE_ROUTER };
enum { KIND_ON_OFF_LIGHT, KIND_DIMMABLE_LIGHT, KIND_OUTLET, KIND_TEMPERATURE_SENSOR };
enum { ATTRIBUTE_ON_OFF, ATTRIBUTE_LEVEL, ATTRIBUTE_TEMPERATURE };

#define LEVEL_MAXIMUM 254 // the core's; 255 is no level

// where the stack keeps the network
#define STORAGE "nvs"

#define TASK_STACK 6144 // bytes; Espressif's examples give theirs 4096
#define TASK_PRIORITY 6 // the program's is 5, lwIP's 18, Wi-Fi's 23

// how long a wait lets the stack run
#define WAIT_MS 5

// how long the announcement after a join takes with its repeats (a broadcast; after 1000 ms its memory was still in use), and
// how long Leave waits at most for what is on its way
#define ANNOUNCE_MS 2000
#define SETTLE_MS 3000

// how long Forget waits until the network heard that the board goes
#define FORGET_MS 3000

// the time between two tries to find a network: short at first, then longer, so that a board whose network is gone for good
// does not keep the air busy
#define RETRY_MS 1000
#define RETRY_LATER_MS 15000
#define RETRIES_SOON 20

// how often an end device asks its parent for messages, and how many failures how close to each other mean that it is gone
#define KEEP_ALIVE_MS 3000
#define FAILURES 3
#define FAILURES_WITHIN_MS 15000

static bool s_running;           // the stack is up and its task runs; the program's task alone changes it
static volatile bool s_network;  // the board keeps a network
static bool s_coded;             // this start has an install code
static bool s_connected;         // as the core was told last
static int s_tries;              // to find a network, since the stack was last connected
static int s_failures;           // of the parent to answer, close to each other
static int64_t s_failed;         // when the last of them was, in milliseconds
static int64_t s_joined;         // when the board got into the network last, in milliseconds
static int s_reports;            // on their way
static SemaphoreHandle_t s_stopped;
static esp_timer_handle_t s_retry;
static ezb_bdb_comm_mode_mask_t s_next; // what the retry starts

// The stack cannot run while the program holds the interrupts off, so what waits for it would wait for ever: the program stops
// with a message instead, as Net's and the Wi-Fi radio's members do (espidf_radio.h). A handler does not come here: chipsharp
// check refuses it.
static void may_wait(void)
{
    unsigned status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    if ((status & 0x8u) == 0 || xPortInIsrContext()) // MIE
    {
        chipsharp_fail("System.InvalidOperationException: Zigbee waits for the radio's software, which it cannot do while "
                       "Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.");
    }
}

// A step of the start. A failed one is the board's or the build's fault, and no member of Zigbee could work after it.
static void must(const char *step, esp_err_t err)
{
    if (err != ESP_OK)
    {
        ESP_LOGE(TAG, "%s: %s", step, esp_err_to_name(err));
        chipsharp_fail("System.InvalidOperationException: Zigbee could not start the board's radio; the line above says which "
                       "step of it failed.");
    }
}

// ---- What the stack calls, in its own task, its lock held ---------------------------------------------------------------

// Starts <mode> (what the board does next to get into a network), or tries again later when the stack does not take it now.
static void commission(void *mode);

static void again(ezb_bdb_comm_mode_mask_t mode)
{
    s_next = mode;
    uint64_t wait = s_tries < RETRIES_SOON ? RETRY_MS : RETRY_LATER_MS;
    s_tries++;
    (void)esp_timer_stop(s_retry); // it may not run
    (void)esp_timer_start_once(s_retry, wait * 1000);
}

static void commission(void *mode)
{
    ezb_bdb_comm_mode_mask_t wanted = (ezb_bdb_comm_mode_mask_t)(uintptr_t)mode;
    if (ezb_bdb_start_top_level_commissioning(wanted) != EZB_ERR_NONE)
    {
        again(wanted);
    }
}

// esp_timer's task: hands the retry to the stack's.
static void retry(void *unused)
{
    (void)unused;
    (void)esp_zigbee_task_queue_post(commission, (void *)(uintptr_t)s_next);
}

// An end device's parent is out of reach: another way into the network, or back to the same once it is there again. The stack
// looks for one only when it is not in the network, so the board tells itself to leave and come back, as a coordinator may
// tell it to (Zigbee's Mgmt_Leave_req with Rejoin): the DEVICE_REBOOT signal says what came of it, and again() goes on.
static void lost(void)
{
    if (s_connected)
    {
        s_connected = false;
        chipsharp_zigbee_changed(STATE_SEARCHING);
        ezb_zdo_nwk_mgmt_leave_req_t leave = { .dst_nwk_addr = ezb_nwk_get_short_address(), .field = { .rejoin = true } };
        ezb_nwk_get_extended_address(&leave.field.device_addr);
        if (ezb_zdo_nwk_mgmt_leave_req(&leave) != EZB_ERR_NONE)
        {
            s_connected = true; // no memory for it now: the next failure tries again
        }
    }
}

// The parent did not answer the device's question for messages, which it asks every few seconds (KEEP_ALIVE_MS), after the
// radio's own repeats. The stack goes on asking and does not say that the parent is gone (its PARENT_LOST signal did not come
// in 400 s without one), so a few such failures close to each other say it here; one alone is a disturbed moment.
static void unanswered(void)
{
    int64_t now = esp_timer_get_time() / 1000;
    s_failures = now - s_failed < FAILURES_WITHIN_MS ? s_failures + 1 : 1;
    s_failed = now;
    if (s_failures >= FAILURES)
    {
        lost();
    }
}

// A report of this board arrived, or did not.
static void reported(ezb_zcl_cmd_cnf_t *confirmed, void *unused)
{
    (void)confirmed;
    (void)unused;
    __atomic_fetch_sub(&s_reports, 1, __ATOMIC_RELAXED);
}

static void connected(void)
{
    s_joined = esp_timer_get_time() / 1000;
    s_tries = 0;
    s_failures = 0;
    s_connected = true;
    s_network = true;
    chipsharp_zigbee_changed(STATE_CONNECTED);
}

// What happened to the board and its network (app_signals.h).
static bool signal(const ezb_app_signal_t *signal)
{
    const void *with = ezb_app_signal_get_params(signal);
    switch (ezb_app_signal_get_type(signal))
    {
        case EZB_ZDO_SIGNAL_SKIP_STARTUP: // the stack is ready
            commission((void *)(uintptr_t)EZB_BDB_MODE_INITIALIZATION);
            return true;

        case EZB_BDB_SIGNAL_DEVICE_FIRST_START: // the board keeps no network: into a new one
            commission((void *)(uintptr_t)EZB_BDB_MODE_NETWORK_STEERING);
            return true;

        case EZB_BDB_SIGNAL_DEVICE_REBOOT: // back in the one it keeps, or not
            if (((const ezb_bdb_signal_simple_params_t *)with)->status == EZB_BDB_STATUS_SUCCESS)
            {
                connected();
            }
            else
            {
                again(EZB_BDB_MODE_INITIALIZATION);
            }

            return true;

        case EZB_BDB_SIGNAL_STEERING: // into a new one, or not
            if (((const ezb_bdb_signal_simple_params_t *)with)->status == EZB_BDB_STATUS_SUCCESS)
            {
                connected();
            }
            else
            {
                again(EZB_BDB_MODE_NETWORK_STEERING);
            }

            return true;

        case EZB_ZDO_SIGNAL_LEAVE:
            if (((const ezb_zdo_signal_leave_params_t *)with)->leave_type == EZB_ZDO_LEAVE_TYPE_REJOIN)
            {
                s_connected = false; // told to come back at once, which the stack does
                chipsharp_zigbee_changed(STATE_SEARCHING);
            }
            else if (s_network)
            {
                s_connected = false;
                s_network = false; // removed, or it left (Forget)
                chipsharp_zigbee_changed(STATE_OFF);
            }
            else if (s_coded)
            {
                chipsharp_zigbee_refused(); // a network let it in and gave it no key it can read, as it has another code
            }
            else
            {
                again(EZB_BDB_MODE_NETWORK_STEERING); // the same without a code: a network that wants one
            }

            return true;

        case EZB_ZDO_SIGNAL_PARENT_LOST:
            lost();
            return true;

        case EZB_NWK_SIGNAL_NETWORK_STATUS:
            if (((const ezb_nwk_signal_network_status_params_t *)with)->status == EZB_NWK_NETWORK_STATUS_PARENT_LINK_FAILURE)
            {
                unanswered();
            }

            return true;

        default:
            return false;
    }
}

// The network changed a value of a device of this board: device n is the stack's endpoint n.
static void action(ezb_zcl_core_action_callback_id_t id, void *message)
{
    if (id != EZB_ZCL_CORE_SET_ATTR_VALUE_CB_ID)
    {
        return;
    }

    const ezb_zcl_set_attr_value_message_t *set = message;
    const ezb_zcl_attribute_t *attribute = &set->in.attribute;
    if (set->info.status != EZB_ZCL_STATUS_SUCCESS || set->info.cluster_role != EZB_ZCL_CLUSTER_SERVER
        || attribute->data.value == NULL || attribute->data.size == 0)
    {
        return;
    }

    uint8_t value = *(const uint8_t *)attribute->data.value;
    if (set->info.cluster_id == EZB_ZCL_CLUSTER_ID_ON_OFF && attribute->id == EZB_ZCL_ATTR_ON_OFF_ON_OFF_ID)
    {
        chipsharp_zigbee_set(set->info.dst_ep, ATTRIBUTE_ON_OFF, value != 0);
    }
    else if (set->info.cluster_id == EZB_ZCL_CLUSTER_ID_LEVEL && attribute->id == EZB_ZCL_ATTR_LEVEL_CURRENT_LEVEL_ID
        && value <= LEVEL_MAXIMUM)
    {
        chipsharp_zigbee_set(set->info.dst_ep, ATTRIBUTE_LEVEL, value);
    }
}

// ---- The stack's life ---------------------------------------------------------------------------------------------------

static void task(void *unused)
{
    (void)unused;
    (void)esp_zigbee_launch_mainloop(); // until esp_zigbee_stop
    xSemaphoreGive(s_stopped);
    vTaskDelete(NULL);
}

static ezb_nwk_device_type_t type_of(int32_t role)
{
    return role == ROLE_ROUTER ? EZB_NWK_DEVICE_TYPE_ROUTER : EZB_NWK_DEVICE_TYPE_END_DEVICE;
}

// The stack in memory, with what the board keeps, not yet running.
static void up(int32_t role, bool coded)
{
    esp_zigbee_config_t config = {
        .device_config = {
            .device_type = type_of(role),
            .install_code_policy = coded,
        },
        .platform_config = {
            .storage_partition_name = STORAGE,
            .radio_config = { .radio_mode = ESP_ZIGBEE_RADIO_MODE_NATIVE },
        },
    };
    if (role == ROLE_ROUTER)
    {
        config.device_config.zczr_config.max_children = 10;
    }
    else
    {
        // how often it asks its parent for messages, and after how long without a question the parent gives it up
        config.device_config.zed_config.keep_alive = KEEP_ALIVE_MS;
        config.device_config.zed_config.ed_timeout = EZB_NWK_ED_TIMEOUT_2MIN;
    }

    must("esp_zigbee_init", esp_zigbee_init(&config));
}

// One device of the board as the stack describes it, with the values the core has.
static ezb_af_ep_desc_t described(int32_t device, uint8_t power)
{
    switch (chipsharp_zigbee_kind(device))
    {
        case KIND_DIMMABLE_LIGHT:
        {
            ezb_zha_dimmable_light_config_t light = EZB_ZHA_DIMMABLE_LIGHT_CONFIG();
            light.basic_cfg.power_source = power;
            light.on_off_cfg.on_off = chipsharp_zigbee_value(device, ATTRIBUTE_ON_OFF) != 0;
            light.level_cfg.current_level = (uint8_t)chipsharp_zigbee_value(device, ATTRIBUTE_LEVEL);
            return ezb_zha_create_dimmable_light((uint8_t)device, &light);
        }

        case KIND_TEMPERATURE_SENSOR:
        {
            ezb_zha_temperature_sensor_config_t sensor = EZB_ZHA_TEMPERATURE_SENSOR_CONFIG();
            sensor.basic_cfg.power_source = power;
            sensor.temp_meas_cfg.measured_value = (int16_t)chipsharp_zigbee_value(device, ATTRIBUTE_TEMPERATURE);
            sensor.temp_meas_cfg.min_measured_value = -27315; // Zigbee.Report's own limits
            sensor.temp_meas_cfg.max_measured_value = 32767;
            return ezb_zha_create_temperature_sensor((uint8_t)device, &sensor);
        }

        case KIND_OUTLET:
        {
            ezb_zha_mains_power_outlet_config_t outlet = EZB_ZHA_MAINS_POWER_OUTLET_CONFIG();
            outlet.basic_cfg.power_source = power;
            outlet.on_off_cfg.on_off = chipsharp_zigbee_value(device, ATTRIBUTE_ON_OFF) != 0;
            return ezb_zha_create_mains_power_outlet((uint8_t)device, &outlet);
        }

        default:
        {
            ezb_zha_on_off_light_config_t light = EZB_ZHA_ON_OFF_LIGHT_CONFIG();
            light.basic_cfg.power_source = power;
            light.on_off_cfg.on_off = chipsharp_zigbee_value(device, ATTRIBUTE_ON_OFF) != 0;
            return ezb_zha_create_on_off_light((uint8_t)device, &light);
        }
    }
}

// The board's devices, for the stack to answer the network's questions with.
static void describe(int32_t role)
{
    uint8_t power = role == ROLE_SLEEPY ? EZB_ZCL_BASIC_POWER_SOURCE_BATTERY : EZB_ZCL_BASIC_POWER_SOURCE_DC_SOURCE;
    ezb_af_device_desc_t board = ezb_af_create_device_desc();
    for (int32_t device = 1; device <= chipsharp_zigbee_device_count(); device++)
    {
        ezb_af_ep_desc_t one = described(device, power);
        ezb_zcl_cluster_desc_t basic =
            ezb_af_endpoint_get_cluster_desc(one, EZB_ZCL_CLUSTER_ID_BASIC, EZB_ZCL_CLUSTER_SERVER);

        // Zigbee's texts start with their length
        must("the device's maker", ezb_zcl_basic_cluster_desc_add_attr(basic, EZB_ZCL_ATTR_BASIC_MANUFACTURER_NAME_ID,
            "\x09" "ChipSharp"));
        must("the device's model", ezb_zcl_basic_cluster_desc_add_attr(basic, EZB_ZCL_ATTR_BASIC_MODEL_IDENTIFIER_ID,
            "\x0C" "Zigbee board"));
        must("the device", ezb_af_device_add_endpoint_desc(board, one));
    }

    must("the devices", ezb_af_device_desc_register(board));
}

// What the board said last goes out before the radio is off, so that Leave right after Report does not lose the report: its
// own reports, and the announcement that the stack sends after each join (it does not give back that one's memory when it is
// stopped before: 48 bytes each time, seen with ESP-IDF's heap trace).
static void settle(void)
{
    int64_t start = esp_timer_get_time() / 1000;
    for (;;)
    {
        int64_t now = esp_timer_get_time() / 1000;
        bool done = __atomic_load_n(&s_reports, __ATOMIC_RELAXED) == 0 && now - s_joined >= ANNOUNCE_MS;
        if (!s_connected || done || now - start >= SETTLE_MS)
        {
            return;
        }

        vTaskDelay(pdMS_TO_TICKS(WAIT_MS));
    }
}

static void leave(void)
{
    if (s_running)
    {
        settle();
        s_running = false;
        must("esp_zigbee_stop", esp_zigbee_stop());
        xSemaphoreTake(s_stopped, portMAX_DELAY);
        (void)esp_timer_stop(s_retry); // after the last signal that could start it, and before the queue it posts to is gone
        must("esp_zigbee_deinit", esp_zigbee_deinit());
    }

    chipsharp_zigbee_changed(STATE_OFF);
}

// Whether the board keeps a network, which the stack knows once it has read what it keeps; with <erase> it does not from here
// on. Only while the stack is down.
static bool keeps(bool erase)
{
    up(ROLE_END_DEVICE, false);
    must("esp_zigbee_start", esp_zigbee_start(false));
    bool network = !ezb_bdb_is_factory_new();
    if (network && erase)
    {
        ezb_plat_datasets_wipe();
    }

    must("esp_zigbee_deinit", esp_zigbee_deinit());
    return network && !erase;
}

// ---- The port -------------------------------------------------------------------------------------------------------------

void chipsharp_zigbee_port_begin(void)
{
    may_wait();

    // the flash's settings: the stack's and the radio's calibration. A partition of an older format, or full, is started
    // afresh, as every ESP-IDF example does (espidf_wifi.c too)
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        must("nvs_flash_erase", nvs_flash_erase());
        err = nvs_flash_init();
    }

    must("nvs_flash_init", err);

    static StaticSemaphore_t stopped;
    s_stopped = xSemaphoreCreateBinaryStatic(&stopped);
    must("esp_timer_create", esp_timer_create(&(esp_timer_create_args_t){ .callback = retry, .name = "zigbee" }, &s_retry));

#if CHIPSHARP_ZIGBEE_WIFI
    // Wi-Fi and Zigbee take turns on the one radio (ESP-IDF's examples/zigbee/esp_zigbee_gateway asks for it the same way)
    must("esp_coex_wifi_i154_enable", esp_coex_wifi_i154_enable());
#endif

    s_network = keeps(false);
}

void chipsharp_zigbee_port_poll(void)
{
}

void chipsharp_zigbee_port_wait(void)
{
    may_wait();
    vTaskDelay(pdMS_TO_TICKS(WAIT_MS));
}

uint32_t chipsharp_zigbee_port_now(void)
{
    return (uint32_t)(esp_timer_get_time() / 1000);
}

int32_t chipsharp_zigbee_port_has_network(void)
{
    return s_network;
}

int32_t chipsharp_zigbee_port_start(int32_t role, const uint8_t *code, int32_t count)
{
    may_wait();
    s_coded = count != 0;
    uint8_t nobodys[16];
    if (s_coded)
    {
        chipsharp_zigbee_port_random(nobodys, sizeof nobodys); // before the start: it has the radio on for itself
    }

    s_connected = false;
    s_reports = 0;
    s_tries = 0;
    up(role, s_coded);
    ezb_aps_secur_enable_distributed_security(false); // a network with a coordinator, as Espressif's examples say
    if (s_coded)
    {
        ezb_secur_ic_type_t type = count == 8 ? EZB_SECUR_IC_TYPE_48 : count == 10 ? EZB_SECUR_IC_TYPE_64
            : count == 14 ? EZB_SECUR_IC_TYPE_96 : EZB_SECUR_IC_TYPE_128;
        must("ezb_secur_ic_set", ezb_secur_ic_set(type, code));

        // Only a network that knows the code may let the board in. By itself the stack also takes the network's key in the two
        // ways that need no code, from any network that is open: under the key that everyone knows, so that whoever listens has
        // the network's key too, and by a key exchange that asks for no code. So a key that nobody knows takes the first's
        // place, and the exchanges are off, which leaves the network's key encrypted with the code's own
        ezb_secur_set_global_link_key(nobodys);
        ezb_secur_set_kn_method_enabled(EZB_SECUR_KN_METHOD_ECSPEKE_CURVE25519_AESMMO, false);
        ezb_secur_set_kn_method_enabled(EZB_SECUR_KN_METHOD_ECSPEKE_CURVE25519_SHA256, false);
    }

    describe(role);
    ezb_zcl_core_action_handler_register(action);
    must("ezb_app_signal_add_handler", ezb_app_signal_add_handler(signal));
    must("esp_zigbee_start", esp_zigbee_start(false));

    // The start has read what the board keeps, the role it had among it, which is the program's to choose anew. A router that
    // was none before then has to join again, as an end device always does, for the network to know what it is now
    ezb_nwk_device_type_t type = type_of(role);
    if (ezb_nwk_get_device_type() != type)
    {
        must("ezb_nwk_set_device_type", esp_zigbee_err_to_esp(ezb_nwk_set_device_type(type)));
        ezb_bdb_set_router_rejoin_required(true);
    }

    ezb_nwk_set_rx_on_when_idle(role != ROLE_SLEEPY);
    chipsharp_zigbee_changed(STATE_SEARCHING);
    if (xTaskCreate(task, "zigbee", TASK_STACK, NULL, TASK_PRIORITY, NULL) != pdPASS)
    {
        must("esp_zigbee_deinit", esp_zigbee_deinit());
        chipsharp_zigbee_changed(STATE_OFF);
        return 0;
    }

    s_running = true;
    return 1;
}

void chipsharp_zigbee_port_stop(void)
{
    may_wait();
    leave();
}

void chipsharp_zigbee_port_forget(void)
{
    may_wait();
    if (s_running)
    {
        // the stack tells the network, and forgets it: its LEAVE signal says when (signal)
        (void)esp_zigbee_lock_acquire(portMAX_DELAY);
        ezb_bdb_reset_via_local_action();
        esp_zigbee_lock_release();
        for (int waited = 0; s_network && waited < FORGET_MS; waited += WAIT_MS)
        {
            vTaskDelay(pdMS_TO_TICKS(WAIT_MS));
        }

        leave();
    }

    // out of its reach, or with the radio off, nobody can be told
    s_network = keeps(true);
}

int32_t chipsharp_zigbee_port_report(int32_t device, int32_t attribute, int32_t value, int32_t send)
{
    if (!s_running)
    {
        return 1;
    }

    static const uint16_t clusters[] = {
        EZB_ZCL_CLUSTER_ID_ON_OFF, EZB_ZCL_CLUSTER_ID_LEVEL, EZB_ZCL_CLUSTER_ID_TEMPERATURE_MEASUREMENT,
    };
    static const uint16_t attributes[] = {
        EZB_ZCL_ATTR_ON_OFF_ON_OFF_ID, EZB_ZCL_ATTR_LEVEL_CURRENT_LEVEL_ID,
        EZB_ZCL_ATTR_TEMPERATURE_MEASUREMENT_MEASURED_VALUE_ID,
    };
    int16_t data = (int16_t)value; // OnOff and Level are its first byte
    (void)ezb_zcl_set_attr_value((uint8_t)device, clusters[attribute], EZB_ZCL_CLUSTER_SERVER, attributes[attribute],
        EZB_ZCL_STD_MANUF_CODE, &data, false);
    if (!send)
    {
        return 1;
    }

    // to the coordinator, whose short address is always 0 and whose application is on endpoint 1
    ezb_zcl_report_attr_cmd_t report = {
        .cmd_ctrl = {
            .dst_addr = { .addr_mode = EZB_ADDR_MODE_SHORT, .u = { .short_addr = 0 } },
            .dst_ep = 1,
            .src_ep = (uint8_t)device,
            .cluster_id = clusters[attribute],
            .fc = { .direction = EZB_ZCL_CMD_DIRECTION_TO_CLI },
            .cnf_ctx = { .cb = reported },
        },
        .payload = { .attr_id = attributes[attribute] },
    };
    __atomic_fetch_add(&s_reports, 1, __ATOMIC_RELAXED);
    if (ezb_zcl_report_attr_cmd_req(&report) != EZB_ERR_NONE)
    {
        __atomic_fetch_sub(&s_reports, 1, __ATOMIC_RELAXED);
        return 0;
    }

    return 1;
}

void chipsharp_zigbee_port_random(uint8_t *data, int32_t count)
{
    // the radio is what makes the generator's numbers truly random (see the top)
    if (!s_running)
    {
        must("esp_ieee802154_enable", esp_ieee802154_enable());
    }

    esp_fill_random(data, (size_t)count);
    if (!s_running)
    {
        must("esp_ieee802154_disable", esp_ieee802154_disable());
    }
}

void chipsharp_zigbee_port_address(uint8_t *data)
{
    must("esp_read_mac", esp_read_mac(data, ESP_MAC_IEEE802154));
}

void chipsharp_zigbee_port_lock(void)
{
    may_wait();
    if (s_running)
    {
        (void)esp_zigbee_lock_acquire(portMAX_DELAY);
    }
}

void chipsharp_zigbee_port_unlock(void)
{
    if (s_running)
    {
        esp_zigbee_lock_release();
    }
}
