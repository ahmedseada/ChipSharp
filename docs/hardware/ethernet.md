# Ethernet

The board's own Ethernet port: a cable to a router or a switch, an IPv4 address from the network's DHCP server or a
fixed one, and [`Net`](net.md) over it, as over Wi-Fi.

```csharp
using ChipSharp.Hardware;

if (Ethernet.Connect())                             // the link, then an address from the router
{
    Console.WriteLine(Ethernet.Address);            // 192.168.1.42
    var socket = Net.Connect("example.com", 80);    // Net as over Wi-Fi
}
```

**Where it runs (native Ethernet A):** the ESP32 boards with an Ethernet port of their own, whose board file names it:
the **WT32-ETH01** (`-t wt32-eth01`) and the **Olimex ESP32-POE** (`-t olimex-esp32-poe`), each a LAN8720A PHY on the
ESP32's own Ethernet MAC. A program that uses `Ethernet` is built as an ESP-IDF app there, as one that uses `Wifi` is
([ESP-IDF builds](../targets/esp-idf.md)). Built for both boards, and its code runs in QEMU (below); **not yet tried on a
real board**. Any other board with an SPI bus can have a W5500 module ([Ethernet (W5500)](../components/ethernet.md)),
whose `UseAddress` takes the fixed address's arguments in the same order. The STM32H743's Ethernet is planned (native
Ethernet B).

## The members

| Member | What it does |
|---|---|
| `Ethernet.Connect(timeoutMilliseconds = 30_000)` | Powers and starts the port, waits for the cable's link and an address from DHCP. True once it has one; false when the time ran out (it stops then). A Connect while connected stops first |
| `Ethernet.Connect(address, subnetMask, gateway, nameServer = default, timeoutMilliseconds = 10_000)` | The same with a fixed address, waiting for the link only. A W5500's `UseAddress` takes the same four in the same order |
| `Ethernet.IsConnected` | After a Connect that returned true, until `Disconnect`: the link is up and the address held |
| `Ethernet.Address` | The board's address; `IpAddress.None` (0.0.0.0) while not connected |
| `Ethernet.Disconnect()` | Stops the port and waits until it has; nothing when not started |

A timeout of 0 or less, or a fixed address of 0.0.0.0, stops the program with the message .NET's
`ArgumentOutOfRangeException` or `ArgumentException` would give. The Connects and `Disconnect` wait, so an interrupt
handler never calls them; `IsConnected` and `Address` do not wait, and a handler may read them.

**How it differs from Wi-Fi: a cable comes back by itself.** After a Connect that returned true, a pulled cable makes
`IsConnected` false, and putting it back makes it true again on its own (with DHCP, once the router has given the
address again; ESP-IDF's network interface asks for it at the link's return), without a new Connect. `Wifi.IsConnected`
stays false after a lost connection until the program calls `Wifi.Connect`. `Disconnect` ends it for Ethernet too.

**With Wi-Fi in the same program** both may be connected at once. `Net` then goes over the interface ESP-IDF prefers,
**Wi-Fi** (its route priority 100 against Ethernet's 50: ESP-IDF v6.1.1's `esp_netif_defaults.h`), and over Ethernet
while Wi-Fi is not connected. On the Olimex ESP32-POE Ethernet runs alone (below).

## The two boards

