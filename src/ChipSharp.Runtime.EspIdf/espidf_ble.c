// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"), and on the ESP32-C3,
// C6 and C5 (the runtime "espidf-riscv", Bluetooth LE step 8): Bluetooth LE through
// ESP-IDF's NimBLE host, the radio layer ("port") under the core every radio shares (src/ChipSharp.Runtime.Shared/
// chipsharp_ble.c, which esp-clang compiles with the program; its first comment describes the port's eleven functions),
// in a program that uses ChipSharp.Hardware.Ble or BleSerial (Bluetooth LE step 7). Only such a program has this file and
// the core: it is built with ESP-IDF as a program that uses Wifi is (src/ChipSharp.Abstractions/EspIdfBuild.cs, the
// feature "ble"), its sdkconfig with NimBLE on (sdkconfig.ble), and a program that uses both has Wi-Fi and Bluetooth LE
// side by side through ESP-IDF's coexistence (CONFIG_ESP_COEX_SW_COEXIST_ENABLE: EspIdfXtensaRuntime.Sdkconfig).
//
// Written after ESP-IDF v6.1.1's own NimBLE examples and headers, each named where it is used:
//   examples/bluetooth/nimble/bleprph/main/main.c     the start (nvs_flash_init, nimble_port_init, ble_hs_cfg's sync_cb and
//                                                     reset_cb, nimble_port_freertos_init with a task that runs
//                                                     nimble_port_run), the address (ble_hs_util_ensure_addr,
//                                                     ble_hs_id_infer_auto in sync_cb), advertising (ble_gap_adv_start
//                                                     with BLE_HS_FOREVER) and its restart on BLE_GAP_EVENT_DISCONNECT,
//                                                     BLE_GAP_EVENT_ADV_COMPLETE and a failed BLE_GAP_EVENT_CONNECT
//   examples/bluetooth/nimble/bleprph/main/gatt_svr.c the GATT table (ble_svc_gap_init, ble_svc_gatt_init,
//                                                     ble_gatts_count_cfg, ble_gatts_add_svcs, before the host's task
//                                                     starts), the access callback (os_mbuf_append for a read,
//                                                     OS_MBUF_PKTLEN and ble_hs_mbuf_to_flat for a write,
//                                                     BLE_ATT_ERR_INVALID_ATTR_VALUE_LEN for a value too long)
//   examples/bluetooth/nimble/ble_spp/spp_server/main/main.c
//                                                     notifications from a task of the program's (ble_hs_mbuf_from_flat,
//                                                     ble_gatts_notify_custom), BLE_GAP_EVENT_SUBSCRIBE
//   examples/bluetooth/nimble/bleprph_wifi_coex       NimBLE and Wi-Fi in one app: NVS once for both, each started as
//                                                     alone (espidf_wifi.c's start_once is the same nvs_flash_init)
//   components/bt/host/nimble/nimble/nimble/host/include/host/ble_gap.h, ble_gatt.h, ble_hs.h, ble_hs_hci.h,
//   ble_hs_mbuf.h, ble_uuid.h; nimble/porting/nimble/src/nimble_port.c (nimble_port_init: the controller, BLE only, then
//   the host); nimble/porting/npl/esp-idf/src/nimble_port_freertos.c (the host's task "nimble_host", priority
//   configMAX_PRIORITIES - 4, on CONFIG_BT_NIMBLE_PINNED_TO_CORE, core 0 by default, beside ESP-IDF's Wi-Fi task)
//
//   chipsharp_ble_port_service,      the GATT table, the first time a peripheral starts: each service, then each of its
//   _characteristic                  characteristics, into static definitions (ble_gatt_svc_def, ble_gatt_chr_def, the
//                                    UUIDs as ble_uuid_any_t from the core's bytes, the least significant first, as
//                                    NimBLE keeps them: ble_uuid_init_from_buf); NimBLE keeps pointers to them for good,
//                                    so they are static. Each characteristic's flags from its access (read; write with a
//                                    response and without; notify, whose CCCD NimBLE adds), open to any phone (no _ENC,
//                                    _AUTHEN or _AUTHOR flag), its value handle into val_handles. Registered with the host
//                                    before its task starts (start_stack); after Ble.Stop the table comes again and is
//                                    the same: nothing is added
//   chipsharp_ble_port_advertise     the host started the first time (start_stack), the GAP Device Name a phone reads
//                                    (ble_svc_gap_device_name_set, when it changed: no phone may write it,
//                                    CONFIG_BT_NIMBLE_SVC_GAP_NAME_WRITE off by default), the core's bytes copied, then
//                                    ble_gap_adv_set_data and ble_gap_adv_start every 100 ms (BLE_GAP_ADV_ITVL_MS(100)),
//                                    general discoverable, a beacon non-connectable (BLE_GAP_CONN_MODE_NON), a peripheral
//                                    undirected connectable (BLE_GAP_CONN_MODE_UND); while advertising (a beacon's new
//                                    bytes), ble_gap_adv_set_data alone: ESP-IDF v6.1.1's NimBLE sends HCI's LE Set
//                                    Advertising Data at once whether or not it advertises (ble_gap.c's
//                                    ble_gap_adv_set_data, lines 5476-5504), and the controller "shall use the new data
//                                    in subsequent advertising events" (Bluetooth Core v5.4, Vol 4, Part E, 7.8.7)
//   chipsharp_ble_port_value         nothing: a phone's read comes to the access callback, which reads the core's value
//                                    (chipsharp_ble_value), so NimBLE keeps no copy
//   chipsharp_ble_port_notify        ble_gatts_notify_custom, a notification to the connected phone, once the controller
//                                    has a free ACL buffer (ble_hs_hci_get_avail_pkts: "Applications can use this to
//                                    implement notification throttling") and NimBLE an mbuf (ble_hs_mbuf_from_flat): the
//                                    program's task waits a millisecond at a time meanwhile (pause: asleep, or polling
//                                    the clock with its interrupts off), as ConsolePort.Write waits for room;
//                                    nothing when the phone went since the core looked
//   chipsharp_ble_port_flush         waits until the controller has every ACL buffer back (the count at the host's sync,
//                                    with no phone), its HCI Number Of Completed Packets: every notification sent, or the
//                                    phone went
//   chipsharp_ble_port_stop          no advertising (ble_gap_adv_stop), the phone dropped (ble_gap_terminate) and waited
//                                    for; NimBLE and the controller stay up, quiet (the call that started it starts the
//                                    same advertising again), as the nRF52840's SoftDevice stays enabled
//   gap_event                        NimBLE's GAP events, in the host's task: a phone connected
//                                    (chipsharp_ble_connected; dropped again when Ble.Stop came first), went
//                                    (chipsharp_ble_disconnected, then advertising again by itself unless Ble.Stop came),
//                                    turned a characteristic's notifications on or off (chipsharp_ble_subscribed);
//                                    advertising ended by itself (a reset of the host: started again after its sync)
//   on_access                        a phone's read (chipsharp_ble_value) and write (chipsharp_ble_written; longer than
//                                    the characteristic's maxLength refused with BLE_ATT_ERR_INVALID_ATTR_VALUE_LEN)
//   chipsharp_ble_port_lock, unlock  a spinlock (portENTER_CRITICAL with a portMUX_TYPE): the core's state is changed by the
//                                    program's task on core 1 and NimBLE's host task on core 0
//   chipsharp_ble_port_begin, poll   nothing: the events come in the host's task
//
// The port's own state (connection, advertising, wanted, coming) is changed by both tasks under a FreeRTOS mutex
// (radio), never held while waiting for the other task. Pairing is off (CONFIG_BT_NIMBLE_SECURITY_ENABLE=n: a phone's
// pairing request is refused, every characteristic is open), the ATT MTU stays 23 (CONFIG_BT_NIMBLE_ATT_PREFERRED_MTU=23:
// a value has 20 bytes, as the API says), one phone at a time (CONFIG_BT_NIMBLE_MAX_CONNECTIONS=1), legacy advertising
// (CONFIG_BT_NIMBLE_EXT_ADV=n, which ble_gap_adv_set_data needs). The program's end leaves the radio as it was: ESP-IDF's
// tasks run on (espidf_xtensa.c's chipsharp_halt suspends the program's task alone), as Wi-Fi does; a failure the same.
//
// On the RISC-V chips, which have one core (CONFIG_FREERTOS_UNICORE), NimBLE's host task and the controller's run on the
// program's own core, above the program's task (priority configMAX_PRIORITIES - 4, the program's 5), as Wi-Fi's tasks do:
// the port's waits (pause, radio_take) let them run. With that core's interrupts held off (Interrupts.Off) nothing else
// runs, so a call that waits for them would wait for good: advertising, a notification, a flush and Ble.Stop stop the
// program instead (BLE_WAITS), as Net's members do (chipsharp_net.c). On the two-core chips NimBLE runs on core 0
// meanwhile, and those calls wait as before.

