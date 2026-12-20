// Version 0 of the Wi-Fi glue of an ESP-IDF build (Wi-Fi wave 1's interface commit): the Wi-Fi prototype's
// chipsharp_idf_wifi.c as it was (D:/Projects/Embedded/ChipSharp-research/wifi-prototype/idf-app/components/
// chipsharp/chipsharp_idf_wifi.c), renamed. Wave 1's Wi-Fi piece completes it.
//
// Prototype: the contract's Wi-Fi section on ESP-IDF (ChipSharp_Runtime_WifiConnect, _WifiConnected, _WifiAddress,
// _WifiDisconnect). CHIPSHARP_NET_wifi: the chip's radio, ESP-IDF's station join (esp_netif, the default event loop,
// esp_wifi_init/set_config/start/connect, IP_EVENT_STA_GOT_IP from DHCP). CHIPSHARP_NET_openeth: the same contract and
// waits on QEMU's OpenCores Ethernet MAC instead of the radio (IP_EVENT_ETH_GOT_IP from slirp's DHCP server), so the
// IP and DHCP half runs without a board. CHIPSHARP_NET_none: no network, Connect is false (the size baseline).
#include <string.h>
#include <stdio.h>
#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "esp_err.h"
#include "esp_event.h"
#include "esp_netif.h"
#include "chipsharp_hardware.h"
#if CHIPSHARP_NET_wifi
#include "esp_wifi.h"
#include "nvs_flash.h"
#elif CHIPSHARP_NET_openeth
#include "esp_eth.h"
#include "esp_eth_mac_openeth.h"
#include "esp_eth_netif_glue.h"
#endif

void chipsharp_idf_report(const char *when);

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

#else

#define GOT_IP BIT0

static EventGroupHandle_t events;
static volatile int connected;  // a Connect gave 1, and the connection has not been lost or left since
static volatile int connecting; // inside Connect: a lost association is tried again until the time runs out
static volatile chipsharp_u32 address;
static int started;
#if CHIPSHARP_NET_openeth
static esp_eth_handle_t eth;
#endif

static void step(const char *what, esp_err_t err)
{
    printf("[idf] %s: %s\n", what, esp_err_to_name(err));
}

static void on_event(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument;
#if CHIPSHARP_NET_wifi
    if (base == WIFI_EVENT && id == WIFI_EVENT_STA_DISCONNECTED)
    {
        const wifi_event_sta_disconnected_t *lost = data;
        printf("[idf] WIFI_EVENT_STA_DISCONNECTED, reason %d\n", lost->reason);
        connected = 0;
        address = 0;
        if (connecting)
        {
            esp_wifi_connect();
        }

        return;
    }
#endif
    if (base == IP_EVENT && (id == IP_EVENT_STA_GOT_IP || id == IP_EVENT_ETH_GOT_IP))
    {
        const ip_event_got_ip_t *got = data;
        const unsigned char *b = (const unsigned char *)&got->ip_info.ip.addr; // network order: 192 first
        address = (chipsharp_u32)b[0] << 24 | (chipsharp_u32)b[1] << 16 | (chipsharp_u32)b[2] << 8 | b[3];
        printf("[idf] IP_EVENT_%s_GOT_IP " IPSTR "\n", id == IP_EVENT_STA_GOT_IP ? "STA" : "ETH", IP2STR(&got->ip_info.ip));
        xEventGroupSetBits(events, GOT_IP);
    }
    else if (base == IP_EVENT && (id == IP_EVENT_STA_LOST_IP || id == IP_EVENT_ETH_LOST_IP))
    {
        connected = 0;
        address = 0;
    }
}

