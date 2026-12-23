# esp32s3-mqtt

**MQTT** on the ESP32-S3-DevKitC-1: the board joins your Wi-Fi network and the MQTT server on it, switches an LED by the
messages `on` and `off` to `s3/lamp`, and publishes how many seconds it has run to `s3/seconds` every ten seconds.
`s3/state` says `online`, and `offline` once the server finds the board gone (its will). A connection that ends is made
again, after a longer wait each time.

A program that uses `Wifi` and `Net` is built as an **ESP-IDF app** by itself ([ESP-IDF
builds](../../docs/targets/esp-idf.md), [HTTP, MQTT and SNTP](../../docs/components/network-protocols.md)). The same
program runs on an ESP32 board (`-t esp32-devkitc`, GPIO 4 too). Not yet tried on a real board.

**Nothing here is encrypted**: whoever is on the network can read every message, and the user name and password if you
give `Connect` some; and whoever may publish on the server can switch the LED. Use it on a network of your own, and put
nothing in the LED's place that can do harm.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4) | an LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud (the board's CP2102N bridge) |

## Build and flash

You need an MQTT server on your network: Mosquitto on a PC or a Raspberry Pi, or Home Assistant's. ESP-IDF is installed
once: `chipsharp setup -t esp32s3-devkitc --with-wifi`.

Fill in the constants at the top of `Program.cs`: your network's name and password, and the server's address. **Fill them
in on your own PC only and never commit them**: `git diff` shows them before a commit; `git checkout -- Program.cs`, in
this folder, puts the placeholders back. Two boards need two `ClientId`s: a server cuts off the first of two that share
one. Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-devkitc --port COM7
```

`build` says (measured 2026-12-22; the first one compiles ESP-IDF, a few minutes):

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)
ESP-IDF app 792.7 KB of its 1536 KB partition (51.6%): code 587.5 KB and constants 106.2 KB in flash, internal RAM 133.2 KB of 349.8 KB (38.1%) (the program's stack of 16 KB in it); stack buffers up to 645 bytes (264 bytes in Program.<Main>$)
```

## Try it from a PC

With Mosquitto's two tools, and your server's address:

```
mosquitto_sub -h 192.168.1.10 -t "s3/#" -v
mosquitto_pub -h 192.168.1.10 -t s3/lamp -m on
```

The first prints `s3/state online`, then `s3/seconds 10`, `s3/seconds 20` and so on; after the second the LED is on, and the
board's console says:

```
Connected
Lamp on
```

Pull the board's cable: within a minute and a half (one and a half times the keep-alive of 60 s) the first says
`s3/state offline`. `Not connected: ...` on the console says which side failed: the client's error, then the network's.

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) build the same program with their own target, which knows their 16 MB of flash and their 8 MB of PSRAM; the steps above are the same, with `-t esp32s3-n16r8` (the setup too: `chipsharp setup -t esp32s3-n16r8 --with-wifi`):

```
chipsharp build bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-n16r8 --port COM7
```

`build` says `esp32s3-n16r8: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)` and `ESP-IDF app 801.5 KB of its 1536 KB partition (52.2%): code 590.3 KB and constants 107.5 KB in flash, internal RAM 138.1 KB of 349.8 KB (39.5%) (the program's stack of 16 KB in it); stack buffers up to 645 bytes (264 bytes in Program.<Main>$)` (measured 2026-12-23). The app's partition is the same 1536 KB, and the 16 MB leave Storage 14784 KB after it; ESP-IDF brings the PSRAM up as it starts. The console of an ESP-IDF build is UART0: on this board the USB-C port marked **COM** (a CH343P bridge, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there), where the DevKitC-1 has its port marked **UART**; `flash` writes the board through either port. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
