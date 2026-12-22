// The hardware contract's Wi-Fi access point on ESP-IDF (ChipSharp_Runtime_AccessPointStart, _AccessPointStop,
// _AccessPointStarted, _AccessPointAddress, _AccessPointStations: src/ChipSharp.Abstractions/HardwareContract.cs, "Wi-Fi
// access point"), in a program built with ESP-IDF that uses ChipSharp.Hardware's WifiAccessPoint (EspIdfBuild.AccessPoint):
// ESP-IDF's SoftAP over the radio espidf_radio.c shares with the station and ESP-NOW, with ESP-IDF's DHCP server on a
// network interface of its own at 192.168.4.1. Net's sockets listen on every interface, so its servers answer there too.
//
// Sources: ESP-IDF v6.1.1: examples/wifi/getting_started/softAP/main/softap_example_main.c (the calls and their order)
// and examples/wifi/softap_sta (beside the station); components/esp_wifi/include/esp_wifi_types_generic.h, lines
// 538-559 (wifi_ap_config_t) and 1419-1433 (the stations' events); components/esp_wifi/src/wifi_default.c (the default
// network interface: lines 154-166 what its events do, 419-427 how it is made, 461-467 how it goes);
// components/esp_netif/esp_netif_defaults.c, lines 22-26 (192.168.4.1/24); docs/en/api-guides/wifi-driver/overview.rst,
// lines 525-557 (the configuration), 403-420 (the modes); docs/en/api-guides/wifi-security.rst, lines 140-148 (WPA3).
//
// What it decides:
//   - A password of 8 to 63 bytes is WPA2 and WPA3 mixed (WIFI_AUTH_WPA2_WPA3_PSK: phones of either join), its cipher
//     CCMP, which the driver sets for that mode (esp_wifi_types_generic.h, line 543), never TKIP; management frames
//     protected when the station can (PMF optional, the default: wifi-security.rst, line 36). An empty one, and only an
//     empty one, is an open network: ChipSharp.Library refused every other length.
//   - The stations: 1 to 15 (ESP_WIFI_MAX_CONN_NUM: include/local/esp_wifi_types_native.h, line 22; sdkconfig.accesspoint).
//   - The channel: 1 to 11. ESP-IDF's default country is "01", the world safe mode, whose channels are 1 to 11
//     (esp_wifi.h, line 884), and overview.rst (line 547) says that a channel outside the country's makes
//     esp_wifi_set_config fail: Start is then false. ChipSharp does not change the country, whose rules are the user's.
//     While the station has joined a network, the access point is on that network's channel, whatever was asked
//     ("the soft-AP will adjust its channel automatically to be the same as the channel of the station": esp_wifi.h,
//     lines 1057-1058).
//   - Start again stops it and starts it with the new settings, so the stations that joined are dropped.
//   - Stations counts the association IDs the driver gave (WIFI_EVENT_AP_STACONNECTED, _STADISCONNECTED), a bit each, so
//     an event told twice counts once.
//   - A Start that fails at any step takes back what it did (take_down): the interface, the handlers, the mode, and the
//     driver when nobody else uses it.
//   - The log names a step and its error, never the network's name or password.
//
// Threads: the program's task calls the five functions (the three reads an interrupt's handler too); ESP-IDF's event task
// (sys_evt, core 0) runs the handlers, which write this file's statics and an event group only.
#include "espidf_radio.h"

#if CHIPSHARP_NET_wifi

#include <string.h>
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_random.h"
#include "esp_wifi_default.h"

static const char *const TAG = "chipsharp_ap";

#define UP BIT0   // the access point runs and its interface is up, with the DHCP server (WIFI_EVENT_AP_START)
#define DOWN BIT1 // it stopped, and its interface is down (WIFI_EVENT_AP_STOP)

// the longest Start and Stop wait for those events once the driver has done what was asked: the event task's delay
#define EVENT_MS 3000

static EventGroupHandle_t events;
static StaticEventGroup_t events_memory;
static esp_netif_t *netif;            // the interface, from a Start until Stop (or that Start's failure)
static volatile uint8_t started;
static volatile chipsharp_u32 address;
static volatile uint32_t joined;      // a bit for each association ID in use; written by the event task

// The events, each after esp_netif's own handler of it (they are registered after the interface was made: ESP-IDF's
// esp_event.rst, "Handler Registration and Handler Dispatch Order").
static void on_up(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    joined = 0;
    xEventGroupSetBits(events, UP);
}

