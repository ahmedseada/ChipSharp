// The hardware contract's ESP-NOW on ESP-IDF (ChipSharp_Runtime_EspNowStart, _EspNowStop, _EspNowSend, _EspNowReceive,
// _EspNowSenderHigh and Low, _EspNowAvailable, _EspNowAddressHigh and Low: src/ChipSharp.Abstractions/
// HardwareContract.cs, "ESP-NOW"), in a program built with ESP-IDF that uses ChipSharp.Hardware's EspNow
// (EspIdfBuild.EspNow): ESP-IDF's ESP-NOW on the station's interface of the radio espidf_radio.c shares with the station
// and the access point. No IP stack: a program that uses EspNow alone has none.
//
// Sources: ESP-IDF v6.1.1: components/esp_wifi/include/esp_now.h (the calls; the limits, lines 32-37; what a callback's
// arguments are, lines 113-127; esp_now_send, lines 204-226: "The buffer pointed to by data argument does not need to be
// valid after esp_now_send returns"), docs/en/api-reference/network/esp_now.rst (start Wi-Fi first and stop it last,
// line 84; esp_now_deinit forgets the peers, line 86; the broadcast address is a peer to be added too, line 91; both
// callbacks run in the Wi-Fi task and must be short, lines 120 and 125; a send before the last one's callback may
// disorder the callbacks, line 120) and examples/wifi/espnow.
//
// What it does:
//   - Messages that come are copied in on_message, in the Wi-Fi task, into a static queue of QUEUE_MESSAGES. Their length
//     is the air's, so it is checked before anything is copied: one of no bytes, or of more than MESSAGE_BYTES (only an
//     ESP-NOW version 2 device sends those, up to 1,470: esp_now.h, line 37), is dropped whole, as is one that finds the
//     queue full.
//   - The queue is under a spinlock (portMUX), held for one copy of 250 bytes at most, so Receive and Available wait for
//     nothing and an interrupt's handler may call them.
//   - The sender of the message last received is kept twice, for the program's task and for its handlers: the contract
//     asks for it in two calls after Receive, and a handler's Receive may come between the task's.
//   - A send waits for its callback, and the next one starts only after it. A callback that comes after its Send's time
//     ran out ends that send, not the next: the next Send first waits for it, inside its own time. The driver gives a
//     callback for every message it took, but nothing says how soon, so one that has not come in LOST_MS is taken for
//     lost: ESP-NOW is started again (which drops what the driver still holds), and the next message goes.
//   - A peer is added at the first Send to it: unencrypted, on the radio's channel whatever that is (channel 0), on the
//     station's interface. The 21st is refused by the driver (ESP_ERR_ESPNOW_FULL), and Send is false.
//   - The channel is the station's while it has joined a network, else the access point's while that is started, else
//     what Start asked for (1 for 0): the radio has one at a time, and those two would be cut off by another. Channels 12
//     and 13 are outside ESP-IDF's default country (espidf_access_point.c), where Start is false.
//   - Power: ESP-IDF keeps the receiver on for ESP-NOW all the time unless told otherwise (esp_now.rst, line 138), while the
//     station sleeps between its network's beacons too.
//
// Threads: the program's task calls these functions (the reads an interrupt's handler too); the Wi-Fi task (core 0) runs
// on_message and on_sent, which wait for nothing and never see the program's memory.
#include "espidf_radio.h"

#include <string.h>
#include "esp_mac.h"

// This chip's station address (EspNow.Address), read from the eFuse at the first use: no radio needed. Reading takes no
// lock (components/esp_hw_support/mac_addr.c; components/efuse/src/esp_efuse_api.c, lines 33-51), and the same six bytes
// come however often it is done, so a handler may.
static uint8_t own[6];
static volatile uint8_t own_known;

static const uint8_t *own_address(void)
{
    if (!own_known)
    {
        uint8_t mac[6];
        if (esp_read_mac(mac, ESP_MAC_WIFI_STA) == ESP_OK)
        {
            memcpy(own, mac, sizeof own);
            own_known = 1;
        }
    }

    return own;
}

// A MAC address as the contract hands it over: its first two bytes, the first in bits 8 to 15, and its last four, the
// third in the highest 8 bits.
static chipsharp_i32 high_of(const uint8_t *mac)
{
    return mac[0] << 8 | mac[1];
}

