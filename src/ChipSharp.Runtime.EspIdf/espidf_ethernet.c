// The hardware contract's Ethernet section on ESP-IDF (ChipSharp_Runtime_EthernetConnect, _EthernetUseAddress,
// _EthernetConnected, _EthernetAddress, _EthernetDisconnect: src/ChipSharp.Abstractions/HardwareContract.cs,
// "Ethernet"), in a program built with ESP-IDF that uses ChipSharp.Hardware.Ethernet (native Ethernet A:
// src/ChipSharp.Abstractions/EspIdfBuild.cs, the feature "ethernet"). After ESP-IDF v6.1.1's Ethernet example
// (examples/ethernet/basic) and its esp_eth headers (esp_eth_driver.h, esp_eth_mac_esp.h, esp_eth_phy.h,
// esp_eth_netif_glue.h), and the Wi-Fi glue's openeth network (espidf_wifi.c), whose shape this file keeps.
//
// The MAC:
//   - on a board (the generated component defines CHIPSHARP_NET_wifi), the ESP32's EMAC and the board's RMII PHY, on the
//     pins the board file names ("espIdf.ethernet": EspIdfRuntime writes them as the CHIPSHARP_ETH_ defines before this
//     file's first line): the MDIO address, MDC and MDIO, the 50 MHz clock into GPIO 0 from the board's oscillator or out
//     of the ESP32 (EMAC_CLK_EXT_IN, EMAC_CLK_OUT), and the pin the PHY or its oscillator wants low and then high, which
//     ESP-IDF's driver pulses as the PHY's reset pin when the driver is installed, after the EMAC's clock has started
//     (esp_eth_mac_new_esp32 starts it; esp_eth_driver_install calls phy->reset_hw, then mac->init and phy->init:
//     esp_eth.c). The PHY is ESP-IDF's generic IEEE 802.3 one (esp_eth_phy_generic.c), which reads the standard registers
//     alone (BMCR, BMSR, ANAR, ANLPAR: esp_eth_phy_802_3.c), as a LAN8720A has them; the RMII data pins are the EMAC's
//     own (emac_periph.c);
//   - on a test board of the network "openeth" (CHIPSHARP_NET_openeth), QEMU's OpenCores MAC (-nic user,model=open_eth)
//     with the same generic PHY, as the Wi-Fi glue's openeth network has it, so that the contract runs in QEMU; looked
//     for first, as there. Its driver is started once and never stopped: a stop and a start post the driver's own
//     events instead (ETHERNET_EVENT_STOP, then _START and _CONNECTED, whose handlers, esp_netif's and this file's, do
//     what they do for the driver's), because QEMU's model goes back to its first receive descriptor when reception
//     is turned on again (its MODER write with RXEN set) while ESP-IDF's openeth driver keeps its place
//     (esp_eth_mac_openeth.c's emac_opencores_start enables the MAC alone; the EMAC's emac_esp32_start resets its
//     descriptor chain): stopped and started, the frames came late or never (this test board's DHCP after a fixed
//     address had no address in 15 s, "W opencores.emac: RX frame dropped" in the log).
//
// What the contract asks (chipsharp_hardware.h; ChipSharp.Hardware's Ethernet.cs), and how:
//   - Connect starts the driver (esp_eth_start) with lwIP's DHCP client on, and waits for an address
//     (IP_EVENT_ETH_GOT_IP), at most the program's milliseconds (FreeRTOS's ticks from the call, rounded up); the fixed
//     form stops the DHCP client, sets the address, mask, gateway (esp_netif_set_ip_info) and name server
//     (esp_netif_set_dns_info) before the start, and waits for the link (ETHERNET_EVENT_CONNECTED). The time runs out:
//     stopped, false. A Connect while started stops first.
//   - IsConnected and Address: after a Connect that returned true until Disconnect, while the link is up and the address
//     held. A link that goes down and comes back (a cable pulled and put back) is connected again on its own: esp_netif's
//     handlers start DHCP again at the link's return (esp_netif's esp_netif_action_connected), whose address
//     IP_EVENT_ETH_GOT_IP brings; a fixed address is kept.
//   - Disconnect stops the driver and waits until it has (ETHERNET_EVENT_STOP), at most LEAVE_MS: this file's handlers
//     are registered after esp_netif's own (the glue registers those when it is made), and the event loop runs one
//     event's handlers in that order (esp_event.rst), so esp_netif has taken the interface down by then.
//   - Net goes over esp_netif's default interface (espidf_net.c): this one's, or Wi-Fi's station when it is up too
//     (esp_netif_defaults.h: route_prio 100 for the station, 50 for Ethernet).
// Threads: the program's task calls the five functions; ESP-IDF's event task runs the handlers, which write only this
// file's statics and an event group: no managed reference reaches ESP-IDF.
#include <stdint.h>
#include <string.h>
#include "chipsharp_hardware.h"
#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "esp_err.h"
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_eth.h"
#include "esp_eth_netif_glue.h"
#include "soc/soc_caps.h"
#if CHIPSHARP_NET_openeth
#include "esp_eth_mac_openeth.h"
#include "soc/soc.h"
#elif CONFIG_ETH_USE_ESP32_EMAC
#include "esp_eth_mac_esp.h"
#else
#error "Ethernet needs the ESP32's EMAC (CONFIG_ETH_USE_ESP32_EMAC) or a test board's QEMU MAC (CHIPSHARP_NET_openeth)"
#endif