static void on_down(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    joined = 0;
    xEventGroupSetBits(events, DOWN);
}

static void on_joined(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id;
    const wifi_event_ap_staconnected_t *station = data;
    if (station->aid < 32)
    {
        joined |= (uint32_t)1 << station->aid;
    }
}

static void on_left(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id;
    const wifi_event_ap_stadisconnected_t *station = data;
    if (station->aid < 32)
    {
        joined &= ~((uint32_t)1 << station->aid);
    }
}

static const struct
{
    int32_t id;
    esp_event_handler_t handler;
} handlers[] = {
    { WIFI_EVENT_AP_START, on_up },
    { WIFI_EVENT_AP_STOP, on_down },
    { WIFI_EVENT_AP_STACONNECTED, on_joined },
    { WIFI_EVENT_AP_STADISCONNECTED, on_left },
};

#define HANDLERS (sizeof handlers / sizeof handlers[0])

/// Until the first Start configures it, the driver's access point is a hidden one behind a password nobody knows. The
/// driver takes a configuration only for an interface that is in its mode (esp_wifi.h, line 1055), so an access point
/// started beside a running station is on the air for the moment between the two calls (espidf_radio.c,
/// chipsharp_radio_add), and as ESP-IDF's default that is an open network, ESP_ and the MAC's end (overview.rst, line 537).
/// Called by chipsharp_radio_init, the driver there and not started. A warning if ESP-IDF refuses: the moment is short.
void chipsharp_access_point_lock(void)
{
    static const char digits[] = "0123456789abcdef";
    wifi_config_t config;
    memset(&config, 0, sizeof config);
    uint8_t random[16];
    esp_fill_random(random, sizeof random);
    for (unsigned i = 0; i < 2 * sizeof random; i++)
    {
        config.ap.password[i] = (uint8_t)digits[random[i / 2] >> (i % 2 * 4) & 15];
    }

    config.ap.ssid[0] = '-';
    config.ap.ssid_len = 1;
    config.ap.ssid_hidden = 1;
    config.ap.channel = 1;
    config.ap.authmode = WIFI_AUTH_WPA2_PSK;
    config.ap.max_connection = 1;
    if (chipsharp_radio_ok("esp_wifi_set_mode", esp_wifi_set_mode(WIFI_MODE_AP)))
    {
        chipsharp_radio_ok("esp_wifi_set_config", esp_wifi_set_config(WIFI_IF_AP, &config));
    }
}

/// The access point down, its interface, handlers and share of the radio given back, whatever of them there is.
static void take_down(void)
{
    started = 0;
    address = 0;
    if (netif != NULL)
    {
        xEventGroupClearBits(events, DOWN);
        if (chipsharp_radio_remove(RADIO_POINT)
            && !chipsharp_radio_wait(events, DOWN, chipsharp_radio_ticks(EVENT_MS)))
        {
            ESP_LOGW(TAG, "WIFI_EVENT_AP_STOP did not come in %d ms", EVENT_MS);
        }

        for (unsigned i = 0; i < HANDLERS; i++)
        {
            esp_event_handler_unregister(WIFI_EVENT, handlers[i].id, handlers[i].handler); // not registered: no matter
        }

        // its handlers too, when the station has no interface; not after a start that did not end, as it calls the driver
        // (wifi_netif.c, line 97): that interface's few hundred bytes stay, and no other is made
        if (!chipsharp_radio_dead())
        {
            esp_netif_destroy_default_wifi(netif);
        }

        netif = NULL;
        joined = 0;
    }

    chipsharp_radio_release();
}

