# esp32s3-clock-sync

The date and time on the ESP32-S3-DevKitC-1, **from a time server**: the board joins your Wi-Fi network, sets its clock
once (`Sntp`), prints the time every second and asks again a day later. A server that does not answer is asked again
after a minute, then two, four, and so on up to an hour.

A program that uses `Wifi` and `Net` is built as an **ESP-IDF app** by itself ([ESP-IDF
builds](../../docs/targets/esp-idf.md), [HTTP, MQTT and SNTP](../../docs/components/network-protocols.md#sntp)). The same
program runs on an ESP32 board (`-t esp32-devkitc`) and on the PC (`-t host`: Windows' own network). Not yet tried on a
real board.

- **Plain SNTP is not authenticated**: anyone on the way can answer with another time. Show the time, log with it, water
  the plants by it; do not hang a lock or a certificate's dates on it.
- **Ask a server you may ask.** The program names none for you: put in your router's address if it serves the time, or your
  provider's server. The public pool's servers are run by volunteers, and have [rules](https://www.ntppool.org/tos.html):
  a program that asks once a day keeps them, one that asks every few seconds does not.

## Wiring

| Board | To |
|---|---|
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud (the board's CP2102N bridge) |

## Build and flash

ESP-IDF is installed once: `chipsharp setup -t esp32s3-devkitc --with-wifi`.

Fill in the constants at the top of `Program.cs`: your network's name and password, the server and your hours from UTC (a
chip knows no time zones, and no summer time). **Fill them in on your own PC only and never commit them**: `git diff`
shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back. Then, in this
folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3ClockSync.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3ClockSync.dll -t esp32s3-devkitc --port COM7
```

`build` says (measured 2026-12-22; the first one compiles ESP-IDF, a few minutes) and ends with a `note:` that the date is
written as .NET's invariant culture writes it, which this format is:

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)
ESP-IDF app 784.7 KB of its 1536 KB partition (51.1%): code 579.8 KB and constants 106.0 KB in flash, internal RAM 133.2 KB of 349.8 KB (38.1%) (the program's stack of 16 KB in it)
```

## What it prints

```
2026-12-22 14:05:09
2026-12-22 14:05:10
2026-12-22 14:05:11
```

`No time from 192.168.1.1: again in 1 min` instead: the network was not joined (its name and password, 2.4 GHz only), or
the server does not answer: many routers serve no time. Between two answers the board's crystal keeps the time, some
seconds a day off at most.