// the tag of what a failed start says in ESP-IDF's log (a warning, never the program's text)
static const char *const TAG = "chipsharp_ethernet";

#define GOT_IP BIT0  // the network gave an address since a Connect cleared it
#define LINK_UP BIT1 // the link came up since a Connect cleared it
#define STOPPED BIT2 // the driver stopped since leave() cleared it

// the longest Disconnect waits for the driver to say it stopped
#define LEAVE_MS 2000

static EventGroupHandle_t events;
static StaticEventGroup_t events_memory;
static esp_eth_handle_t eth;
static esp_netif_t *netif;

static volatile int wanted;   // a Connect gave 1, and no Disconnect or Connect came since
static volatile int link_up;  // ETHERNET_EVENT_CONNECTED to ETHERNET_EVENT_DISCONNECTED or _STOP
static volatile int started;  // esp_eth_start to esp_eth_stop (on QEMU's MAC: their events)
static volatile int fixed;    // the address is the program's, not DHCP's
static volatile chipsharp_u32 address;
static int state; // 0: not started; 1: the driver installed; -1: ESP-IDF refused a step, Connect is false

#if CHIPSHARP_NET_openeth
// QEMU's OpenCores MAC: its mode register, and what it reads when the MAC is there (espidf_wifi.c says where from)
#if SOC_WIFI_SUPPORTED && !SOC_EMAC_SUPPORTED
#define OPENETH_MODER 0x600CD000
#else
#define OPENETH_MODER DR_REG_EMAC_BASE
#endif
#define OPENETH_MODER_DEFAULT 0xa000

static int mac_running; // QEMU's MAC: the driver was started, and is never stopped (the file's first comment says why)
#endif

/// An address from lwIP's order (ip4_addr_t: the first byte lowest in memory) to the contract's (the first byte in the
/// highest 8 bits), and back: the bytes swapped, the chips being little-endian.
static chipsharp_u32 contract_order(uint32_t lwip)
{
    return __builtin_bswap32(lwip);
}

static void on_got_ip(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id;
    const ip_event_got_ip_t *got = data;
    address = contract_order(got->ip_info.ip.addr);
    xEventGroupSetBits(events, GOT_IP);
}

static void on_lost_ip(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    if (!fixed)
    {
        address = 0;
    }
}

static void on_link_up(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    link_up = 1;
    xEventGroupSetBits(events, LINK_UP);
}

static void on_link_down(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    link_up = 0;
}

static void on_stopped(void *argument, esp_event_base_t base, int32_t id, void *data)
{
    (void)argument, (void)base, (void)id, (void)data;
    link_up = 0;
    xEventGroupSetBits(events, STOPPED);
}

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