/// The access point up with <config>: true when it runs and its interface has its address. What a step that failed
/// leaves is take_down's.
static int put_up(wifi_config_t *config)
{
    if (!chipsharp_radio_ok("esp_netif_init", esp_netif_init())
        || !chipsharp_radio_ok("the driver's start (esp_wifi_init)", chipsharp_radio_init()))
    {
        return 0;
    }

    // what esp_netif_create_default_wifi_ap does (wifi_default.c, lines 419-427), which stops the chip when memory is short
    esp_netif_config_t netif_config = ESP_NETIF_DEFAULT_WIFI_AP();
    netif = esp_netif_new(&netif_config);
    if (netif == NULL)
    {
        ESP_LOGW(TAG, "esp_netif_new failed");
        return 0;
    }

    if (!chipsharp_radio_ok("esp_netif_attach_wifi_ap", esp_netif_attach_wifi_ap(netif))
        || !chipsharp_radio_ok("esp_wifi_set_default_wifi_ap_handlers", esp_wifi_set_default_wifi_ap_handlers()))
    {
        return 0;
    }

    for (unsigned i = 0; i < HANDLERS; i++)
    {
        if (!chipsharp_radio_ok("esp_event_handler_register",
                esp_event_handler_register(WIFI_EVENT, handlers[i].id, handlers[i].handler, NULL)))
        {
            return 0;
        }
    }

    xEventGroupClearBits(events, UP);
    if (!chipsharp_radio_ok("the access point's start", chipsharp_radio_add(RADIO_POINT, config)))
    {
        return 0;
    }

    if (!chipsharp_radio_wait(events, UP, chipsharp_radio_ticks(EVENT_MS)))
    {
        ESP_LOGW(TAG, "WIFI_EVENT_AP_START did not come in %d ms", EVENT_MS);
        return 0;
    }

    esp_netif_ip_info_t ip;
    if (!chipsharp_radio_ok("esp_netif_get_ip_info", esp_netif_get_ip_info(netif, &ip)))
    {
        return 0;
    }

    const unsigned char *b = (const unsigned char *)&ip.ip.addr; // network order, 192 first (ip4_addr_t)
    address = (chipsharp_u32)b[0] << 24 | (chipsharp_u32)b[1] << 16 | (chipsharp_u32)b[2] << 8 | b[3];
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_AccessPointStart(const chipsharp_u8 *name, chipsharp_i32 name_count,
    const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 channel, chipsharp_i32 max_stations)
{
    RADIO_WAITS("WifiAccessPoint.Start");
    if (events == NULL)
    {
        events = xEventGroupCreateStatic(&events_memory);
    }

    if (netif != NULL)
    {
        take_down(); // again: with the new settings
    }

    if (memchr(password, 0, (size_t)password_count) != NULL)
    {
        // ESP-IDF reads the password up to its first zero byte: a shorter one than the program gave, or none
        ESP_LOGW(TAG, "the password has a zero byte: not started");
        return 0;
    }

    wifi_config_t config;
    memset(&config, 0, sizeof config);
    memcpy(config.ap.ssid, name, (size_t)name_count);             // 1 to 32 bytes: ChipSharp.Library checked them
    config.ap.ssid_len = (uint8_t)name_count;
    memcpy(config.ap.password, password, (size_t)password_count); // 0, or 8 to 63, and the 0 after them
    config.ap.channel = (uint8_t)channel;                         // 1 to 13
    config.ap.max_connection = (uint8_t)max_stations;             // 1 to 15
    config.ap.authmode = password_count != 0 ? WIFI_AUTH_WPA2_WPA3_PSK : WIFI_AUTH_OPEN;
    config.ap.sae_pwe_h2e = WPA3_SAE_PWE_BOTH;
    if (!put_up(&config))
    {
        take_down();
        return 0;
    }

    started = 1;
    return 1;
}

void ChipSharp_Runtime_AccessPointStop(void)
{
    RADIO_WAITS("WifiAccessPoint.Stop");
    if (netif != NULL)
    {
        take_down();
    }
}

chipsharp_i32 ChipSharp_Runtime_AccessPointStarted(void)
{
    return started;
}

chipsharp_u32 ChipSharp_Runtime_AccessPointAddress(void)
{
    return address;
}

chipsharp_i32 ChipSharp_Runtime_AccessPointStations(void)
{
    return started ? __builtin_popcount(joined) : 0;
}

#else

// The networks "openeth" (QEMU's Ethernet card) and "none", a test board's: no radio, so no access point.
chipsharp_i32 ChipSharp_Runtime_AccessPointStart(const chipsharp_u8 *name, chipsharp_i32 name_count,
    const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 channel, chipsharp_i32 max_stations)
{
    (void)name, (void)name_count, (void)password, (void)password_count, (void)channel, (void)max_stations;
    RADIO_WAITS("WifiAccessPoint.Start");
    return 0;
}

void ChipSharp_Runtime_AccessPointStop(void)
{
    RADIO_WAITS("WifiAccessPoint.Stop");
}

chipsharp_i32 ChipSharp_Runtime_AccessPointStarted(void) { return 0; }
chipsharp_u32 ChipSharp_Runtime_AccessPointAddress(void) { return 0; }
chipsharp_i32 ChipSharp_Runtime_AccessPointStations(void) { return 0; }

#endif
