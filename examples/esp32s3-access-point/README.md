# esp32s3-access-point

The ESP32-S3-DevKitC-1 makes a **Wi-Fi network of its own** and serves one page on it: join the network with a phone,
open `http://192.168.4.1/`, and the page says how long the board has run and how often it was asked. No router and no
internet. The console says how many stations have joined.

A program that uses `WifiAccessPoint` or `Net` is built as an **ESP-IDF app** by itself: Espressif's own framework runs
the chip, its Wi-Fi driver and its lwIP stack, and the program runs in one of its tasks ([ESP-IDF
builds](../../docs/targets/esp-idf.md), [Wi-Fi access point](../../docs/hardware/wifi-access-point.md)). The same program
runs on an ESP32 board (`-t esp32-devkitc`). Espressif's QEMU has no radio, so this program has been built, not joined:
this page is the checklist for its **first phone**.

## Wiring

| Board | To |
|---|---|
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud (the board's CP2102N bridge) |

Nothing for the radio: its antenna is the module's.

## The first phone: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once** (skip it if the Wi-Fi example built here already):

```
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

**2. Choose the network's name and password.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";    // 1 to 32 bytes
const string Password = "your-password";        // 8 to 63 characters, hard to guess: not this one
```

**Choose your own**: the placeholder is on GitHub, so a network with it is open to anyone who has read this page. **With
`""` the network is open to everyone in reach**, and what goes over it is not encrypted. Fill both in on your own PC only
and **never commit them**: `git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the
placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-devkitc
```

The first build of a program that uses `Net` and `WifiAccessPoint` configures and compiles ESP-IDF for them, a few
minutes; after that a build takes seconds. Its last lines name both, and the size (measured 2026-12-22):

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses net and accessPoint (the CPU at 160 MHz)
ESP-IDF app 773.9 KB of its 1536 KB partition (50.4%): code 570.0 KB and constants 104.9 KB in flash, internal RAM 132.0 KB of 349.8 KB (37.7%) (the program's stack of 16 KB in it)
```

**4. Plug in the UART port and flash**, with your board's COM port (Device Manager, "Ports (COM & LPT)"):

```
chipsharp flash bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-devkitc --port COM7
```

If it cannot connect: hold **BOOT**, press and release **RST**, release **BOOT**, and flash again.

**5. Open a serial monitor at 115200 baud and press RST.** After the ROM's lines, within a second or two:

```
Join the network with a phone, then open http://192.168.4.1:80/
```

**6. Join with a phone.** In its Wi-Fi settings choose the network and type the password. The console says `1 joined`. The
phone may say that the network has no internet, and ask whether to stay: stay, or it goes back to its mobile data and
the page does not open.

**7. Open `http://192.168.4.1/`** (with `http://`: the board has no HTTPS). The page:

```
ChipSharp
Up for 42 seconds; page 1.
```

Again and the numbers go up. Leave the network: the console says `0 joined`.

**8. Then try these, one at a time:** a second phone at the same time (`2 joined`); a wrong password (the phone does not
join, and the console says nothing); an open network, `Password = ""`, for a minute only.

**9. Send the whole log back**, from the ROM's first line on, with the build's two lines and which phone it was.

## If something goes wrong

| What you see | What to check |
|---|---|
| `The access point did not start.` after 10 seconds, with a line `esp_wifi_start has not ended in 10 s` | The radio did not come up: in QEMU it never does; on a board, send the log |
| `The access point did not start.` at once | The line before it names the step ESP-IDF refused. Send it |
| The phone does not see the network | It is on channel 1 of the 2.4 GHz band: a phone set to 5 GHz only does not look there |
| The phone sees it and does not join | The password; forget the network in the phone first if it knew one of that name |
| The phone joined and the page does not open | `http://`, not `https://`; mobile data off for the try; no VPN on the phone |
| A reboot loop: the ROM's `rst:` lines again and again | Power: the radio draws bursts of current: another USB port, a short cable, a powered hub |

## On the PC

`-t host` runs the same program with the PC's stand-in: no network is made and nobody can join, and the page is on the PC
itself. Change `Port` to 8080 and open `http://127.0.0.1:8080/` in its browser.

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) build the same program with their own target, which knows their 16 MB of flash and their 8 MB of PSRAM; the steps above are the same, with `-t esp32s3-n16r8` (the setup too: `chipsharp setup -t esp32s3-n16r8 --with-wifi`):

```
chipsharp build bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-n16r8 --port COM7
```

`build` says `esp32s3-n16r8: an ESP-IDF 6.1.1 app, as the program uses net and accessPoint (the CPU at 160 MHz)` and `ESP-IDF app 782.7 KB of its 1536 KB partition (51.0%): code 572.7 KB and constants 106.2 KB in flash, internal RAM 136.9 KB of 349.8 KB (39.1%) (the program's stack of 16 KB in it)` (measured 2026-12-23). The app's partition is the same 1536 KB, and the 16 MB leave Storage 14784 KB after it; ESP-IDF brings the PSRAM up as it starts. The console of an ESP-IDF build is UART0: on this board the USB-C port marked **COM** (a CH343P bridge, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there), where the DevKitC-1 has its port marked **UART**; `flash` writes the board through either port. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