#include <stdint.h>
#include <string.h>
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "freertos/semphr.h"
#include "esp_err.h"
#include "nvs_flash.h"
#include "nimble/nimble_port.h"
#include "nimble/nimble_port_freertos.h"
#include "host/ble_hs.h"
#include "host/ble_hs_hci.h"
#include "host/ble_uuid.h"
#include "host/util/util.h"
#include "services/gap/ble_svc_gap.h"
#include "services/gatt/ble_svc_gatt.h"
#include "chipsharp_espidf.h"

// The program's own characteristics, as the core counts them (chipsharp_ble.c's CHIPSHARP_BLE_CHARACTERISTICS), then
// BleSerial's RX and TX in the last two slots; a service for each at most, and the Nordic UART Service
#ifndef CHIPSHARP_BLE_CHARACTERISTICS
#define CHIPSHARP_BLE_CHARACTERISTICS 8
#endif
#define CHIPSHARP_BLE_RX (-1)
#define CHIPSHARP_BLE_TX (-2)
#define SLOTS (CHIPSHARP_BLE_CHARACTERISTICS + 2)
#define SERVICES (CHIPSHARP_BLE_CHARACTERISTICS + 1)

#define ACCESS_READ 1
#define ACCESS_WRITE 2
#define ACCESS_NOTIFY 4

