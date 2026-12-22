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

**Where it runs:** four boards with an Ethernet port of their own, whose board file names it.

- **The ESP32's MAC (native Ethernet A):** the **WT32-ETH01** (`-t wt32-eth01`) and the **Olimex ESP32-POE**
  (`-t olimex-esp32-poe`), each a LAN8720A PHY on the ESP32's own Ethernet MAC. A program that uses `Ethernet` is built
  as an ESP-IDF app there, as one that uses `Wifi` is ([ESP-IDF builds](../targets/esp-idf.md)). Built for both boards,
  and its code runs in QEMU (below).
- **The STM32H743's MAC (native Ethernet B):** the **NUCLEO-H743ZI2** (`-t nucleo-h743zi2`), whose PHY is on the board,
  and the **WeAct MiniSTM32H743 with a LAN8720 module** wired to it (`-t weact-h743-lan8720`). A program that uses
  `Ethernet` or `Net` there is built with **lwIP 2.1.3**, which `chipsharp setup -t <board>` downloads, and ChipSharp's
  own MAC driver; no ESP-IDF, no RTOS. Built for both boards, and two Nucleos talk TCP and UDP in Renode (below).

**None is tried on a real board yet.** Any other board with an SPI bus can have a W5500 module
([Ethernet (W5500)](../components/ethernet.md)), whose `UseAddress` takes the fixed address's arguments in the same
order.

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

**On the STM32H743, call Net or Ethernet often.** lwIP runs only inside the program's calls of `Ethernet` and `Net`
(and their waits): there is no interrupt and no thread behind it. So a program with a connection open, or one that
should answer a ping or keep its DHCP address, calls one of them every few hundred milliseconds at least:
`Ethernet.IsConnected` in its loop does it, as the examples' loop does every 250 ms. Between calls, frames wait in the
MAC's four receive buffers, and the ones after them are lost (TCP sends them again). On the ESP32, ESP-IDF's own task
runs the network, and nothing of this applies.

**With Wi-Fi in the same program** (the ESP32's boards) both may be connected at once. `Net` then goes over the interface ESP-IDF prefers,
**Wi-Fi** (its route priority 100 against Ethernet's 50: ESP-IDF v6.1.1's `esp_netif_defaults.h`), and over Ethernet
while Wi-Fi is not connected. On the Olimex ESP32-POE Ethernet runs alone (below).

## The ESP32 boards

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

## The STM32H743 boards

The port's pins, its PHY's address (`"auto"`: the driver asks each of the 32 until one answers) and the 32 KB of RAM its
DMA uses are the board file's (`"ethernet": { ... }`), never the program's. Every pin of the port is out of the board's
pin lists, so `chipsharp check` keeps a program off them. The chip's RMII lines are on alternate function 11 (DS12110
Rev 11, Table 10); the 50 MHz reference clock comes from the PHY side into PA1 on both boards.

| | NUCLEO-H743ZI2 (`nucleo-h743zi2`) | WeAct H743 + LAN8720 module (`weact-h743-lan8720`) |
|---|---|---|
| Chip | STM32H743ZI (LQFP144, ports A to G) | STM32H743VI (LQFP100, ports A to E) |
| PHY | on the board (U15), its RJ45 jack CN14 | the module's LAN8720A and jack, by wires |
| MDC, MDIO, REF_CLK, CRS_DV | PC1, PA2, PA1, PA7 | PC1, PA2, PA1, PA7 |
| RXD0, RXD1 | PC4, PC5 | PC4, PC5 |
| TX_EN, TXD0, TXD1 | PG11, PG13, PB13 | PB11, PB12, PB13 (no port G on the LQFP100) |
| Clock | the ST-LINK's 8 MHz (a bypass HSE) to 400 MHz | the board's 25 MHz crystal to 400 MHz |
| Console | the ST-LINK's virtual COM port (USART3, PD8 and PD9) | USART1, PA9 and PA10, by a USB-to-UART adapter |
| Flasher | the board's STLINK-V3E | an ST-LINK on the SWD header |
| Sources | ST's UM2407 Rev 6 (7.5, 7.6, Tables 10 and 13) | the module's pin names; DS12110 Table 10 |

**On the Nucleo, JP6 and SB72 must be on** (UM2407 7.6.7); they are as the board comes. The board's DAC (PA4, PA5) is
free on both.

### The WeAct board and a LAN8720 module

The WeAct board has no PHY, so a LAN8720 module (a LAN8720A, a 50 MHz oscillator and an RJ45 jack on a small board,
sold as "LAN8720 ETH board" by several makers) is wired to it:

