// The hardware contract's Wi-Fi section on ESP-IDF (ChipSharp_Runtime_WifiConnect, _WifiConnected, _WifiAddress,
// _WifiDisconnect: src/ChipSharp.Abstractions/HardwareContract.cs, "Wi-Fi"), in a program built with ESP-IDF
// (src/ChipSharp.Abstractions/EspIdfBuild.cs). Grown from the Wi-Fi prototype's chipsharp_idf_wifi.c (version 0;
// D:/Projects/Embedded/ChipSharp-research/wifi-prototype/idf-app/components/chipsharp/), after ESP-IDF v6.1.1's station
// example (examples/wifi/getting_started/station/main/station_example_main.c) and the Wi-Fi study, section 2.5.
//
// The network is the build's (EspIdfBuild.Network: the generated component defines CHIPSHARP_NET_<network> as 1):
//   CHIPSHARP_NET_wifi     the chip's radio as a station: esp_netif's default station, the default event loop,
//                          esp_wifi_init/set_config/start/connect, the address from DHCP (IP_EVENT_STA_GOT_IP);
//   CHIPSHARP_NET_openeth  the same contract and waits on QEMU's OpenCores Ethernet MAC (-nic user,model=open_eth;
//                          IP_EVENT_ETH_GOT_IP from slirp's DHCP server), so that the IP and DHCP half runs without a
//                          board: QEMU cannot run the radio, whose PHY calibration never ended in 150 s (the study, 2.8);
//   CHIPSHARP_NET_none     no network: Connect is false at once (the size baseline).
//
// What the contract asks (chipsharp_hardware.h; ChipSharp.Hardware's Wifi.cs), and how:
//   - Connect joins and waits for an address, at most the program's milliseconds (counted in FreeRTOS's ticks from the
//     call, rounded up, so never less), and is false when the time runs out first, leaving the network then (it does not go on trying). While it
//     waits, an association lost (WIFI_EVENT_STA_DISCONNECTED: a wrong password, no such network yet, the AP's refusal)
//     is tried again (esp_wifi_connect from the event's handler, as the station example does), until the time runs out.
//     A Connect while connected (or still on the network) leaves it first.
//   - The threshold: WPA2-PSK when there is a password, which also accepts WPA3-SAE (SAE's PWE both ways, the station
//     example's default) while CONFIG_ESP_WIFI_ENABLE_WPA3_SAE is on (its default: esp_wifi's Kconfig); an open network
//     for "" (the study, 2.5). The name and password are 0 to 32 and 0 to 64 bytes, which ChipSharp.Library checked: they
//     fill wifi_sta_config_t's ssid[32] and password[64] exactly (esp_wifi_types_generic.h).
//   - The network's name and password stay in RAM: esp_wifi_set_storage(WIFI_STORAGE_RAM), and sdkconfig.wifi turns
//     Wi-Fi's NVS off (CONFIG_ESP_WIFI_NVS_ENABLED=n). NVS itself is still initialized (erased and again when it is full
//     or of another version, as the example does): the PHY keeps its calibration data there
//     (CONFIG_ESP_PHY_CALIBRATION_AND_DATA_STORAGE, default y: esp_phy's Kconfig says NVS is then read at start).
//   - The reason of the last WIFI_EVENT_STA_DISCONNECTED (wifi_event_sta_disconnected_t.reason, e.g. 15 for a wrong
//     password's 4-way handshake timeout, 201 no AP found: wifi_err_reason_t) is kept for a later API and a debugger
//     (chipsharp_espidf_wifi_reason), never printed: the program's console has the program's text only. The station's own
//     leave (WIFI_REASON_ASSOC_LEAVE, 8: "Deassociated due to leaving") does not replace it, so that after a Connect
//     whose time ran out it still says why the joins failed.
//   - IsConnected and Address: true and the address from a Connect that returned true until Disconnect or the
//     connection is lost (STA_DISCONNECTED, a lost address, the cable's link down); never joined again on its own.
//   - Disconnect leaves and waits until it has (WIFI_EVENT_STA_DISCONNECTED; ETHERNET_EVENT_STOP), at most
//     LEAVE_MS: this glue's handlers are registered for each event after esp_netif's own, and the event loop runs the
//     handlers of one event in that order (ESP-IDF's esp_event.rst, "Handler Registration and Handler Dispatch Order"),
//     so that when Disconnect returns, esp_netif has taken the interface down and logged what it logs.
//   - On the ESP32-C5 (5 GHz: SOC_WIFI_SUPPORT_5G), the band mode is set to 2.4 and 5 GHz (WIFI_BAND_MODE_AUTO), whose
//     default ESP-IDF does not document (the study, 2.6); built in wave 2.
// With WifiAccessPoint or EspNow in the program, start_once starts the driver through espidf_radio.c (espidf_radio.h).
// Threads: the program's task (core 1) calls the four functions; ESP-IDF's event task (sys_evt, core 0) runs the
// handlers, which write only this file's statics and an event group: no managed reference ever reaches ESP-IDF (the
// study, 2.4). A mutex orders the handler's retry against Connect's end, so that no retry starts after Connect left.
#include <stdint.h>
#include <string.h>
#include "chipsharp_hardware.h"

