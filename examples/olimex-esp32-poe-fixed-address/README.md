# olimex-esp32-poe-fixed-address

The board's Ethernet port with a **fixed address**, then a web page over it with Net's sockets, as
[`olimex-esp32-poe-web-get`](../olimex-esp32-poe-web-get/README.md) does with an address from the router's DHCP server. For a board that must always
have the same address, or a network with no DHCP server. `Ethernet.Connect(address, subnetMask, gateway, nameServer)`
takes the same arguments in the same order as a W5500's `UseAddress`.

Built, and its Ethernet and Net code run in QEMU's esp32 machine (with QEMU's OpenCores MAC in place of the
board's: `tests/ChipSharp.Tests/EspIdf/EspIdfEthernetTests.cs`); the board's own MAC and PHY have **not yet been tried
on a real board**, and this page is the checklist for its first run.

## What you need

- the Olimex ESP32-POE (a WROOM board: the WROVER variants have the Ethernet's clock on another pin, and are not
  this target);
- a micro-USB cable: the board's CH340 is the console and the way in for `chipsharp flash`;
- an Ethernet cable to your router (or a switch on it). **The board is not isolated**: never USB and Power over
  Ethernet at once (Olimex's manual: "never use USB or external power supply simultaneously with POE powering
  enabled"). With USB in, use a switch port without PoE, or a PoE injector switched off.

## Wiring

Nothing to wire: the micro-USB port and the Ethernet jack. The board's PHY and its pins are the board's own
(`targets/board/olimex-esp32-poe.json`: the PHY's reset on GPIO 12, the Ethernet's clock out on GPIO 17); a program
never names them, and `chipsharp check` keeps it off them.

On this board the ESP32 makes the Ethernet's 50 MHz clock, and Espressif's errata says that clock is then unstable
beside Wi-Fi or Bluetooth: `chipsharp check` refuses Wifi, WifiAccessPoint, EspNow, Ble and BleSerial in a program that
uses Ethernet here.

## Your addresses

`Program.cs` has four addresses of a common home network (192.168.1.x, the router at 192.168.1.1): change them to
yours before you build. The board's address must be one the router does not give out (outside its DHCP range; the
router's settings page says which): two devices with one address both stop working. The subnet mask is 255.255.255.0
at most homes; the gateway is the router; the name server is who answers `Net.Resolve`, often the router too.

## Build and flash

Once: `chipsharp setup -t olimex-esp32-poe --with-wifi` (ESP-IDF 6.1.1, which builds a program that uses Ethernet). Then, in
this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\OlimexEsp32PoeFixedAddress.dll -t olimex-esp32-poe
```

`build` says `olimex-esp32-poe: an ESP-IDF 6.1.1 app, as the program uses net and ethernet (the CPU at 160 MHz)` and what it
takes: the app **340.9 KB** of its 1536 KB partition, **145.2 KB** of internal RAM (the managed heap's 64 KB and the
program's 16 KB stack in it). Then:

1. Plug the board in by micro-USB (the Ethernet cable without PoE, as above).
2. `chipsharp flash bin\Release\net10.0\OlimexEsp32PoeFixedAddress.dll -t olimex-esp32-poe --port COM5` (the CH340's port). If it does not
   reach the ROM, wire GPIO 0 (EXT1) to GND, press RST1, flash, and take the wire off.
3. Press RST1 if the program has not started; open the console on the same port at 115200 baud.

## The checklist

1. The console says:

   ```
   ChipSharp on the ESP32-POE: a web page over Ethernet, with a fixed address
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
3. The same program built for the other Ethernet board (`-t wt32-eth01`) prints the same lines.

## When it does not work

| The console says | Why, and what to do |
|---|---|
| `Ethernet.Connect: False` | No link in 10 seconds: the cable, its other end (a router or a switch that is on), the link LED. Nothing at all after the first line: the PHY did not start (ESP-IDF's log says why on the same console) |
| `No address: NotFound` or `Timeout` | The name server did not answer: the name server's address in Program.cs |
| `Net.Connect: Unreachable` | The gateway is wrong, or the address is not in its network (the mask) |
| `Status:` with no status, `Read 0 bytes` | The server did not answer in 10 seconds: try again |
