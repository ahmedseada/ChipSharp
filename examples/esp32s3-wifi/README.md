# esp32s3-wifi

The first Wi-Fi example: the ESP32-S3-DevKitC-1 joins your Wi-Fi network, prints whether it joined, the address the network gave it and how long that took, then prints every 10 seconds that it is still connected. Keys typed on the console try the rest:

| Key | What it does |
|---|---|
| `c` | connects again (`Wifi.Connect`; while connected it leaves the network first, so `c` twice is "Connect twice") |
| `d` | disconnects (`Wifi.Disconnect`) |
| `s` | prints the status now: `IsConnected True, Address 192.168.1.42` |
| any other | prints the list of keys |

A program that uses `Wifi` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip and its Wi-Fi driver, and the program runs in one of its tasks, the CPU at 160 MHz ([ESP-IDF builds](../../docs/targets/esp-idf.md), [Wi-Fi](../../docs/hardware/wifi.md)). Nothing in the program or the command says so: `chipsharp build` sees the calls to `Wifi` and picks the build. So it runs in neither chipsim nor Wokwi as the other examples do; it was proven in Espressif's QEMU over its Ethernet card (below), and this page is the checklist for its **first real join**.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4), optional | an LED's anode (long leg), through a 220 ohm resistor: the heartbeat, which toggles every half second while the program runs |
| `GND` | the LED's cathode |
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud (the board's CP2102N bridge) |

The console of an ESP-IDF build is UART0, the port marked **UART**: what the program prints and the keys it reads are there. The port marked **USB** shows the program's own lines too, but not the 10-second status lines (they come from the timer event, which writes to UART0 only), and it takes no keys. GPIO 4 is the LED pin of the other ESP32-S3 examples (their READMEs say why it is safe); the board's own LED is a WS2812, which a Wi-Fi program cannot drive yet.

## The first real join: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once.** In any folder:

```
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

The first downloads about 0.8 GB (2.4 GB on disk) into ChipSharp's tools folder: ESP-IDF v6.1.1, its GCC, CMake, Ninja and a portable Python. No installer runs and your PATH is not changed. The second must say `found` on every tool line and end with `Every tool esp32s3-devkitc needs is here.` (the driver lines may say `no driver ... is installed yet` until the board has been plugged in once: Windows Update installs Silicon Labs' CP210x driver then).

**2. Put your network into the program.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network
```

The ESP32-S3 joins **2.4 GHz** networks only: a router that gives its 2.4 and 5 GHz bands different names needs the 2.4 GHz one. WPA2 or WPA3 (Personal) with a password, or an open network with `""`. **Fill them in on your own PC only and never commit them**: whatever is committed ends up on GitHub for anyone to read. `git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc
```

The first build of a Wi-Fi program compiles ESP-IDF itself and takes a minute or two; after that a build takes seconds. Its last lines must say ESP-IDF, 160 MHz and the size:

```
esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
ESP-IDF app 764.4 KB of its 1536 KB partition (49.8%): code 562.0 KB and constants 103.4 KB in flash, internal RAM 131.8 KB of 349.8 KB (37.7%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22: the app's partition is 1.5 MB, and Storage has the rest of the flash). The four files are in `chipsharp-output\esp32s3-devkitc`: `Esp32s3Wifi.bin` (the app), `Esp32s3Wifi.bootloader.bin`, `Esp32s3Wifi.partitions.bin` and `Esp32s3Wifi.merged.bin` (the three in one, for QEMU). A `note:` about "a date or time written as text" may come first: it is about how the program prints the address, and changes nothing here. The USB-C ESP32-S3 N16R8 board builds the same program with `-t esp32s3-n16r8` (the same 1536 KB partition for the app; its 16 MB of flash leave Storage 14784 KB after it) and is flashed through its port marked **COM** (a CH343P bridge on UART0); the steps are the same.

**4. Plug in the UART port and flash.** Plug the board's Micro-USB port marked **UART** (the CP2102N bridge on UART0) into the PC, not the one marked **USB**. Its COM port is in Device Manager, under "Ports (COM & LPT)": "Silicon Labs CP210x USB to UART Bridge (COM7)". Then, with that number:

```
chipsharp flash bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc --port COM7
```

It builds the program again (seconds) and writes three files with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python): the bootloader at `0x0`, the partition table at `0x8000` and the app at `0x10000`, each checked (the ROM's MD5 of what was written), then it resets the board. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `--flasher esptool` writes the same three files with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), whose lines show the three writes, each ending `Hash of data verified.`; send what `esp-rom` printed. If it cannot connect: hold **BOOT**, press and release **RST**, release **BOOT**, and flash again (then press **RST** to run). Close the serial monitor before you flash: only one program can have the port open.

**5. Open a serial monitor at 115200 baud and press RST.** Any serial terminal on the same COM port at **115200** baud, 8N1: PuTTY (Connection type "Serial"), the Arduino IDE's Serial Monitor, or `pyserial-miniterm COM7 115200` from ESP-IDF's Python (Ctrl+] quits). Press **RST**. First come the chip's ROM lines (`ESP-ROM:esp32s3-...`, `rst:0x1 (POWERON)...`, `load:...`, `entry ...`): ESP-IDF itself prints only warnings and errors. Then the program:

```
ChipSharp on an ESP32-S3: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2345 ms
Wifi.Address: 192.168.1.42
[10 s] IsConnected True, Address 192.168.1.42
[20 s] IsConnected True, Address 192.168.1.42
```

(your time and address). Check the address in your router's list of connected devices: the board shows up as `espressif` or by its MAC address. Let it run a few minutes: every status line should still say `True`.

**6. Then try these, one at a time.** Write down the time each Connect took.

| Try | How | What it should print |
|---|---|---|
| A wrong password | change `Password`, then steps 3 and 4 | `Wifi.Connect: False after` about 30000 ms, `Wifi.Address: 0.0.0.0`, then `Not connected: ...` |
| A network that is not there | change `Network` to a name nobody uses | the same: `False` after about 30 s |
| An open hotspot | a phone's hotspot with no password (security "None", the 2.4 GHz band) and `Password = ""` | `Wifi.Connect: True after ... ms` and an address from the phone's own network |
| Disconnect | press `d` | `Wifi.Disconnect: after ... ms, IsConnected False, Address 0.0.0.0`; the status lines say `False` and `0.0.0.0` |
| Connect again | press `c` | `True` and an address again |
| Connect twice | press `c` while connected | it leaves the network first, then `True` again |
| (optional) A lost connection | switch the router's Wi-Fi off for a minute, then on | the status lines go `False`; it does not join again by itself until you press `c` |

The free heap: ChipSharp has no API yet that reads ESP-IDF's free heap, so the example cannot print it; the build's line above gives the internal RAM the image takes.

**7. Send the whole log back**: everything the monitor showed from the ROM's first line on, for each try, with the build's two lines and what flash printed.

## If something goes wrong

| What you see | What to check |
|---|---|
| No output at all | The port marked **UART** (not **USB**), the right COM port, 115200 baud; press **RST** after the monitor is open; a USB cable that carries data (some only charge) |
| Unreadable characters | The speed: 115200 (the ROM's lines are at 115200 too) |
| `Wifi.Connect: False` after 30 s | The name exactly (capitals, spaces), the password, a **2.4 GHz** network (the S3 sees no 5 GHz one), WPA2 or WPA3 Personal (not Enterprise), the router's MAC filter or guest isolation, the distance to the router; press `c` to try again without flashing |
| A reboot loop: the ROM's `rst:` lines again and again | Power: the radio draws its biggest bursts of current when it starts, which some USB ports and long, thin cables cannot give without a dip; try another port, a short cable or a powered hub. Send the last lines before each restart (`Brownout detector was triggered`, a watchdog's name) |
| The program stops with `Unhandled exception. System.ArgumentException: ...` | A name of more than 32 bytes or a password of more than 64: the message says which |
| Nothing after `Wifi.Connect: joining` for more than 30 s | Wait a minute, then send the log: a Connect that never returns is a bug |
| `chipsharp flash` finds no port, or the COM port is missing in Device Manager | The cable, the CP2102N's driver (Windows Update installs Silicon Labs' CP210x driver; `chipsharp setup -t esp32s3-devkitc --check` says whether it is there), a monitor that still has the port open |
| `flash` cannot connect | Hold **BOOT**, press and release **RST**, release **BOOT**, flash again |

## Any Wi-Fi part: IWifi

`Wifi` is the chip's own radio. For code written once for any Wi-Fi part, `ChipSharp.Components` has `IWifi`, the same four members as an interface: `WifiRadio` is the chip's own radio, and `EspAtCore<TPort>` an ESP-AT modem (an ESP-01 with Espressif's AT firmware) on a serial port, so a chip without a radio joins Wi-Fi with the same code. Code that takes it as a type argument is compiled for the struct it gets, with no heap and no boxing:

```csharp
using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const string Network = "your-network-name";
const string Password = "your-password";

var radio = new WifiRadio();                     // the chip's own radio: this board (or the PC, -t host)
Join(ref radio);

// Written once, for any Wi-Fi part
static bool Join<TWifi>(ref TWifi wifi) where TWifi : struct, IWifi
{
    var joined = wifi.Connect(Network, Password, 30_000);
    Console.WriteLine($"Connect: {joined}, Address {wifi.Address}");
    return joined;
}
```

On a chip without a radio, a Pico with an ESP-01 on its UART1 for instance (`-t pico`), only the first lines change:

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 115200);
var modem = new EspAtCore<UartPort>(new UartPort(1));
if (modem.Open())
{
    Join(ref modem);
}
```

The project then references `ChipSharp.Components` too (`<ProjectReference Include="..\..\src\ChipSharp.Components\ChipSharp.Components.csproj" />`). Both programs pass `chipsharp check` (the first for `esp32s3-devkitc` and `host`, the second for `pico`). The modem's way is not for this board's Wi-Fi build yet: a program that uses `Wifi` cannot open a `Uart` until wave 2 ([radio parts](../../docs/components/radio-parts.md#wi-fi-one-interface-for-any-part-iwifi)).

## Without a board: QEMU

Espressif's QEMU has no radio, but it has an Ethernet card that ESP-IDF drives the same way up to the address. The test `The_Wi_Fi_example_joins_QEMUs_network_answers_its_keys_and_prints_its_status` (`tests/ChipSharp.Tests/Xtensa/Esp32s3ExampleTests.Wifi.cs`) builds this program as it is for a test board with that card (any network name works there), boots it with `-nic user,model=open_eth` on the PC's clock, and types the keys `s`, `d`, `c`, `c` and `x` on UART0, all at once 3 s after the start (they wait for `Console.Read` in UART0's receive buffer). QEMU's DHCP server gives `10.0.2.15`. A run of 2026-12-20, ESP-IDF's own log lines left out:

```
ChipSharp on an ESP32-S3: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 1161 ms
Wifi.Address: 10.0.2.15
IsConnected True, Address 10.0.2.15
Wifi.Disconnect: after 9 ms, IsConnected False, Address 0.0.0.0
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2663 ms
Wifi.Address: 10.0.2.15
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2657 ms
Wifi.Address: 10.0.2.15
Keys: c connects again, d disconnects, s prints the status
[10 s] IsConnected True, Address 10.0.2.15
[20 s] IsConnected True, Address 10.0.2.15
```

The radio's own join (WPA2, WPA3, a wrong password, an open network, the times on a real network) is the board's, above.

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) build the same program with their own target, which knows their 16 MB of flash and their 8 MB of PSRAM; the steps above are the same, with `-t esp32s3-n16r8` (the setup too: `chipsharp setup -t esp32s3-n16r8 --with-wifi`):

```
chipsharp build bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-n16r8 --port COM7
```

`build` says `esp32s3-n16r8: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)` and `ESP-IDF app 773.1 KB of its 1536 KB partition (50.3%): code 564.7 KB and constants 104.7 KB in flash, internal RAM 136.8 KB of 349.8 KB (39.1%) (the program's stack of 16 KB in it)` (measured 2026-12-23). The app's partition is the same 1536 KB, and the 16 MB leave Storage 14784 KB after it; ESP-IDF brings the PSRAM up as it starts. The console of an ESP-IDF build is UART0: on this board the USB-C port marked **COM** (a CH343P bridge, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there), where the DevKitC-1 has its port marked **UART**; `flash` writes the board through either port. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