static chipsharp_u32 low_of(const uint8_t *mac)
{
    return (chipsharp_u32)mac[2] << 24 | (chipsharp_u32)mac[3] << 16 | (chipsharp_u32)mac[4] << 8 | mac[5];
}

chipsharp_i32 ChipSharp_Runtime_EspNowAddressHigh(void)
{
    return high_of(own_address());
}

chipsharp_u32 ChipSharp_Runtime_EspNowAddressLow(void)
{
    return low_of(own_address());
}

#define NOT_STARTED "System.InvalidOperationException: EspNow.Send needs ESP-NOW started: call EspNow.Start first."

#if CHIPSHARP_NET_wifi

#include "freertos/task.h"
#include "esp_now.h"

#define MESSAGE_BYTES ESP_NOW_MAX_DATA_LEN // 250: version 1.0's, which every ESP32 takes
#define QUEUE_MESSAGES 8                   // as chipsharp_hardware.h says ("ESP-NOW"), and the PC's stand-in has
#define SENT BIT0                          // the callback of the message in flight came
#define LOST_MS 2000                       // a callback this late does not come any more

typedef struct
{
    uint8_t from[6];
    uint8_t count;
    uint8_t bytes[MESSAGE_BYTES];
} message;

// Under this lock: the queue, the senders, and the message in flight
static portMUX_TYPE lock = portMUX_INITIALIZER_UNLOCKED;
static message queue[QUEUE_MESSAGES];
static uint8_t queue_first;
static volatile uint8_t queue_count;
static uint8_t open;            // messages are taken in
static uint8_t senders[2][6];   // the last message's: [0] the task's Receive, [1] a handler's
static uint8_t in_flight;       // the driver took a message whose callback has not come
static uint8_t acknowledged;    // what the last callback said
static uint8_t target[6];       // whom the message in flight is for

// The program's task's alone
static uint8_t started;         // EspNow.Start gave 1, and Stop has not come since
static uint8_t ready;           // esp_now_init and both callbacks done
static TickType_t sent_at;      // when the message in flight was given to the driver
static EventGroupHandle_t events;
static StaticEventGroup_t events_memory;

// A message, in the Wi-Fi task.
static void on_message(const esp_now_recv_info_t *info, const uint8_t *data, int count)
{
    if (info == NULL || info->src_addr == NULL || data == NULL || count < 1 || count > MESSAGE_BYTES)
    {
        return;
    }

    portENTER_CRITICAL(&lock);
    if (open && queue_count < QUEUE_MESSAGES)
    {
        message *m = &queue[(queue_first + queue_count) % QUEUE_MESSAGES];
        memcpy(m->from, info->src_addr, sizeof m->from);
        memcpy(m->bytes, data, (size_t)count);
        m->count = (uint8_t)count;
        queue_count++;
    }

    portEXIT_CRITICAL(&lock);
}

// What became of a message sent, in the Wi-Fi task: ESP_NOW_SEND_SUCCESS once the peer's radio acknowledged it (a
// broadcast: once it was sent), ESP_NOW_SEND_FAIL when the radio gave up. One for another address than the message in
// flight's is none of its.
static void on_sent(const esp_now_send_info_t *info, esp_now_send_status_t status)
{
    portENTER_CRITICAL(&lock);
    int ours = in_flight
        && (info == NULL || info->des_addr == NULL || memcmp(info->des_addr, target, sizeof target) == 0);
    if (ours)
    {
        in_flight = 0;
        acknowledged = status == ESP_NOW_SEND_SUCCESS;
    }

    portEXIT_CRITICAL(&lock);
    if (ours)
    {
        xEventGroupSetBits(events, SENT);
    }
}

/// ESP-NOW and its callbacks, on a radio that runs: true when all are there, else none.
static int begin(void)
{
    if (!chipsharp_radio_ok("esp_now_init", esp_now_init()))
    {
        return 0;
    }

    if (!chipsharp_radio_ok("esp_now_register_recv_cb", esp_now_register_recv_cb(on_message))
        || !chipsharp_radio_ok("esp_now_register_send_cb", esp_now_register_send_cb(on_sent)))
    {
        esp_now_deinit();
        return 0;
    }

    ready = 1;
    return 1;
}

/// ESP-NOW and its callbacks gone, the peers and the message in flight with them.
static void end(void)
{
    if (ready)
    {
        esp_now_unregister_recv_cb();
        esp_now_unregister_send_cb();
        chipsharp_radio_ok("esp_now_deinit", esp_now_deinit());
        ready = 0;
    }

    portENTER_CRITICAL(&lock);
    in_flight = 0;
    portEXIT_CRITICAL(&lock);
}