#define VALUE_BYTES 20       // one packet of the ATT MTU, 23, less ATT's header (3): the core's VALUE_BYTES
#define ADVERTISING_BYTES 31 // legacy advertising data (BLE_HCI_MAX_ADV_DATA_LEN)
#define NAME_BYTES 26        // the core's NAME_BYTES
#define SYNC_MS 5000         // the longest the start waits for NimBLE and the controller to get in step

// The core's functions for its port (chipsharp_ble.c)
void chipsharp_ble_connected(void);
void chipsharp_ble_disconnected(void);
void chipsharp_ble_subscribed(int32_t index, int32_t on);
void chipsharp_ble_written(int32_t index, const uint8_t *data, int32_t count);
int32_t chipsharp_ble_value(int32_t index, uint8_t *data);

void chipsharp_ble_port_begin(void);
void chipsharp_ble_port_poll(void);
void chipsharp_ble_port_service(const uint8_t *uuid, int32_t uuid_count);
void chipsharp_ble_port_characteristic(int32_t index, const uint8_t *uuid, int32_t uuid_count, int32_t access,
    int32_t max_length);
void chipsharp_ble_port_advertise(int32_t connectable, const uint8_t *name, int32_t name_count, const uint8_t *data,
    int32_t data_count);
void chipsharp_ble_port_value(int32_t index, const uint8_t *data, int32_t count);
void chipsharp_ble_port_notify(int32_t index, const uint8_t *data, int32_t count);
void chipsharp_ble_port_flush(void);
void chipsharp_ble_port_stop(void);
void chipsharp_ble_port_lock(void);
void chipsharp_ble_port_unlock(void);

// ---- The messages ----------------------------------------------------------------------------------------------------

static void say(const char *text)
{
    chipsharp_failure_write(text, (chipsharp_count)strlen(text));
}