static int start_once(void)
{
    if (started)
    {
        return 1;
    }

    chipsharp_idf_report("before the network's start");
    events = xEventGroupCreate();
    step("esp_netif_init", esp_netif_init());
    step("esp_event_loop_create_default", esp_event_loop_create_default());
    step("register IP_EVENT", esp_event_handler_register(IP_EVENT, ESP_EVENT_ANY_ID, on_event, NULL));
#if CHIPSHARP_NET_wifi
    esp_err_t err = nvs_flash_init();
    if (err == ESP_ERR_NVS_NO_FREE_PAGES || err == ESP_ERR_NVS_NEW_VERSION_FOUND)
    {
        nvs_flash_erase();
        err = nvs_flash_init();
    }

    step("nvs_flash_init", err);
    esp_netif_create_default_wifi_sta();
    wifi_init_config_t config = WIFI_INIT_CONFIG_DEFAULT();
    err = esp_wifi_init(&config);
    step("esp_wifi_init", err);
    if (err != ESP_OK)
    {
        return 0;
    }

    chipsharp_idf_report("after esp_wifi_init");
    step("register WIFI_EVENT", esp_event_handler_register(WIFI_EVENT, ESP_EVENT_ANY_ID, on_event, NULL));
    step("esp_wifi_set_storage", esp_wifi_set_storage(WIFI_STORAGE_RAM));
    step("esp_wifi_set_mode", esp_wifi_set_mode(WIFI_MODE_STA));
    err = esp_wifi_start();
    step("esp_wifi_start", err);
    if (err != ESP_OK)
    {
        return 0;
    }
#else
    eth_mac_config_t mac_config = ETH_MAC_DEFAULT_CONFIG();
    eth_phy_config_t phy_config = ETH_PHY_DEFAULT_CONFIG();
    phy_config.autonego_timeout_ms = 100;
    esp_eth_mac_t *mac = esp_eth_mac_new_openeth(&mac_config);
    esp_eth_phy_t *phy = esp_eth_phy_new_generic(&phy_config);
    esp_eth_config_t config = ETH_DEFAULT_CONFIG(mac, phy);
    esp_err_t err = esp_eth_driver_install(&config, &eth);
    step("esp_eth_driver_install (openeth)", err);
    if (err != ESP_OK)
    {
        return 0;
    }

    esp_netif_config_t netif_config = ESP_NETIF_DEFAULT_ETH();
    esp_netif_t *netif = esp_netif_new(&netif_config);
    step("esp_netif_attach", esp_netif_attach(netif, esp_eth_new_netif_glue(eth)));
#endif
    chipsharp_idf_report("after the network's start");
    started = 1;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_WifiConnect(const chipsharp_u8 *name, chipsharp_i32 name_count,
    const chipsharp_u8 *password, chipsharp_i32 password_count, chipsharp_i32 timeout)
{
    if (!start_once())
    {
        return 0;
    }

    if (connected)
    {
        ChipSharp_Runtime_WifiDisconnect();
    }

    xEventGroupClearBits(events, GOT_IP);
    connecting = 1;
#if CHIPSHARP_NET_wifi
    wifi_config_t config;
    memset(&config, 0, sizeof config);
    memcpy(config.sta.ssid, name, (size_t)name_count);         // 0 to 32 bytes: ChipSharp.Library checked them
    memcpy(config.sta.password, password, (size_t)password_count); // 0 to 64
    config.sta.threshold.authmode = password_count != 0 ? WIFI_AUTH_WPA2_PSK : WIFI_AUTH_OPEN;
    step("esp_wifi_set_config", esp_wifi_set_config(WIFI_IF_STA, &config));
    step("esp_wifi_connect", esp_wifi_connect());
#else
    (void)name, (void)name_count, (void)password, (void)password_count;
    step("esp_eth_start", esp_eth_start(eth));
#endif
    EventBits_t bits = xEventGroupWaitBits(events, GOT_IP, pdFALSE, pdTRUE, pdMS_TO_TICKS(timeout));
    connecting = 0;
    if ((bits & GOT_IP) != 0)
    {
        connected = 1;
        chipsharp_idf_report("connected");
        return 1;
    }

    printf("[idf] Connect: no address within %d ms\n", (int)timeout);
#if CHIPSHARP_NET_wifi
    esp_wifi_disconnect();
#else
    esp_eth_stop(eth);
#endif
    connected = 0;
    address = 0;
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
    if (!started || !connected)
    {
        return;
    }

    connected = 0;
    address = 0;
#if CHIPSHARP_NET_wifi
    esp_wifi_disconnect();
#else
    esp_eth_stop(eth);
#endif
}

#endif