/// The radio on <channel> (0: 1) when neither the station's network nor the access point has it.
static int tune(int channel)
{
    wifi_ap_record_t network;
    if (chipsharp_radio_uses(RADIO_POINT) || esp_wifi_sta_get_ap_info(&network) == ESP_OK)
    {
        return 1;
    }

    return chipsharp_radio_ok("esp_wifi_set_channel",
        esp_wifi_set_channel((uint8_t)(channel == 0 ? 1 : channel), WIFI_SECOND_CHAN_NONE));
}

chipsharp_i32 ChipSharp_Runtime_EspNowStart(chipsharp_i32 channel)
{
    RADIO_WAITS("EspNow.Start");
    if (started)
    {
        return tune(channel); // the queue and the peers stay; false: ESP-NOW goes on, on the channel it had
    }

    if (events == NULL)
    {
        events = xEventGroupCreateStatic(&events_memory);
    }

    portENTER_CRITICAL(&lock);
    queue_first = 0;
    queue_count = 0;
    open = 1;
    portEXIT_CRITICAL(&lock);
    if (chipsharp_radio_ok("the driver's start (esp_wifi_init)", chipsharp_radio_init())
        && chipsharp_radio_ok("the radio's start", chipsharp_radio_add(RADIO_NOW, NULL)) && begin() && tune(channel))
    {
        started = 1;
        return 1;
    }

    started = 1; // for Stop, which takes back what there is
    ChipSharp_Runtime_EspNowStop();
    return 0;
}

void ChipSharp_Runtime_EspNowStop(void)
{
    RADIO_WAITS("EspNow.Stop");
    if (!started)
    {
        return;
    }

    started = 0;
    portENTER_CRITICAL(&lock);
    open = 0; // a callback that runs now adds nothing after this
    queue_count = 0;
    portEXIT_CRITICAL(&lock);
    end();
    chipsharp_radio_remove(RADIO_NOW);
    chipsharp_radio_release();
}

/// Waits until no message is in flight, at most until <began> + <ticks>: true when none is.
static int landed(TickType_t began, uint64_t ticks)
{
    while (1)
    {
        portENTER_CRITICAL(&lock);
        int waiting = in_flight;
        portEXIT_CRITICAL(&lock);
        if (!waiting)
        {
            return 1;
        }

        TickType_t spent = xTaskGetTickCount() - began;
        if (spent >= ticks || !chipsharp_radio_wait(events, SENT, ticks - spent))
        {
            portENTER_CRITICAL(&lock);
            waiting = in_flight;
            portEXIT_CRITICAL(&lock);
            return !waiting; // the last moment counts
        }

        xEventGroupClearBits(events, SENT); // looked at again: only in_flight says that it is this message's
    }
}

/// The peer added when it is not one yet: false for the 21st, which the driver refuses.
static int known(const uint8_t *mac)
{
    if (esp_now_is_peer_exist(mac))
    {
        return 1;
    }

    esp_now_peer_info_t peer;
    memset(&peer, 0, sizeof peer);
    memcpy(peer.peer_addr, mac, sizeof peer.peer_addr);
    peer.channel = 0; // the one the radio is on
    peer.ifidx = WIFI_IF_STA;
    peer.encrypt = false;
    esp_err_t err = esp_now_add_peer(&peer);
    return err != ESP_ERR_ESPNOW_FULL && chipsharp_radio_ok("esp_now_add_peer", err);
}