/// The MAC and the PHY: the board's (the EMAC on its pins), or QEMU's on a test board. Null when ESP-IDF refused one.
static int new_driver(esp_eth_mac_t **mac, esp_eth_phy_t **phy)
{
    eth_mac_config_t mac_config = ETH_MAC_DEFAULT_CONFIG();
    eth_phy_config_t phy_config = ETH_PHY_DEFAULT_CONFIG();
#if CHIPSHARP_NET_openeth
    if (REG_READ(OPENETH_MODER) != OPENETH_MODER_DEFAULT)
    {
        ESP_LOGW(TAG, "QEMU's OpenCores Ethernet MAC is not there (-nic user,model=open_eth)");
        return 0;
    }

    // QEMU's PHY has its link at once and no reset pin (espidf_wifi.c's openeth network says why these two)
    phy_config.autonego_timeout_ms = 100;
    phy_config.reset_gpio_num = -1;
    *mac = esp_eth_mac_new_openeth(&mac_config);
#else
    eth_esp32_emac_config_t emac_config = ETH_ESP32_EMAC_DEFAULT_CONFIG();
    emac_config.smi_gpio.mdc_num = CHIPSHARP_ETH_MDC;
    emac_config.smi_gpio.mdio_num = CHIPSHARP_ETH_MDIO;
    emac_config.clock_config.rmii.clock_mode = CHIPSHARP_ETH_CLOCK_OUT ? EMAC_CLK_OUT : EMAC_CLK_EXT_IN;
    emac_config.clock_config.rmii.clock_gpio = CHIPSHARP_ETH_CLOCK_PIN;
    phy_config.phy_addr = CHIPSHARP_ETH_PHY_ADDRESS;
    // the board's enable or reset pin (-1: none), held low and then waited after as its manual says; 0 for either is
    // the generic driver's own default (10 ms low, 500 ms after: esp_eth_phy_generic.c)
    phy_config.reset_gpio_num = CHIPSHARP_ETH_RESET_PIN;
    phy_config.hw_reset_assert_time_us = CHIPSHARP_ETH_RESET_LOW_MS * 1000;
    phy_config.post_hw_reset_delay_ms = CHIPSHARP_ETH_AFTER_RESET_MS;
    *mac = esp_eth_mac_new_esp32(&emac_config, &mac_config);
#endif
    *phy = esp_eth_phy_new_generic(&phy_config);
    if (*mac == NULL || *phy == NULL)
    {
        ESP_LOGW(TAG, "the Ethernet MAC or PHY could not be made");
        return 0;
    }

    return 1;
}

/// The port's start, once, at the first Connect: the default event loop and esp_netif (either may be there already, a
/// program with Wifi too), the driver, its interface and this file's handlers. True when it started; false (and false at
/// every Connect after it) when ESP-IDF refused a step.
static int start_once(void)
{
    if (state != 0)
    {
        return state > 0;
    }

    state = -1;
    events = xEventGroupCreateStatic(&events_memory);
    if (!ok("esp_netif_init", esp_netif_init()))
    {
        return 0;
    }

    esp_err_t err = esp_event_loop_create_default();
    if (err != ESP_ERR_INVALID_STATE && !ok("esp_event_loop_create_default", err)) // INVALID_STATE: it is there already
    {
        return 0;
    }

    esp_eth_mac_t *mac = NULL;
    esp_eth_phy_t *phy = NULL;
    if (!new_driver(&mac, &phy))
    {
        return 0;
    }

    esp_eth_config_t config = ETH_DEFAULT_CONFIG(mac, phy);
    if (!ok("esp_eth_driver_install", esp_eth_driver_install(&config, &eth)))
    {
        return 0;
    }

    // the glue registers esp_netif's handlers when it is made: this file's come after them
    esp_netif_config_t netif_config = ESP_NETIF_DEFAULT_ETH();
    netif = esp_netif_new(&netif_config);
    esp_eth_netif_glue_handle_t glue = netif == NULL ? NULL : esp_eth_new_netif_glue(eth);
    if (glue == NULL
        || !ok("esp_netif_attach", esp_netif_attach(netif, glue))
        || !ok("register", esp_event_handler_register(ETH_EVENT, ETHERNET_EVENT_CONNECTED, on_link_up, NULL))
        || !ok("register", esp_event_handler_register(ETH_EVENT, ETHERNET_EVENT_DISCONNECTED, on_link_down, NULL))
        || !ok("register", esp_event_handler_register(ETH_EVENT, ETHERNET_EVENT_STOP, on_stopped, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_ETH_GOT_IP, on_got_ip, NULL))
        || !ok("register", esp_event_handler_register(IP_EVENT, IP_EVENT_ETH_LOST_IP, on_lost_ip, NULL)))
    {
        return 0;
    }

    state = 1;
    return 1;
}

/// The ticks to wait for at least <milliseconds> from now: whole periods of configTICK_RATE_HZ rounded up, and one more,
/// as the period now in has begun before now (espidf_wifi.c's).
static uint64_t ticks_for(int64_t milliseconds)
{
    return ((uint64_t)milliseconds * configTICK_RATE_HZ + 999) / 1000 + 1;
}

/// Waits for <bits> of the event group, at most <ticks> ticks: true when they came. In pieces of less than portMAX_DELAY,
/// which is "for ever" (espidf_wifi.c's).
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

/// Stops the driver when it is started, and waits (at most LEAVE_MS) until it says it stopped.
static void leave(void)
{
    wanted = 0;
    if (!started)
    {
        return;
    }

    started = 0;
    xEventGroupClearBits(events, STOPPED);
#if CHIPSHARP_NET_openeth
    if (esp_event_post(ETH_EVENT, ETHERNET_EVENT_STOP, &eth, sizeof eth, portMAX_DELAY) == ESP_OK)
#else
    if (esp_eth_stop(eth) == ESP_OK)
#endif
    {
        wait_ticks(STOPPED, ticks_for(LEAVE_MS));
    }

    link_up = 0;
    address = 0;
}