The PHY's address and pins are the board file's (`"espIdf": { "ethernet": ... }`), never the program's; every pin of
the port is out of the board's pin lists, so `chipsharp check` keeps a program off them, and says what each is for
(`GPIO 25 is the Ethernet PHY's RXD0`). The ESP32's EMAC has its RMII data lines on fixed pins on both: TX_EN 21, TXD0
19, TXD1 22, CRS_DV 27, RXD0 25, RXD1 26 (ESP-IDF v6.1.1's `components/esp_hal_emac/esp32/emac_periph.c`). So the
ESP32's DAC pins (25, 26) are the PHY's: `Dac` has no pin on these boards.

| | WT32-ETH01 (`wt32-eth01`) | Olimex ESP32-POE (`olimex-esp32-poe`) |
|---|---|---|
| PHY, MDIO address | LAN8720A, 1 | LAN8720A, 0 |
| MDC, MDIO | GPIO 23, 18 | GPIO 23, 18 |
| The 50 MHz RMII clock | from the board's oscillator into GPIO 0, enabled by GPIO 16 | out of the ESP32 on GPIO 17 |
| Before the start | GPIO 16 low, then high (ESP-IDF's driver: 10 ms, then 500 ms) | the PHY's reset, GPIO 12, low 300 ms, then 50 ms, after the clock runs |
| Also taken | GPIO 13 (the PHY's RX_ER and its address strap) | |
| Flash, USB | 4 MB; no USB: a 3.3 V USB-to-UART adapter on its debug header | 4 MB; a CH340 on micro-USB; **not isolated: never USB and PoE at once** |
| Sources | Wireless-Tag's datasheet V1.1 and V2 schematic, Espressif's arduino-esp32 variant, ESPHome | Olimex's user manual rev 2.7 (2.7, "Ethernet connector"), its pinout, its revision changes |

**The Olimex ESP32-POE makes the clock with the ESP32, and then Ethernet does not run beside Wi-Fi or Bluetooth.**
ESP-IDF says so of that clock mode (`esp_eth_mac_esp.h`, `EMAC_CLK_OUT`: "ESP32 Errata: If you want the Ethernet to work
with Wi-Fi or BT, don't select ESP32 as RMII CLK output as it would result in clock instability"), so `chipsharp check`
refuses Wifi, WifiAccessPoint, EspNow, Ble and BleSerial in a program that uses Ethernet there:

```
Wi-Fi and Bluetooth LE cannot run beside Ethernet on the target 'olimex-esp32-poe', whose ESP32 makes the Ethernet's clock (GPIO 17): 2 places in the top-level statements (IL_0014 and IL_0051). Espressif's errata: with the ESP32's own clock out to the PHY, Ethernet is unstable beside Wi-Fi or Bluetooth (ESP-IDF v6.1.1, esp_eth_mac_esp.h, EMAC_CLK_OUT). Use Ethernet alone on this board, or a board whose PHY has its own oscillator (-t wt32-eth01).
```

The WT32-ETH01's PHY has its own oscillator: Ethernet, Wifi, Ble and Net in one program build there. The Olimex
board's WROVER variants (PSRAM on GPIO 16 and 17, the clock on GPIO 0) are not this target.

## What `chipsharp check` says elsewhere

```
ChipSharp.Hardware.Ethernet needs the board's own Ethernet port, and the target 'esp32-devkitc' has none: 7 places in Program.Main() (...). Build the program for an ESP32 board with one (-t wt32-eth01, -t olimex-esp32-poe), where a program that uses Ethernet is built with ESP-IDF. On this board, a W5500 module on an SPI bus has Net's members, with DHCP or a fixed address: ChipSharp.Components.W5500 (docs/components/ethernet.md).
```

## The build

A program that calls `Ethernet` on these boards is built as an ESP-IDF app with the feature `ethernet`
(`src/ChipSharp.Abstractions/EspIdfBuild.cs`): the copy of the target has the capability `"ethernet"` for such a program
alone, the generated component requires `esp_eth`, `esp_netif`, `esp_event` and `lwip`, the glue has
`src/ChipSharp.Runtime.EspIdf/espidf_ethernet.c` after the board's pins as defines, and sdkconfig.defaults ends with
`sdkconfig.ethernet`'s line (`CONFIG_ETH_USE_SPI_ETHERNET=n`; the ESP32's EMAC driver is on by default on a chip that has
one). A program with `Net` and `Ethernet` has no Wi-Fi in it: `Net`'s network is the port's. `chipsharp build` says
`wt32-eth01: an ESP-IDF 6.1.1 app, as the program uses net and ethernet (the CPU at 160 MHz)`. Every other program is
built as before, byte for byte.

**The PHY driver** is ESP-IDF's own generic IEEE 802.3 one (`esp_eth_phy_generic.c` over `esp_eth_phy_802_3.c`,
Apache-2.0): it reads the standard registers alone (BMCR, BMSR, ANAR, ANLPAR), which the LAN8720A has, so nothing is
ported and nothing more is installed: `chipsharp setup -t wt32-eth01 --with-wifi` (or `-t olimex-esp32-poe`) installs
the ESP-IDF that builds it.

**What it takes** (ESP-IDF v6.1.1, measured 2026-12-22; the app's share of its 1536 KB partition, and the internal RAM
with the program's 16 KB stack and, where the program makes objects, the 64 KB heap):

| Program | Either board |
|---|---|
| `Ethernet` and `Net`, no object made | 327.0 KB; 81.0 KB of 304.5 KB |
| The examples (`*-web-get`, `*-fixed-address`: they make objects) | 340.3 and 340.9 KB; 145.2 KB (the heap 64 KB) |
| `Ethernet`, `Wifi`, `BleSerial` and `Net` on the WT32-ETH01 | 1006.7 KB; 185.2 KB of 249.7 KB |

For comparison, the ESP32's Wi-Fi web page (`Wifi` and `Net`) is about 780 KB: Ethernet alone is less than half of it,
as the radio's driver is not in the app.

## In QEMU

Espressif's QEMU has no model of the ESP32's EMAC, so the boards' MAC and PHY are build-only. The rest of the code runs:
on a test board of the WT32-ETH01 whose network is QEMU's OpenCores MAC (`"espIdf": { "network": "openeth" }`), the
same glue drives that MAC instead, and `EspIdfEthernetTests` boots a program in QEMU's esp32 machine that gets slirp's
address by DHCP, reaches an echo on the PC by name and by address, stops, starts again with a fixed address and reaches
it from there, and gets the DHCP address back. On that MAC the driver is started once and a stop and a start post the
driver's own events: QEMU's model goes back to its first receive descriptor when reception is turned on again, and
ESP-IDF's openeth driver does not (the EMAC's driver resets its descriptor chain at each start), so a real stop and start
there lost frames.

## On the board

The examples' READMEs are the first run's checklists:
[`wt32-eth01-web-get`](../../examples/wt32-eth01-web-get/README.md),
[`wt32-eth01-fixed-address`](../../examples/wt32-eth01-fixed-address/README.md),
[`olimex-esp32-poe-web-get`](../../examples/olimex-esp32-poe-web-get/README.md),
[`olimex-esp32-poe-fixed-address`](../../examples/olimex-esp32-poe-fixed-address/README.md). On each board:

1. The web page with DHCP: `Ethernet.Connect: True` with the router's address, then the page's status `HTTP/1.1 200 OK`.
2. The cable pulled and put back: `The cable is out`, then `The cable is back` with the address, by itself.
3. The fixed address (your network's four in `Program.cs`): the same page from that address.
4. On the WT32-ETH01, the web page example with `Wifi.Connect` added before it: both connect, and the page comes over
   Wi-Fi (Net's preferred interface); with Wi-Fi off, over Ethernet.

## Inside

For contributors. `espidf_ethernet.c` keeps the Wi-Fi glue's openeth shape: the default event loop and esp_netif (either
may be there already, in a program with Wifi too), the driver (`esp_eth_mac_new_esp32` with the board's MDC, MDIO and
clock, `esp_eth_phy_new_generic` with its address and its enable or reset pin), the interface (`ESP_NETIF_DEFAULT_ETH`,
attached through `esp_eth_new_netif_glue`), then this file's handlers after esp_netif's: the link's events and the
address's. `IsConnected` is a Connect's success, the link and the address together. The fixed address stops the DHCP
client and sets the address, mask, gateway and name server before the start; a DHCP Connect after it clears them and
starts the client again. ESP-IDF's driver starts the EMAC's clock when the MAC is made and pulses the PHY's reset pin
when it is installed, so the Olimex board's PHY leaves reset with its clock running, as its manual asks.