static void say_number(int value)
{
    char text[12];
    unsigned magnitude = value < 0 ? 0u - (unsigned)value : (unsigned)value;
    int n = 0;
    do
    {
        text[n++] = (char)('0' + magnitude % 10u);
        magnitude /= 10u;
    } while (magnitude != 0);

    if (value < 0)
    {
        say("-");
    }

    while (n > 0)
    {
        char digit = text[--n];
        chipsharp_failure_write(&digit, 1);
    }
}

// ESP-IDF refused a step of the start: what and why (esp_err_to_name), and the stop.
__attribute__((noreturn)) static void not_started(const char *call, esp_err_t err)
{
    say("Bluetooth LE: ESP-IDF could not start the Bluetooth controller and NimBLE (");
    say(call);
    say(": ");
    say(esp_err_to_name(err));
    say("). ESP_ERR_NO_MEM: the program's static memory leaves ESP-IDF's heap too little for them; anything else is a bug "
        "in ChipSharp: please report it, with the program.\r\n");
    chipsharp_halt_failure();
}

// A call NimBLE refused, which ChipSharp's port does not expect: its result (NimBLE's codes, host/ble_hs.h: BLE_HS_E*,
// and 0x100 + an ATT error, 0x200 + an HCI error), and the stop.
__attribute__((noreturn)) static void refused(const char *call, int result)
{
    say("Bluetooth LE: ESP-IDF's NimBLE refused ");
    say(call);
    say(" with ");
    say_number(result);
    say(" (host/ble_hs.h's codes: 6 BLE_HS_ENOMEM, the GATT table more than ESP-IDF's heap holds). This is a bug in "
        "ChipSharp: please report it, with the program.\r\n");
    chipsharp_halt_failure();
}

// The first line of a port function that waits for NimBLE's tasks: on a chip of one core, a program that holds its
// interrupts off stops with a message, instead of waiting for ever (see the top); nothing on a chip of two.
#if CONFIG_FREERTOS_UNICORE
__attribute__((noreturn)) void chipsharp_fail(const char *message);

static void ble_waits(void)
{
    unsigned int status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    if (xPortInIsrContext() || (status & 0x8u) == 0 || xTaskGetSchedulerState() != taskSCHEDULER_RUNNING)
    {
        chipsharp_fail("System.InvalidOperationException: Ble and BleSerial wait for ESP-IDF's Bluetooth task, which runs on "
                       "this chip's one core and cannot while Interrupts.Off holds the interrupts off: call them after "
                       "Interrupts.Restore.");
    }
}

#define BLE_WAITS() ble_waits()
#else
#define BLE_WAITS() ((void)0)
#endif

// ---- The core's lock, and the port's ---------------------------------------------------------------------------------

static portMUX_TYPE core_lock = portMUX_INITIALIZER_UNLOCKED;

void chipsharp_ble_port_lock(void)
{
    portENTER_CRITICAL(&core_lock);
}

void chipsharp_ble_port_unlock(void)
{
    portEXIT_CRITICAL(&core_lock);
}

// The port's state, which both tasks change (under radio)
static SemaphoreHandle_t radio;
static StaticSemaphore_t radio_memory;
static volatile uint16_t connection = BLE_HS_CONN_HANDLE_NONE; // the phone's link, or none
static volatile uint8_t advertising; // ble_gap_adv_start succeeded, and no connection or end of it came since
static volatile uint8_t wanted;      // the radio is on (Advertise, Start, Open): advertise again by itself (Stop clears it)
static volatile uint8_t coming;      // Stop found advertising ended by a phone's connection: its event is to come
static volatile uint8_t synced;      // the host and the controller are in step (sync_cb; reset_cb clears it)
static uint8_t started;              // the controller and the host started (once: Stop leaves them so)
static uint8_t own_address_type;     // ble_hs_id_infer_auto's, in sync_cb
static uint16_t buffers;             // the controller's ACL buffers, all free at the host's first sync

// What is advertised, as the core built it (copied: the core lends its bytes for the call)
static uint8_t advertised[ADVERTISING_BYTES];
static uint8_t advertised_count;
static uint8_t advertised_connectable;

// A millisecond's wait of the program's task, as Timing.DelayMilliseconds(1) waits (espidf_xtensa.c: asleep in FreeRTOS,
// or polling the clock with the program's interrupts off), while NimBLE's task on core 0 goes on.
static void pause(void)
{
    ChipSharp_Runtime_DelayMilliseconds(1);
}

