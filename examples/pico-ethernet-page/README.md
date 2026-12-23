# pico-ethernet-page

A small web page from a Raspberry Pi Pico on a wired network, through a W5500 Ethernet module (`W5500`). It asks the router for an address (DHCP), prints it on the console, and answers a browser of the same network. It keeps the address renewed, and starts again by itself when the cable or the module's supply was gone for a while. It connects to nothing by itself.

**Not yet tried with a real module.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | W5500 module |
|---|---|
| GPIO 18 (SPI0's SCK) | SCLK (SCK) |
| GPIO 19 (SPI0's TX) | MOSI (MO) |
| GPIO 16 (SPI0's RX) | MISO (MI) |
| GPIO 17 | SCS (CS, NSS) |
| GPIO 20 | RST |
| 3V3 | 3.3V: the chip takes 132 mA, so nothing else that is hungry on this pin |
| GND | GND |
| GPIO 0 (UART0's TX) | (not the module) a 3.3 V USB-to-serial adapter's RX, for the console (115200 baud) |

A network cable goes from the module to a free socket of the router or of a switch. Keep the module's wires short, about 10 cm: at 10 MHz long ones are the first thing to suspect.

**The 3.3V pin gets 3.3 V, never 5 V**, unless your module has a regulator of its own and a pin marked 5V.

## Set your own hardware address

In `Program.cs`, `mac`: six numbers, which every device of a network must have different. Keep the 2 in front (it says that no maker gave the address out) and choose five others of 0 to 255, for each board you build.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoEthernetPage.dll -t pico
chipsharp flash bin\Release\net10.0\PicoEthernetPage.dll -t pico
```

The console prints `Open this address in a browser:` and the address.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`): the simulated module's sockets are the PC's own, on 127.0.0.1 only, and port 80 of the program is port 8080 of the PC:

```
chipsim rp2040 chipsharp-output\pico\PicoEthernetPage.uf2 --ms 60000 --spi 0=w5500@17,20=80:8080
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoEthernetPage.uf2 --ms 60000 --spi 0=w5500@17,20=80:8080
```

It prints `W5500 port 80 is 127.0.0.1:8080 on the PC`; open http://127.0.0.1:8080/ within that minute. `=80:8080,unplug@20000ms,plug@30000ms` takes the cable out for ten seconds.

## Who can see it

Everyone on the same network, and nothing of it is encrypted. Do not let a request switch anything that may do harm, and do not open the router's port to the internet for it.

More: [Ethernet (W5500)](../../docs/components/ethernet.md), [HTTP, MQTT and SNTP](../../docs/components/network-protocols.md).