/// The reason the radio gave when it last left or refused a network (wifi_event_sta_disconnected_t.reason, ESP-IDF's
/// wifi_err_reason_t); 0 when it gave none since the last Connect. For a later API and a debugger: never printed.
unsigned chipsharp_espidf_wifi_reason(void);

#if CHIPSHARP_NET_none

chipsharp_i32 ChipSharp_Runtime_WifiConnect(const chipsharp_u8 *name, chipsharp_i32 name_count,
    const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 timeout)
{
    (void)name, (void)name_count, (void)password, (void)password_count, (void)timeout;
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_WifiConnected(void) { return 0; }
chipsharp_u32 ChipSharp_Runtime_WifiAddress(void) { return 0; }
void ChipSharp_Runtime_WifiDisconnect(void) { }
unsigned chipsharp_espidf_wifi_reason(void) { return 0; }

#else

#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "freertos/semphr.h"
#include "esp_err.h"
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#if CHIPSHARP_NET_wifi
#include "esp_wifi.h"
#include "nvs_flash.h"
#include "soc/soc_caps.h"
#elif CHIPSHARP_NET_openeth
#include "esp_eth.h"
#include "esp_eth_mac_openeth.h"
#include "esp_eth_netif_glue.h"
#include "soc/soc.h"
#include "soc/soc_caps.h"
#else
#error "The generated component defines one of CHIPSHARP_NET_wifi, CHIPSHARP_NET_openeth, CHIPSHARP_NET_none as 1"
#endif

// the tag of what a failed start says in ESP-IDF's log (a warning, never the program's text)
static const char *const TAG = "chipsharp_wifi";

#define GOT_IP BIT0 // the network gave an address since Connect cleared it
#define LEFT BIT1   // the network was left (the Ethernet driver stopped) since leave() cleared it

// the longest Disconnect waits for the network to say it was left
#define LEAVE_MS 2000

static EventGroupHandle_t events;
static StaticEventGroup_t events_memory;
static SemaphoreHandle_t retry_lock;
static StaticSemaphore_t retry_lock_memory;

static volatile int connected;       // a Connect gave 1, and the connection has not been lost or left since
static volatile int connecting;      // inside Connect: a lost association is tried again until the time runs out
static volatile int on_network;      // associated (the radio: STA_CONNECTED to STA_DISCONNECTED), started (the MAC)
static volatile chipsharp_u32 address;
static volatile uint8_t last_reason; // the last WIFI_EVENT_STA_DISCONNECTED's reason; 0 for none
static int state;                    // 0: not started; 1: started; -1: ESP-IDF refused the start, Connect is false
#if CHIPSHARP_NET_openeth
static esp_eth_handle_t eth;
// QEMU's MAC is started once (the first Connect) and never stopped: a leave and a join post the driver's own events
// instead (ETHERNET_EVENT_STOP; _START and _CONNECTED), whose handlers, esp_netif's and this file's, do what they do for
// the driver's, as espidf_ethernet.c does. QEMU's model goes back to its first receive descriptor when reception is
// turned on again (its MODER write with RXEN set), while ESP-IDF's openeth driver keeps its place
// (esp_eth_mac_openeth.c's emac_opencores_start enables the MAC alone; cur_rx_desc stays): stopped and started with the
// two apart, frames came late or never (a Connect after the third Disconnect had no address in 10 s).
static int mac_running;

// QEMU's OpenCores MAC: its mode register, and what it reads when the MAC is there (ESP-IDF v6.1.1's
// components/esp_eth/src/openeth/: openeth.h's OPENETH_MODER_REG at DR_REG_EMAC_BASE and OPENETH_MODER_DEFAULT 0xa000;
// esp_openeth.h's DR_REG_EMAC_BASE 0x600CD000 on a chip with Wi-Fi and no EMAC, soc/reg_base.h's on the ESP32). QEMU
// has the MAC only with -nic user,model=open_eth; without it the register reads 0, and the driver's own check aborts
// (esp_eth_mac_openeth.c, emac_opencores_init), so this glue looks first and Connect is false instead.
#if SOC_WIFI_SUPPORTED && !SOC_EMAC_SUPPORTED
#define OPENETH_MODER 0x600CD000
#else
#define OPENETH_MODER DR_REG_EMAC_BASE
#endif
#define OPENETH_MODER_DEFAULT 0xa000
#endif

unsigned chipsharp_espidf_wifi_reason(void)
{
    return last_reason;
}

/// The address of an IP event, its first byte the highest (192.168.1.42 is 0xC0A8012A, as IpAddress.Value has it):
/// lwIP keeps it in network order, 192 first (ip4_addr_t).
static chipsharp_u32 address_of(const ip_event_got_ip_t *got)
{
    const unsigned char *b = (const unsigned char *)&got->ip_info.ip.addr;
    return (chipsharp_u32)b[0] << 24 | (chipsharp_u32)b[1] << 16 | (chipsharp_u32)b[2] << 8 | b[3];
}

static void on_got_ip(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id;
    address = address_of(data);
    xEventGroupSetBits(events, GOT_IP);
}

static void on_lost_ip(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    connected = 0;
    address = 0;
}

#if CHIPSHARP_NET_wifi

static void on_associated(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    on_network = 1;
}

static void on_disconnected(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id;
    const wifi_event_sta_disconnected_t *lost = data;
    if (lost->reason != WIFI_REASON_ASSOC_LEAVE)
    {
        last_reason = lost->reason; // why a join failed, or why the network dropped the station; not this glue's leave
    }

    connected = 0;
    address = 0;
    on_network = 0;
    xSemaphoreTake(retry_lock, portMAX_DELAY);
    if (connecting)
    {
        esp_wifi_connect(); // tried again until Connect's time runs out (the station example's retry)
    }

    xSemaphoreGive(retry_lock);
    xEventGroupSetBits(events, LEFT);
}

#else

static void on_stopped(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    connected = 0;
    address = 0;
    xEventGroupSetBits(events, LEFT);
}

static void on_link_down(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    connected = 0;
    address = 0;
}

#endif

/// ESP-IDF's result of a step: true for ESP_OK; else false, with a warning in ESP-IDF's log.
static int ok(const char *what, esp_err_t err)
{
    if (err == ESP_OK)
    {
        return 1;
    }

    ESP_LOGW(TAG, "%s: %s", what, esp_err_to_name(err));
    return 0;
}

/// The network's start, once, at the first Connect: true when it started; false (and false at every Connect after it)
/// when ESP-IDF refused a step.
static int start_once(void)
{
    if (state != 0)
    {
        return state > 0;
    }

    state = -1;
    events = xEventGroupCreateStatic(&events_memory);
    retry_lock = xSemaphoreCreateMutexStatic(&retry_lock_memory);
    if (!ok("esp_netif_init", esp_netif_init()))
    {
        return 0;
    }

    esp_err_t err = esp_event_loop_create_default();
    if (err != ESP_ERR_INVALID_STATE && !ok("esp_event_loop_create_default", err)) // INVALID_STATE: it is there already
    {
        return 0;
    }

#if CHIPSHARP_NET_wifi
    err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        nvs_flash_erase();
        err = nvs_flash_init();
    }

    if (!ok("nvs_flash_init", err))
    {
        return 0;
    }

    // esp_netif's station registers its default handlers: this file's come after them
    if (esp_netif_create_default_wifi_sta() == NULL)
    {
        ESP_LOGW(TAG, "esp_netif_create_default_wifi_sta failed");
        return 0;
    }

    wifi_init_config_t config = WIFI_INIT_CONFIG_DEFAULT();
    if (!ok("esp_wifi_init", esp_wifi_init(&config))
        || !ok("register", esp_event_handler_register(WIFI_EVENT, WIFI_EVENT_STA_CONNECTED, on_associated, NULL))
        || !ok("register", esp_event_handler_register(WIFI_EVENT, WIFI_EVENT_STA_DISCONNECTED, on_disconnected, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_STA_GOT_IP, on_got_ip, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_STA_LOST_IP, on_lost_ip, NULL))
        || !ok("esp_wifi_set_storage", esp_wifi_set_storage(WIFI_STORAGE_RAM))
        || !ok("esp_wifi_set_mode", esp_wifi_set_mode(WIFI_MODE_STA))
        || !ok("esp_wifi_start", esp_wifi_start()))
    {
        return 0;
    }

#if SOC_WIFI_SUPPORT_5G
    if (!ok("esp_wifi_set_band_mode", esp_wifi_set_band_mode(WIFI_BAND_MODE_AUTO)))
    {
        return 0;
    }
#endif
#else
    if (REG_READ(OPENETH_MODER) != OPENETH_MODER_DEFAULT)
    {
        ESP_LOGW(TAG, "QEMU's OpenCores Ethernet MAC is not there (-nic user,model=open_eth)");
        return 0;
    }

    eth_mac_config_t mac_config = ETH_MAC_DEFAULT_CONFIG();
    eth_phy_config_t phy_config = ETH_PHY_DEFAULT_CONFIG();
    // QEMU's PHY has its link at once (the prototype's 100 ms), and no reset pin: ETH_PHY_DEFAULT_CONFIG's is GPIO 5
    // (esp_eth_phy.h), which the generic PHY would pull low for 10 ms and then wait 500 ms after
    // (esp_eth_phy_generic.c's DEFAULT_PHY_GENERIC_RESET_ASSERTION_TIME_US, _POST_RESET_DELAY_MS), on a pin the program
    // may use
    phy_config.autonego_timeout_ms = 100;
    phy_config.reset_gpio_num = -1;
    esp_eth_mac_t *mac = esp_eth_mac_new_openeth(&mac_config);
    esp_eth_phy_t *phy = esp_eth_phy_new_generic(&phy_config);
    if (mac == NULL || phy == NULL)
    {
        ESP_LOGW(TAG, "esp_eth_mac_new_openeth or esp_eth_phy_new_generic failed");
        return 0;
    }

    esp_eth_config_t config = ETH_DEFAULT_CONFIG(mac, phy);
    if (!ok("esp_eth_driver_install", esp_eth_driver_install(&config, &eth)))
    {
        return 0;
    }

    // the glue registers esp_netif's handlers when it is made: this file's come after them
    esp_netif_config_t netif_config = ESP_NETIF_DEFAULT_ETH();
    esp_netif_t *netif = esp_netif_new(&netif_config);
    esp_eth_netif_glue_handle_t glue = netif == NULL ? NULL : esp_eth_new_netif_glue(eth);
    if (glue == NULL
        || !ok("esp_netif_attach", esp_netif_attach(netif, glue))
        || !ok("register", esp_event_handler_register(ETH_EVENT, ETHERNET_EVENT_STOP, on_stopped, NULL))
        || !ok("register", esp_event_handler_register(ETH_EVENT, ETHERNET_EVENT_DISCONNECTED, on_link_down, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_ETH_GOT_IP, on_got_ip, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_ETH_LOST_IP, on_lost_ip, NULL)))
    {
        return 0;
    }
#endif
    state = 1;
    return 1;
}