static void radio_take(void)
{
    xSemaphoreTake(radio, portMAX_DELAY);
}

static void radio_give(void)
{
    xSemaphoreGive(radio);
}

void chipsharp_ble_port_begin(void)
{
    radio = xSemaphoreCreateMutexStatic(&radio_memory);
}

void chipsharp_ble_port_poll(void)
{
}

// ---- The GATT table --------------------------------------------------------------------------------------------------

static struct ble_gatt_svc_def services[SERVICES + 1];             // the last one all zero: no more services
static struct ble_gatt_chr_def characteristics[SLOTS + SERVICES];  // each service's run ends with one all zero
static ble_uuid_any_t service_uuids[SERVICES];
static ble_uuid_any_t characteristic_uuids[SLOTS];
static uint16_t val_handles[SLOTS];  // each characteristic's value handle, which NimBLE fills in at registration
static uint8_t max_lengths[SLOTS];
static int service_count;
static int characteristic_next;      // the next free entry of characteristics
static uint8_t registered;           // the table is NimBLE's (the host started): it comes again after Stop, unchanged

static int32_t slot(int32_t index)
{
    return index == CHIPSHARP_BLE_RX ? CHIPSHARP_BLE_CHARACTERISTICS
           : index == CHIPSHARP_BLE_TX ? CHIPSHARP_BLE_CHARACTERISTICS + 1
                                       : index;
}

static int32_t index_of(int32_t s)
{
    return s == CHIPSHARP_BLE_CHARACTERISTICS ? CHIPSHARP_BLE_RX
           : s == CHIPSHARP_BLE_CHARACTERISTICS + 1 ? CHIPSHARP_BLE_TX
                                                    : s;
}

// The slot whose value handle is handle (a CCCD's subscription names its characteristic's value), or -1.
static int32_t slot_of_handle(uint16_t handle)
{
    for (int32_t s = 0; s < SLOTS; s++)
    {
        if (val_handles[s] != 0 && val_handles[s] == handle)
        {
            return s;
        }
    }

    return -1;
}

// A phone's read or write of a characteristic's value (the slot in arg), in the host's task.
static int on_access(uint16_t conn_handle, uint16_t attr_handle, struct ble_gatt_access_ctxt *ctxt, void *arg)
{
    (void)conn_handle, (void)attr_handle;
    int32_t s = (int32_t)(intptr_t)arg;
    uint8_t bytes[VALUE_BYTES];
    if (ctxt->op == BLE_GATT_ACCESS_OP_READ_CHR)
    {
        // the whole value: NimBLE sends the part from a read's offset (ble_gatts.c's ble_gatts_val_access)
        int32_t count = chipsharp_ble_value(index_of(s), bytes);
        return os_mbuf_append(ctxt->om, bytes, (uint16_t)count) == 0 ? 0 : BLE_ATT_ERR_INSUFFICIENT_RES;
    }

    if (ctxt->op == BLE_GATT_ACCESS_OP_WRITE_CHR)
    {
        // a write with or without a response, or a long write NimBLE put together: at most the characteristic's maxLength
        uint16_t length = OS_MBUF_PKTLEN(ctxt->om);
        if (length > max_lengths[s])
        {
            return BLE_ATT_ERR_INVALID_ATTR_VALUE_LEN;
        }

        uint16_t copied = 0;
        if (ble_hs_mbuf_to_flat(ctxt->om, bytes, sizeof bytes, &copied) != 0)
        {
            return BLE_ATT_ERR_UNLIKELY;
        }

        chipsharp_ble_written(index_of(s), bytes, copied);
        return 0;
    }

    return BLE_ATT_ERR_UNLIKELY;
}

// The last service's run of characteristics ended (an all-zero entry), and the services' list.
static void close_service(void)
{
    if (service_count > 0 && characteristic_next < SLOTS + SERVICES)
    {
        memset(&characteristics[characteristic_next], 0, sizeof characteristics[0]);
        characteristic_next++;
    }

    memset(&services[service_count], 0, sizeof services[0]);
}

