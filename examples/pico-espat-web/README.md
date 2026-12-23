# pico-espat-web

A Raspberry Pi Pico, which has no Wi-Fi, on the web: an ESP-01S on its second serial port joins your network (`EspAt`), the program reads a page from `example.com` (`HttpClient` over `EspAtNet`), then serves a page of its own. Open the address it prints in a browser on the same network: the page says how often it was asked for, and a link switches the Pico's LED.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

## Fill in your network

`Network` and `Password` at the top of `Program.cs` are empty, and the program says so and stops until they are filled in. Do that on your own PC only and never commit them: whatever is committed can be read by anyone. `git checkout -- Program.cs` empties them again.

## Wiring

| ESP-01S | To |
|---|---|
| VCC | a 3.3 V supply of its own (an AMS1117-3.3 on VBUS, say) with 100 uF beside the module: it takes 300 mA in peaks, more than the Pico's 3V3 pin should give |
| GND | GND, the Pico's and the supply's |
| EN (CH_PD) | 3.3 V |
| RX | GPIO 4 (the Pico's UART1 TX) |
| TX | GPIO 5 (the Pico's UART1 RX) |

RST, IO0 and IO2 stay open. Never 5 V on any of its pins. The console is UART0 (GPIO 0 and 1) at 115200 baud, through a USB-UART adapter; for the Pico's own USB port as the console, build for `pico-usb`.

The module must have Espressif's AT firmware, version 1.7 or later. An older one joins the network, and the program then says `Cannot serve: NotSupported`: [Wi-Fi modem (ESP-AT)](../../docs/components/radio-parts.md#wi-fi-modem-esp-at) says which versions do what.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoEspAtWeb.dll -t pico
chipsharp flash bin\Release\net10.0\PicoEspAtWeb.dll -t pico
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with any name for the network, `lab` say. The simulated modem's connections are the PC's own, to the PC itself alone: here `example.com` stands for a web server on this PC, on port 8080, and the program's page is at `http://127.0.0.1/` while it runs.

```
chipsim rp2040 chipsharp-output\pico\PicoEspAtWeb.uf2 --ms 60000 --serial 1=espat@example.com=127.0.0.1:8080
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoEspAtWeb.uf2 --ms 60000 --serial 1=espat@example.com=127.0.0.1:8080
```

It prints `Joined as 192.168.4.77`, `example.com: status 200, ...`, then `Open http://192.168.4.77/ in a browser on this network` and a line for each connection of the modem.

## Mind

- Everything here is plain text on the network: no password in a page, and nothing behind the LED link that must not be switched by anyone on your network.
- The modem has five connections in all and one server, and it closes a browser's that says nothing for three minutes.

More: [Wi-Fi modem (ESP-AT)](../../docs/components/radio-parts.md#wi-fi-modem-esp-at), [HTTP, MQTT and SNTP](../../docs/components/network-protocols.md).