/// Starts the driver and waits for <bits> (an address, or the link), at most <ticks> from <began>: true when they came,
/// and then the port is the program's (IsConnected); false, and stopped, when the time ran out first.
static int start_and_wait(EventBits_t bits, TickType_t began, uint64_t ticks)
{
    xEventGroupClearBits(events, GOT_IP | LINK_UP);
#if CHIPSHARP_NET_openeth
    if (mac_running)
    {
        // the driver's events of a start and of its link, as esp_eth.c posts them (the handle's address as their data)
        if (!ok("post", esp_event_post(ETH_EVENT, ETHERNET_EVENT_START, &eth, sizeof eth, portMAX_DELAY))
            || !ok("post", esp_event_post(ETH_EVENT, ETHERNET_EVENT_CONNECTED, &eth, sizeof eth, portMAX_DELAY)))
        {
            return 0;
        }
    }
    else if (ok("esp_eth_start", esp_eth_start(eth)))
    {
        mac_running = 1;
    }
    else
    {
        return 0;
    }
#else
    if (!ok("esp_eth_start", esp_eth_start(eth)))
    {
        return 0;
    }
#endif

    started = 1;
    TickType_t spent = xTaskGetTickCount() - began; // the port's start and the leave count inside the time
    if (wait_ticks(bits, ticks > spent ? ticks - spent : 0))
    {
        wanted = 1;
        return 1;
    }

    leave(); // the time ran out first: stopped, and it does not go on trying
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_EthernetConnect(chipsharp_i32 timeout)
{
    TickType_t began = xTaskGetTickCount();
    uint64_t ticks = ticks_for(timeout); // timeout > 0: ChipSharp.Library checked it
    if (!start_once())
    {
        return 0;
    }

    leave(); // a Connect while started stops first
    if (fixed)
    {
        // from a fixed address back to DHCP: the address cleared while the client is stopped, then the client on
        esp_netif_ip_info_t none;
        memset(&none, 0, sizeof none);
        esp_netif_set_ip_info(netif, &none);
        fixed = 0;
    }

    esp_err_t err = esp_netif_dhcpc_start(netif);
    if (err != ESP_ERR_ESP_NETIF_DHCP_ALREADY_STARTED && !ok("esp_netif_dhcpc_start", err))
    {
        return 0;
    }

    return start_and_wait(GOT_IP, began, ticks);
}

chipsharp_i32 ChipSharp_Runtime_EthernetUseAddress(chipsharp_u32 fixed_address, chipsharp_u32 subnet_mask,
    chipsharp_u32 gateway, chipsharp_u32 name_server, chipsharp_i32 timeout)
{
    TickType_t began = xTaskGetTickCount();
    uint64_t ticks = ticks_for(timeout); // timeout > 0, the address not 0: ChipSharp.Library checked them
    if (!start_once())
    {
        return 0;
    }

    leave();
    esp_err_t err = esp_netif_dhcpc_stop(netif);
    if (err != ESP_ERR_ESP_NETIF_DHCP_ALREADY_STOPPED && !ok("esp_netif_dhcpc_stop", err))
    {
        return 0;
    }

    esp_netif_ip_info_t info;
    info.ip.addr = contract_order(fixed_address);
    info.netmask.addr = contract_order(subnet_mask);
    info.gw.addr = contract_order(gateway);
    if (!ok("esp_netif_set_ip_info", esp_netif_set_ip_info(netif, &info)))
    {
        return 0;
    }

    if (name_server != 0)
    {
        esp_netif_dns_info_t dns;
        memset(&dns, 0, sizeof dns);
        dns.ip.type = ESP_IPADDR_TYPE_V4;
        dns.ip.u_addr.ip4.addr = contract_order(name_server);
        if (!ok("esp_netif_set_dns_info", esp_netif_set_dns_info(netif, ESP_NETIF_DNS_MAIN, &dns)))
        {
            return 0;
        }
    }

    fixed = 1;
    address = fixed_address;
    if (start_and_wait(LINK_UP, began, ticks))
    {
        address = fixed_address; // leave() of an earlier start cleared it; the link brings no IP event of its own
        return 1;
    }

    return 0;
}

chipsharp_i32 ChipSharp_Runtime_EthernetConnected(void)
{
    return wanted && link_up && address != 0;
}

chipsharp_u32 ChipSharp_Runtime_EthernetAddress(void)
{
    return ChipSharp_Runtime_EthernetConnected() ? address : 0;
}

void ChipSharp_Runtime_EthernetDisconnect(void)
{
    if (state > 0)
    {
        leave();
    }
}
