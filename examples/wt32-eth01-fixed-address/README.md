# wt32-eth01-fixed-address

The board's Ethernet port with a **fixed address**, then a web page over it with Net's sockets, as
[`wt32-eth01-web-get`](../wt32-eth01-web-get/README.md) does with an address from the router's DHCP server. For a board that must always
have the same address, or a network with no DHCP server. `Ethernet.Connect(address, subnetMask, gateway, nameServer)`
takes the same arguments in the same order as a W5500's `UseAddress`.

Built, and its Ethernet and Net code run in QEMU's esp32 machine (with QEMU's OpenCores MAC in place of the
board's: `tests/ChipSharp.Tests/EspIdf/EspIdfEthernetTests.cs`); the board's own MAC and PHY have **not yet been tried
on a real board**, and this page is the checklist for its first run.

## What you need

- the WT32-ETH01;
- a USB-to-UART adapter at 3.3 V (a CH340, CP2102 or FT232R one) and five jumper wires: the board has no USB port;
- a 5 V supply of at least 500 mA (the adapter's 5 V pin often is), or 3.3 V on the 3V3 pin: one of the two only
  (Wireless-Tag's datasheet: "3V3 and 5V power supply, the two can only choose one");
- an Ethernet cable to your router (or a switch on it).

## Wiring

| Adapter | WT32-ETH01 | |
|---|---|---|
| TX | RXD (IO3, on the debug header) | the console's input |
| RX | TXD (IO1, on the debug header) | the console's output |
| GND | GND | |
| 5V | 5V | or 3V3 to 3V3, never both |
| GND, by a wire you take off again | IO0 (on the debug header) | only while flashing: the ROM's download mode |

The board's PHY, its 50 MHz oscillator and their pins are the board's own (`targets/board/wt32-eth01.json`); a program
never names them. GPIO 0, 13, 16, 18, 19, 21-23 and 25-27 are the Ethernet port's, so `chipsharp check` keeps a program
off them.

## Your addresses

`Program.cs` has four addresses of a common home network (192.168.1.x, the router at 192.168.1.1): change them to
yours before you build. The board's address must be one the router does not give out (outside its DHCP range; the
router's settings page says which): two devices with one address both stop working. The subnet mask is 255.255.255.0
at most homes; the gateway is the router; the name server is who answers `Net.Resolve`, often the router too.

## Build and flash

Once: `chipsharp setup -t wt32-eth01 --with-wifi` (ESP-IDF 6.1.1, which builds a program that uses Ethernet). Then, in
this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Wt32Eth01FixedAddress.dll -t wt32-eth01
```

`build` says `wt32-eth01: an ESP-IDF 6.1.1 app, as the program uses net and ethernet (the CPU at 160 MHz)` and what it
takes: the app **340.9 KB** of its 1536 KB partition, **145.2 KB** of internal RAM (the managed heap's 64 KB and the
program's 16 KB stack in it). Then:

1. Wire IO0 to GND, then reset the board: EN to GND for a moment, or the power off and on (it has no buttons).
2. `chipsharp flash bin\Release\net10.0\Wt32Eth01FixedAddress.dll -t wt32-eth01 --port COM5` (your adapter's port).
3. Take the IO0 wire off and reset the board again: the program starts.
4. Open the console on the same port at 115200 baud.

## The checklist

1. The console says:

   ```
   ChipSharp on the WT32-ETH01: a web page over Ethernet, with a fixed address
   Ethernet.Connect: True after 2600 ms, address 192.168.1.50
   Net.Resolve("example.com"): 23.192.228.80 after 40 ms
   Net.Connect: socket 0 to 23.192.228.80:80 after 30 ms
   Status: HTTP/1.1 200 OK
   Read 1559 bytes in 120 ms; the last Read: -1 (Closed)
   Pull the cable out and put it back: each change is printed here
   ```

   (the times and the addresses yours). The jack's link LED is on (green).
2. Pull the cable out: `The cable is out`. Put it back: `The cable is back: address 192.168.1.50`, by itself, without a
   new `Ethernet.Connect`.
3. The same program built for the other Ethernet board (`-t olimex-esp32-poe`) prints the same lines.

## When it does not work

| The console says | Why, and what to do |
|---|---|
| `Ethernet.Connect: False` | No link in 10 seconds: the cable, its other end (a router or a switch that is on), the link LED. Nothing at all after the first line: the PHY did not start (ESP-IDF's log says why on the same console) |
| `No address: NotFound` or `Timeout` | The name server did not answer: the name server's address in Program.cs |
| `Net.Connect: Unreachable` | The gateway is wrong, or the address is not in its network (the mask) |
| `Status:` with no status, `Read 0 bytes` | The server did not answer in 10 seconds: try again |