chipsharp_i32 ChipSharp_Runtime_EspNowSend(chipsharp_i32 peer_high, chipsharp_u32 peer_low, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 timeout)
{
    RADIO_WAITS("EspNow.Send");
    if (!started)
    {
        chipsharp_fail(NOT_STARTED);
    }

    TickType_t began = xTaskGetTickCount();
    uint64_t ticks = chipsharp_radio_ticks(timeout); // above 0: ChipSharp.Library checked it, and the 1 to 250 bytes

    // a message before this one whose callback has not come: waited for inside this call's time, and until it is LOST_MS old
    TickType_t age = began - sent_at;
    uint64_t patience = pdMS_TO_TICKS(LOST_MS) > age ? pdMS_TO_TICKS(LOST_MS) - age : 0;
    if (!landed(began, patience < ticks ? patience : ticks))
    {
        if (xTaskGetTickCount() - sent_at < pdMS_TO_TICKS(LOST_MS))
        {
            return 0; // still on its way: this message was not sent
        }

        end(); // its callback is lost (see the top); begin comes below
    }

    if (!ready && !begin())
    {
        return 0;
    }

    uint8_t mac[6] = {
        (uint8_t)(peer_high >> 8), (uint8_t)peer_high, (uint8_t)(peer_low >> 24), (uint8_t)(peer_low >> 16),
        (uint8_t)(peer_low >> 8), (uint8_t)peer_low,
    };
    if (!known(mac))
    {
        return 0;
    }

    esp_err_t err;
    while (1)
    {
        // in flight before the driver has it, as the callback may come before esp_now_send returns
        xEventGroupClearBits(events, SENT);
        portENTER_CRITICAL(&lock);
        memcpy(target, mac, sizeof target);
        acknowledged = 0;
        in_flight = 1;
        portEXIT_CRITICAL(&lock);
        sent_at = xTaskGetTickCount();
        err = esp_now_send(mac, data, (size_t)count);
        if (err == ESP_OK)
        {
            break;
        }

        portENTER_CRITICAL(&lock);
        in_flight = 0; // not taken: no callback comes
        portEXIT_CRITICAL(&lock);
        // "out of memory, when this happens, you can delay a while before sending the next data" (esp_now.h, line 221)
        if (err != ESP_ERR_ESPNOW_NO_MEM || (uint64_t)(xTaskGetTickCount() - began) >= ticks)
        {
            chipsharp_radio_ok("esp_now_send", err);
            return 0;
        }

        vTaskDelay(1);
    }

    if (!landed(began, ticks))
    {
        return 0; // its callback may still come: the next Send waits for it
    }

    portENTER_CRITICAL(&lock);
    int result = acknowledged;
    portEXIT_CRITICAL(&lock);
    return result;
}

chipsharp_i32 ChipSharp_Runtime_EspNowReceive(chipsharp_u8 *data, chipsharp_i32 count)
{
    int reader = xPortInIsrContext() != 0;
    chipsharp_i32 length = 0;
    portENTER_CRITICAL_SAFE(&lock);
    if (queue_count > 0)
    {
        const message *m = &queue[queue_first];
        length = m->count < count ? m->count : count < 0 ? 0 : count;
        memcpy(data, m->bytes, (size_t)length);
        memcpy(senders[reader], m->from, sizeof m->from);
        queue_first = (uint8_t)((queue_first + 1) % QUEUE_MESSAGES);
        queue_count--;
    }

    portEXIT_CRITICAL_SAFE(&lock);
    return length;
}

chipsharp_i32 ChipSharp_Runtime_EspNowSenderHigh(void)
{
    return high_of(senders[xPortInIsrContext() != 0]);
}

chipsharp_u32 ChipSharp_Runtime_EspNowSenderLow(void)
{
    return low_of(senders[xPortInIsrContext() != 0]);
}

chipsharp_i32 ChipSharp_Runtime_EspNowAvailable(void)
{
    return queue_count;
}

#else

// The networks "openeth" (QEMU's Ethernet card) and "none", a test board's: no radio, so no ESP-NOW.
chipsharp_i32 ChipSharp_Runtime_EspNowStart(chipsharp_i32 channel)
{
    (void)channel;
    RADIO_WAITS("EspNow.Start");
    return 0;
}

void ChipSharp_Runtime_EspNowStop(void)
{
    RADIO_WAITS("EspNow.Stop");
}

chipsharp_i32 ChipSharp_Runtime_EspNowSend(chipsharp_i32 peer_high, chipsharp_u32 peer_low, const chipsharp_u8 *data,
    chipsharp_i32 count, chipsharp_i32 timeout)
{
    (void)peer_high, (void)peer_low, (void)data, (void)count, (void)timeout;
    RADIO_WAITS("EspNow.Send");
    chipsharp_fail(NOT_STARTED);
}

chipsharp_i32 ChipSharp_Runtime_EspNowReceive(chipsharp_u8 *data, chipsharp_i32 count)
{
    (void)data, (void)count;
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_EspNowSenderHigh(void) { return 0; }
chipsharp_u32 ChipSharp_Runtime_EspNowSenderLow(void) { return 0; }
chipsharp_i32 ChipSharp_Runtime_EspNowAvailable(void) { return 0; }

#endif
