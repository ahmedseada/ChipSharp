# weact-h743-lan8720-fixed-address

The board's Ethernet port with a **fixed address**, then a web page over it with Net's sockets, as
[`weact-h743-lan8720-web-get`](../weact-h743-lan8720-web-get/README.md) does with an address from the router's DHCP server. For a board that must
always have the same address, or a network with no DHCP server. `Ethernet.Connect(address, subnetMask, gateway,
nameServer)` takes the same arguments in the same order as a W5500's `UseAddress`.

Built, and its Ethernet and Net code run in Renode's STM32H743, two boards on its switch
(`tests/ChipSharp.Tests/Ethernet/Stm32h743EthernetTests.cs`), with lwIP tested on the PC as well; **not yet tried on a
real board**, and this page is the checklist for its first run.

## What you need

- the WeAct MiniSTM32H743 (the STM32H743VI);
- a LAN8720 Ethernet module (a LAN8720A, its 50 MHz oscillator and an RJ45 jack on a small board, sold as "LAN8720
  ETH board" by several makers) and eleven short female-to-female jumper wires;
- an ST-LINK V2 (a clone will do) on the board's SWD header, and a USB-to-UART adapter at 3.3 V for the console;
- an Ethernet cable to your router (or a switch on it).

## Wiring

| LAN8720 module | WeAct H743 | |
|---|---|---|
| MDC | PC1 | the PHY's management clock |
| MDIO | PA2 | its management data |
| nINT/REFCLKO | PA1 | **the 50 MHz clock**, from the module's oscillator into the MAC |
| CRS_DV | PA7 | a frame is coming |
| RX0 | PC4 | received data |
| RX1 | PC5 | |
| TX_EN | PB11 | a frame is going out |
| TX0 | PB12 | sent data |
| TX1 | PB13 | |
| VCC (3V3) | 3V3 | |
| GND | GND | and a second ground wire, below |

**Keep the wires short: 10 cm at most.** Seven of these lines carry 50 MHz, and a long or loose wire makes frames
come with errors, or not at all. Wire a second GND between the boards next to the clock wire, and keep the module
close to the board. If the console says `Ethernet.Connect: False` at once, or the link comes and goes, the wires are
the first thing to shorten. The pins are the board file's (`targets/board/weact-h743-lan8720.json`; DS12110 Rev 11,
Table 10: each on its ETH function, alternate function 11); a program never names them, and `chipsharp check` keeps
a program off them. The module's PHY address is its maker's strap (0 or 1): the program finds it.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX), through the adapter: its `RXD` to `PA9`, its
`TXD` to `PA10`, `GND` to `GND`.

## Your addresses

`Program.cs` has four addresses of a common home network (192.168.1.x, the router at 192.168.1.1): change them to
yours before you build. The board's address must be one the router does not give out (outside its DHCP range; the
router's settings page says which): two devices with one address both stop working. The subnet mask is 255.255.255.0
at most homes; the gateway is the router; the name server is who answers `Net.Resolve`, often the router too.

## Build and flash

Once: `chipsharp setup -t weact-h743-lan8720` (clang, and lwIP 2.1.3, the TCP/IP stack a program that uses Ethernet is built with).
Then, in this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\WeactH743Lan8720FixedAddress.dll -t weact-h743-lan8720
```

`build` says what it takes: **73.3 KB** of the 2 MB of flash, **50.9 KB** of the DTCM's 128 KB (lwIP's memory and the
program's 16 KB stack), and the 832 KB heap in the AXI SRAM, SRAM1-SRAM2 and SRAM4 (SRAM3 is the Ethernet DMA's). Then:

1. `chipsharp flash bin\Release\net10.0\WeactH743Lan8720FixedAddress.dll -t weact-h743-lan8720` writes it with ChipSharp's own
   ST-LINK client through the ST-LINK on the board's SWD header (`3V3`, `SWDIO`, `SWCLK`, `GND`), checks it and resets
   the chip, which runs the program ([the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK
   up);
2. Open the adapter's serial port at 115200 baud, then press the board's reset button (not K1, the key on PC13) to see
   the first lines.

The firmware has lwIP in it: its BSD licence asks that its notice go with the firmware you give to others
(THIRD-PARTY-NOTICES.txt, entry 28, has it).

## The checklist

1. The console says:

   ```
   ChipSharp on the WeAct H743: a web page over Ethernet, with a fixed address
   Ethernet.Connect: True after 2600 ms, address 192.168.1.50
   Net.Resolve("example.com"): 23.192.228.80 after 40 ms
   Net.Connect: socket 0 to 23.192.228.80:80 after 30 ms
   Status: HTTP/1.1 200 OK
   Read 1559 bytes in 120 ms; the last Read: -1 (Closed)
   Pull the cable out and put it back: each change is printed here
   ```

   (the times and the addresses yours). The jack's link LED is on.
2. Pull the cable out: `The cable is out`. Put it back: `The cable is back: address 192.168.1.50`, by itself, without a
   new `Ethernet.Connect`.
3. The same program built for the other STM32H743 Ethernet board (`-t nucleo-h743zi2`) prints the same lines.

lwIP runs only inside the program's calls of Ethernet and Net: the program's loop calls `Ethernet.IsConnected` every
250 ms, which also answers the network (ARP, DHCP's renewals, TCP's timers). A program of your own that waits
elsewhere for long (a `Timing.DelayMilliseconds(10_000)`) should call `Ethernet.IsConnected` now and then instead.

## When it does not work

| The console says | Why, and what to do |
|---|---|
| `Ethernet.Connect: False` at once, with no wait: the PHY did not answer on MDIO, or its 50 MHz clock did not reach PA1: the module's power and the wires (above) |
| `Ethernet.Connect: False` after the wait | No link in 10 seconds: the cable and its other end |
| `No address: NotFound` or `Timeout` | The name server did not answer: the name server's address in Program.cs, and the router's internet connection |
| `Net.Connect: Unreachable` or `Timeout` | The gateway's address in Program.cs, or an address another device has |
| `Status:` with no status, `Read 0 bytes` | The server did not answer in 10 seconds: try again |