/// The ticks to wait for at least <milliseconds> from now: whole periods of configTICK_RATE_HZ rounded up, and one more,
/// as the period now in has begun before now. (FreeRTOS's ticks, not esp_timer: the generated component requires only
/// the feature's components, EspIdfBuild.Wifi's, and every component has FreeRTOS.)
static uint64_t ticks_for(int64_t milliseconds)
{
    return ((uint64_t)milliseconds * configTICK_RATE_HZ + 999) / 1000 + 1;
}

/// Waits for <bits> of the event group, at most <ticks> ticks (from ticks_for): true when they came. In pieces of less
/// than portMAX_DELAY, which is "for ever".
static int wait_ticks(EventBits_t bits, uint64_t ticks)
{
    while (ticks > 0)
    {
        TickType_t piece = ticks >= (uint64_t)portMAX_DELAY ? portMAX_DELAY - 1 : (TickType_t)ticks;
        TickType_t before = xTaskGetTickCount();
        if ((xEventGroupWaitBits(events, bits, pdFALSE, pdTRUE, piece) & bits) == bits)
        {
            return 1;
        }

        TickType_t waited = xTaskGetTickCount() - before;
        ticks -= waited < ticks ? waited : ticks;
    }

    return (xEventGroupGetBits(events) & bits) == bits;
}