void chipsharp_ble_port_service(const uint8_t *uuid, int32_t uuid_count)
{
    if (registered || service_count >= SERVICES)
    {
        return; // the table again after Ble.Stop: NimBLE has it
    }

    close_service();
    ble_uuid_init_from_buf(&service_uuids[service_count], uuid, (size_t)uuid_count);
    struct ble_gatt_svc_def *service = &services[service_count];
    memset(service, 0, sizeof *service);
    service->type = BLE_GATT_SVC_TYPE_PRIMARY;
    service->uuid = &service_uuids[service_count].u;
    service->characteristics = &characteristics[characteristic_next];
    service_count++;
}

void chipsharp_ble_port_characteristic(int32_t index, const uint8_t *uuid, int32_t uuid_count, int32_t access_bits,
    int32_t max_length)
{
    int32_t s = slot(index);
    if (registered || service_count == 0 || s < 0 || s >= SLOTS || characteristic_next >= SLOTS + SERVICES - 1)
    {
        return;
    }

    ble_uuid_init_from_buf(&characteristic_uuids[s], uuid, (size_t)uuid_count);
    struct ble_gatt_chr_def *characteristic = &characteristics[characteristic_next++];
    memset(characteristic, 0, sizeof *characteristic);
    characteristic->uuid = &characteristic_uuids[s].u;
    characteristic->access_cb = on_access;
    characteristic->arg = (void *)(intptr_t)s;
    characteristic->flags = (ble_gatt_chr_flags)(((access_bits & ACCESS_READ) != 0 ? BLE_GATT_CHR_F_READ : 0)
        | ((access_bits & ACCESS_WRITE) != 0 ? BLE_GATT_CHR_F_WRITE | BLE_GATT_CHR_F_WRITE_NO_RSP : 0)
        | ((access_bits & ACCESS_NOTIFY) != 0 ? BLE_GATT_CHR_F_NOTIFY : 0));
    characteristic->val_handle = &val_handles[s];
    max_lengths[s] = (uint8_t)(max_length > VALUE_BYTES ? VALUE_BYTES : max_length);
}

// ---- The host --------------------------------------------------------------------------------------------------------

static int gap_event(struct ble_gap_event *event, void *arg);

// Advertises what advertised holds (radio held, the host in step): 0, or NimBLE's refusal.
static int advertise_now(void)
{
    int result = ble_gap_adv_set_data(advertised, advertised_count);
    if (result == 0)
    {
        struct ble_gap_adv_params parameters;
        memset(&parameters, 0, sizeof parameters);
        parameters.conn_mode = advertised_connectable ? BLE_GAP_CONN_MODE_UND : BLE_GAP_CONN_MODE_NON;
        parameters.disc_mode = BLE_GAP_DISC_MODE_GEN;
        parameters.itvl_min = BLE_GAP_ADV_ITVL_MS(100);
        parameters.itvl_max = BLE_GAP_ADV_ITVL_MS(100);
        result = ble_gap_adv_start(own_address_type, NULL, BLE_HS_FOREVER, &parameters, gap_event, NULL);
    }

    if (result == 0)
    {
        advertising = 1;
    }

    return result;
}

// Advertising again by itself (in the host's task, radio held): after a disconnect, a failed connection, a reset; a
// refusal there is the next sync's to mend (a reset of the host ends advertising and connections, then syncs again).
static void advertise_again(void)
{
    if (wanted && synced && !advertising && connection == BLE_HS_CONN_HANDLE_NONE)
    {
        (void)advertise_now();
    }
}