| Module | WeAct H743 | Module | WeAct H743 |
|---|---|---|---|
| MDC | PC1 | TX_EN | PB11 |
| MDIO | PA2 | TX0 | PB12 |
| nINT/REFCLKO (50 MHz out) | PA1 | TX1 | PB13 |
| CRS_DV | PA7 | VCC | 3V3 |
| RX0 | PC4 | GND | GND (two wires) |
| RX1 | PC5 | | |

**A 50 MHz caution.** The reference clock and the six data lines run at 50 MHz over loose wires. Keep every wire as
short as it can be (**10 cm at most**), wire a second ground between the boards beside the clock wire, and keep the
module close to the board. Long wires show as no link, frames with errors, or a link that comes and goes; the wires
are the first thing to shorten. The module's PHY address is its maker's strap (0 or 1), which the driver finds.

## What `chipsharp check` says elsewhere

```
ChipSharp.Hardware.Ethernet needs the board's own Ethernet port, and the target 'esp32-devkitc' has none: 7 places in Program.Main() (...). Build the program for a board with one (-t wt32-eth01, -t olimex-esp32-poe, -t nucleo-h743zi2, -t weact-h743-lan8720): the ESP32's through ESP-IDF, the STM32H743's through lwIP. On this board, a W5500 module on an SPI bus has Net's members, with DHCP or a fixed address: ChipSharp.Components.W5500 (docs/components/ethernet.md).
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

### On the STM32H743

A program that calls `Ethernet` or `Net` on these boards is built as every STM32H743 program is, freestanding with
clang, with more files in it (`src/ChipSharp.Abstractions/EthernetRuntime.cs`):

- **lwIP 2.1.3**, 23 of its files (IPv4, ARP, ICMP, UDP, TCP, DHCP, DNS), from the copy `chipsharp setup -t <board>`
  installs (lwIP's release archive from Savannah, its SHA-256 pinned in `setup/tools.json`), or the folder
  `CHIPSHARP_LWIP` names. Each file gets a flat name (`lwip_src_core_tcp.c`) and its includes are renamed to match;
  the text is otherwise lwIP's. Without lwIP, the build stops and says to run setup.
- **The port** (`src/ChipSharp.Runtime.Shared/chipsharp_lwip.c`, `lwipopts.h`): lwIP's raw API with `NO_SYS`, under the
  same `Net` core the ESP32 and the W5500 use, and the five `Ethernet` members.
- **The MAC driver** (`src/ChipSharp.Runtime.Stm32h743/stm32h743_eth.c`): the chip's Ethernet MAC on RMII, polled, four
  descriptors each way and their buffers in SRAM3 (left out of the heap: the DMA cannot reach the DTCM), the PHY's
  standard registers, and lwIP's random numbers from the chip's RNG.

Every other program is built as before, byte for byte: the WeAct boards' images did not change. What it takes
(measured 2026-12-22, either board):

| Program | Flash (of 2 MB) | DTCM (of 128 KB, with the 16 KB stack) |
|---|---|---|
| `h743-serial` (a command prompt), for comparison | 26.4 KB | 1.3 KB |
| `Ethernet` and `Net` | 57.4 KB | 50.7 KB |
| The examples (`*-web-get`, `*-fixed-address`) | 73.3 KB | 50.9 KB |

lwIP's own memory is most of the DTCM's share: a 24 KB heap for sent and received bytes, twelve 1.5 KB frame buffers,
and its connections' blocks. The managed heap (832 KB) is untouched.

**lwIP's licence.** lwIP is BSD-licensed (three clauses, the Swedish Institute of Computer Science), and a program built
with it has its code in the firmware. If you give that firmware to others, give its notice with it:
THIRD-PARTY-NOTICES.txt, entry 28, has the text.

## In QEMU

Espressif's QEMU has no model of the ESP32's EMAC, so the boards' MAC and PHY are build-only. The rest of the code runs:
on a test board of the WT32-ETH01 whose network is QEMU's OpenCores MAC (`"espIdf": { "network": "openeth" }`), the
same glue drives that MAC instead, and `EspIdfEthernetTests` boots a program in QEMU's esp32 machine that gets slirp's
address by DHCP, reaches an echo on the PC by name and by address, stops, starts again with a fixed address and reaches
it from there, and gets the DHCP address back. On that MAC the driver is started once and a stop and a start post the
driver's own events: QEMU's model goes back to its first receive descriptor when reception is turned on again, and
ESP-IDF's openeth driver does not (the EMAC's driver resets its descriptor chain at each start), so a real stop and start
there lost frames.

## In Renode

Renode's STM32H743 has the chip's Ethernet MAC (Synopsys's Ethernet QoS) and a switch between machines.
`Stm32h743EthernetTests` boots two Nucleos on one switch, each with a PHY model attached, with fixed addresses (there is
no DHCP server on Renode's switch). The server listens and answers a datagram; the client connects, writes, reads the
echo, sends a datagram, reads the answer and closes. Every frame goes through the chip's MAC, its DMA's descriptors and
the PHY's link, then lwIP's ARP, IP, TCP and UDP, then `Net`. The same class runs the Nucleo's console on USART3 at
400 MHz from its 8 MHz clock.

The port itself is tested on the PC as well (`LwipPortHostTests`): lwIP and the port, compiled for the PC with a
stand-in driver that plays a peer on the wire. It checks 91 lines, one per step: Listen, Accept, Connect, Read and Write both ways,
long writes, UDP, DNS answers and its cache, a pulled cable, Disconnect, DHCP with no server, and no socket left.
The stand-in also plays a DHCP server. With it, Connect gets an address, the mask, the router and the name server, and
the lease is renewed after its minute (the stand-in moves the driver's clock forward). Disconnect releases the lease,
and a fixed address afterwards clears DHCP's name server.

**What never ran:** a real router's DHCP server, a real PHY's autonegotiation, and the WeAct board's wires.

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

On the STM32H743 boards, the same three steps (1 to 3), with
[`nucleo-h743zi2-web-get`](../../examples/nucleo-h743zi2-web-get/README.md),
[`nucleo-h743zi2-fixed-address`](../../examples/nucleo-h743zi2-fixed-address/README.md),
[`weact-h743-lan8720-web-get`](../../examples/weact-h743-lan8720-web-get/README.md) and
[`weact-h743-lan8720-fixed-address`](../../examples/weact-h743-lan8720-fixed-address/README.md). Then:

5. A ping from the PC to the board's address while the example watches the cable: it answers.
6. On the WeAct board, if step 1 fails: shorter wires first.

## Inside

For contributors. `espidf_ethernet.c` keeps the Wi-Fi glue's openeth shape: the default event loop and esp_netif (either
may be there already, in a program with Wifi too), the driver (`esp_eth_mac_new_esp32` with the board's MDC, MDIO and
clock, `esp_eth_phy_new_generic` with its address and its enable or reset pin), the interface (`ESP_NETIF_DEFAULT_ETH`,
attached through `esp_eth_new_netif_glue`), then this file's handlers after esp_netif's: the link's events and the
address's. `IsConnected` is a Connect's success, the link and the address together. The fixed address stops the DHCP
client and sets the address, mask, gateway and name server before the start; a DHCP Connect after it clears them and
starts the client again. ESP-IDF's driver starts the EMAC's clock when the MAC is made and pulses the PHY's reset pin
when it is installed, so the Olimex board's PHY leaves reset with its clock running, as its manual asks.

On the STM32H743, `chipsharp_lwip.c` is the port. A static table holds 12 entries: 8 sockets, plus 4 connections waiting
for `Accept`. Received TCP bytes and UDP datagrams are copied out of the frame buffers into lwIP's heap, so the buffers
come back at once. `chipsharp_lwip_service()` is the one service point. Every call of Ethernet and Net runs it, and every
wait in them runs it again. It does four things: polls the link; feeds the received frames to lwIP (at most 8 a call);
delivers loopback; runs lwIP's timers. Under `Interrupts.Off`, `IsConnected` only reads, and the Connects stop the
program with the message they give elsewhere.

The driver (`stm32h743_eth.c`, behind `chipsharp_eth.h`'s seven functions) is polled; no interrupt touches lwIP. The
start sequence is:

1. RMII in SYSCFG, then the MAC's clocks, then the pins;
2. the DMA's reset, which needs the PHY's 50 MHz clock (a timeout says so when it does not come);
3. the PHY found on MDIO and reset, its autonegotiation restarted.

The MAC address is a locally administered one (02:...) made from the chip's unique ID. The link's speed and duplex come
from what the PHY and its partner both offer (ANAR and ANLPAR), and are set in the MAC at each link-up.

Board parameters reach the runtime through two generated headers:

- `stm32h743_eth_board.h`: the port's pins, the PHY's address, the DMA's RAM;
- `stm32h743_board.h`: only for a board that differs from the WeAct's (the Nucleo's HSE in bypass, PLL1's M and N, the
  console on USART3, ports F and G). So the WeAct boards' builds have no such header, and their images are unchanged.