/// Leaves the network: stops an attempt to join it, and when on it (associated; the MAC started), waits (at most
/// LEAVE_MS) until it says it was left.
static void leave(void)
{
    connected = 0;
    address = 0;
    int on = on_network;
    xEventGroupClearBits(events, LEFT);
#if CHIPSHARP_NET_wifi
    if (esp_wifi_disconnect() != ESP_OK || !on)
    {
        return; // not associated: an attempt stopped, or nothing to leave
    }
#else
    if (!on)
    {
        return;
    }

    on_network = 0;
    // the driver's stop event, as esp_eth.c posts it (the handle's address as its data), not esp_eth_stop: mac_running
    if (esp_event_post(ETH_EVENT, ETHERNET_EVENT_STOP, &eth, sizeof eth, portMAX_DELAY) != ESP_OK)
    {
        return;
    }
#endif
    wait_ticks(LEFT, ticks_for(LEAVE_MS));
}

chipsharp_i32 ChipSharp_Runtime_WifiConnect(const chipsharp_u8 *name, chipsharp_i32 name_count,
    const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 timeout)
{
    TickType_t began = xTaskGetTickCount();
    uint64_t ticks = ticks_for(timeout); // timeout > 0: ChipSharp.Library checked it
    if (!start_once())
    {
        return 0;
    }

    leave(); // a Connect while connected, or still on the network, leaves it first
    xEventGroupClearBits(events, GOT_IP);
    last_reason = 0;
#if CHIPSHARP_NET_wifi
    wifi_config_t config;
    memset(&config, 0, sizeof config);
    memcpy(config.sta.ssid, name, (size_t)name_count);             // 0 to 32 bytes: ChipSharp.Library checked them
    memcpy(config.sta.password, password, (size_t)password_count); // 0 to 64
    config.sta.threshold.authmode = password_count != 0 ? WIFI_AUTH_WPA2_PSK : WIFI_AUTH_OPEN;
    config.sta.sae_pwe_h2e = WPA3_SAE_PWE_BOTH;
    if (!ok("esp_wifi_set_config", esp_wifi_set_config(WIFI_IF_STA, &config)))
    {
        return 0;
    }

    connecting = 1;
    if (!ok("esp_wifi_connect", esp_wifi_connect()))
    {
        connecting = 0;
        return 0;
    }
#else
    (void)name, (void)name_count, (void)password, (void)password_count;
    connecting = 1;
    if (mac_running)
    {
        // the driver's events of a start and of its link, as esp_eth.c posts them: the MAC runs since the first Connect
        if (!ok("post", esp_event_post(ETH_EVENT, ETHERNET_EVENT_START, &eth, sizeof eth, portMAX_DELAY))
            || !ok("post", esp_event_post(ETH_EVENT, ETHERNET_EVENT_CONNECTED, &eth, sizeof eth, portMAX_DELAY)))
        {
            connecting = 0;
            return 0;
        }
    }
    else if (ok("esp_eth_start", esp_eth_start(eth)))
    {
        mac_running = 1;
    }
    else
    {
        connecting = 0;
        return 0;
    }

    on_network = 1;
#endif
    TickType_t spent = xTaskGetTickCount() - began; // the network's start and the leave count inside the time
    int joined = wait_ticks(GOT_IP, ticks > spent ? ticks - spent : 0);
    xSemaphoreTake(retry_lock, portMAX_DELAY); // no retry starts after this
    connecting = 0;
    xSemaphoreGive(retry_lock);
    if (joined)
    {
        connected = 1;
        return 1;
    }

    leave(); // the time ran out first: not connected, and it does not go on trying (Wifi.Connect's contract)
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_WifiConnected(void)
{
    return connected;
}

chipsharp_u32 ChipSharp_Runtime_WifiAddress(void)
{
    return connected ? address : 0;
}

void ChipSharp_Runtime_WifiDisconnect(void)
{
    if (state > 0)
    {
        leave();
    }
}

#endif