static int gap_event(struct ble_gap_event *event, void *arg)
{
    (void)arg;
    switch (event->type)
    {
    case BLE_GAP_EVENT_CONNECT:
        radio_take();
        advertising = 0; // a connection, or a failed one, ends legacy advertising
        coming = 0;
        if (event->connect.status == 0)
        {
            connection = event->connect.conn_handle;
            if (wanted)
            {
                chipsharp_ble_connected();
            }
            else
            {
                // Ble.Stop came while the phone connected: dropped (its DISCONNECT clears connection)
                (void)ble_gap_terminate(event->connect.conn_handle, BLE_ERR_REM_USER_CONN_TERM);
            }
        }
        else
        {
            advertise_again();
        }

        radio_give();
        return 0;

    case BLE_GAP_EVENT_DISCONNECT:
        radio_take();
        connection = BLE_HS_CONN_HANDLE_NONE;
        chipsharp_ble_disconnected();
        advertise_again();
        radio_give();
        return 0;

    case BLE_GAP_EVENT_ADV_COMPLETE:
        radio_take();
        advertising = 0;
        coming = 0;
        advertise_again();
        radio_give();
        return 0;

    case BLE_GAP_EVENT_SUBSCRIBE:
    {
        int32_t s = slot_of_handle(event->subscribe.attr_handle);
        if (s >= 0)
        {
            chipsharp_ble_subscribed(index_of(s), event->subscribe.cur_notify);
        }

        return 0;
    }

    default:
        return 0;
    }
}

// The host and the controller in step (the host's task): the address, the buffers' count, advertising again after a reset.
static void on_sync(void)
{
    (void)ble_hs_util_ensure_addr(0);
    uint8_t type = 0;
    int result = ble_hs_id_infer_auto(0, &type);
    radio_take();
    own_address_type = type;
    if (buffers == 0)
    {
        buffers = ble_hs_hci_get_avail_pkts(); // no phone yet: every buffer free
    }

    synced = result == 0;
    advertise_again();
    radio_give();
}

static void on_reset(int reason)
{
    (void)reason;
    radio_take();
    synced = 0;
    radio_give();
}

static void host_task(void *parameter)
{
    (void)parameter;
    nimble_port_run(); // returns only after nimble_port_stop, which ChipSharp never calls
    nimble_port_freertos_deinit();
}

// The controller and the host, the first time the radio is wanted: NVS (the PHY's calibration data, as bleprph says;
// Wi-Fi's start inits it too, and the second init finds it done: nvs_partition_manager.cpp's init_partition), the
// controller and the host (nimble_port_init), the GAP and GATT services, the program's table, the host's task; then the
// sync waited for.
static void start_stack(void)
{
    if (started)
    {
        return;
    }

    started = 1;
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        nvs_flash_erase();
        err = nvs_flash_init();
    }

    if (err != ESP_OK)
    {
        not_started("nvs_flash_init", err);
    }

    err = nimble_port_init();
    if (err != ESP_OK)
    {
        not_started("nimble_port_init", err);
    }

    ble_hs_cfg.sync_cb = on_sync;
    ble_hs_cfg.reset_cb = on_reset;
    ble_svc_gap_init();
    ble_svc_gatt_init();
    if (service_count > 0)
    {
        close_service();
        int result = ble_gatts_count_cfg(services);
        if (result != 0)
        {
            refused("ble_gatts_count_cfg", result);
        }

        result = ble_gatts_add_svcs(services);
        if (result != 0)
        {
            refused("ble_gatts_add_svcs", result);
        }
    }

    registered = 1;
    nimble_port_freertos_init(host_task);
    for (int waited = 0; !synced; waited++)
    {
        if (waited == SYNC_MS)
        {
            say("Bluetooth LE: ESP-IDF's NimBLE and the Bluetooth controller did not get in step within 5 seconds "
                "(NimBLE's sync_cb never came). This is a bug in ChipSharp, or a board whose radio does not start: please "
                "report it, with the program and the board.\r\n");
            chipsharp_halt_failure();
        }

        pause(); // some milliseconds: the controller's reset and the host's first commands
    }
}

void chipsharp_ble_port_advertise(int32_t connectable, const uint8_t *name, int32_t name_count, const uint8_t *data,
    int32_t data_count)
{
    BLE_WAITS();
    start_stack(); // a peripheral's table came before this (none for a beacon, nor for a peripheral without characteristics)

    // the GAP Device Name, when it changed: set while no phone can read it (a beacon has none; a peripheral's comes after
    // this, as it is set before its advertising starts), since NimBLE frees and allocates its copy
    // (ble_svc_gap.c's ble_svc_gap_device_name_set, BLE_STATIC_TO_DYNAMIC)
    char text[NAME_BYTES + 1];
    int32_t n = name_count < NAME_BYTES ? name_count : NAME_BYTES;
    memcpy(text, name, (size_t)n);
    text[n] = 0;
    const char *current = ble_svc_gap_device_name();
    if (current == NULL || strcmp(current, text) != 0)
    {
        int named = ble_svc_gap_device_name_set(text);
        if (named != 0)
        {
            refused("ble_svc_gap_device_name_set", named);
        }
    }

    radio_take();
    int32_t count = data_count < ADVERTISING_BYTES ? data_count : ADVERTISING_BYTES;
    memcpy(advertised, data, (size_t)count);
    advertised_count = (uint8_t)count;
    advertised_connectable = connectable != 0;
    wanted = 1;
    int result = 0;
    const char *call = "ble_gap_adv_start";
    if (advertising)
    {
        call = "ble_gap_adv_set_data";
        result = ble_gap_adv_set_data(advertised, advertised_count); // a beacon's new bytes
    }
    else if (connection == BLE_HS_CONN_HANDLE_NONE && synced)
    {
        result = advertise_now();
    }

    radio_give();
    if (result != 0)
    {
        refused(call, result);
    }
}

// ---- Values, notifications, the end ----------------------------------------------------------------------------------

void chipsharp_ble_port_value(int32_t index, const uint8_t *data, int32_t count)
{
    (void)index, (void)data, (void)count; // the access callback reads the core's value
}

void chipsharp_ble_port_notify(int32_t index, const uint8_t *data, int32_t count)
{
    BLE_WAITS();
    int32_t s = slot(index);
    if (s < 0 || s >= SLOTS || val_handles[s] == 0)
    {
        return;
    }

    for (;;)
    {
        uint16_t link = connection;
        if (link == BLE_HS_CONN_HANDLE_NONE)
        {
            return; // the phone went
        }

        // the controller's buffers full of what went before: until one is free (a connection interval, a few ms)
        if (ble_hs_hci_get_avail_pkts() == 0)
        {
            pause();
            continue;
        }

        struct os_mbuf *bytes = ble_hs_mbuf_from_flat(data, (uint16_t)count);
        if (bytes == NULL)
        {
            pause(); // NimBLE's mbufs all taken
            continue;
        }

        int result = ble_gatts_notify_custom(link, val_handles[s], bytes); // it frees the mbuf, sent or not
        if (result == BLE_HS_ENOMEM)
        {
            pause();
            continue;
        }

        // sent; or the phone went since connection was read (BLE_HS_ENOTCONN): nothing to send to
        if (result != 0 && result != BLE_HS_ENOTCONN)
        {
            refused("ble_gatts_notify_custom", result);
        }

        return;
    }
}

void chipsharp_ble_port_flush(void)
{
    BLE_WAITS();
    while (connection != BLE_HS_CONN_HANDLE_NONE && buffers != 0 && ble_hs_hci_get_avail_pkts() < buffers)
    {
        pause();
    }
}

void chipsharp_ble_port_stop(void)
{
    BLE_WAITS();
    if (!started)
    {
        return;
    }

    radio_take();
    wanted = 0;
    int result = 0;
    if (advertising)
    {
        result = ble_gap_adv_stop();
        advertising = 0;
        if (result == BLE_HS_EALREADY)
        {
            // advertising ended by itself: a phone connected (legacy advertising ends for nothing else, its duration
            // forever), and its BLE_GAP_EVENT_CONNECT is on its way; gap_event drops it, wanted being 0
            coming = 1;
            result = 0;
        }
    }

    radio_give();
    if (result != 0)
    {
        refused("ble_gap_adv_stop", result);
    }

    while (coming)
    {
        pause();
    }

    // a phone connected: dropped, and waited for, so that the next start finds no link
    uint16_t link = connection;
    if (link != BLE_HS_CONN_HANDLE_NONE)
    {
        (void)ble_gap_terminate(link, BLE_ERR_REM_USER_CONN_TERM); // BLE_HS_ENOTCONN: it is going already
        while (connection != BLE_HS_CONN_HANDLE_NONE)
        {
            pause();
        }
    }
}
