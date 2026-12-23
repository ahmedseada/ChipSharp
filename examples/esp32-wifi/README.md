# esp32-wifi

The Wi-Fi example on the ESP32-DevKitC: it joins your Wi-Fi network, prints whether it joined, the address the network gave it and how long that took, then prints every 10 seconds that it is still connected. Keys typed on the console try the rest:

| Key | What it does |
|---|---|
| `c` | connects again (`Wifi.Connect`; while connected it leaves the network first, so `c` twice is "Connect twice") |
| `d` | disconnects (`Wifi.Disconnect`) |
| `s` | prints the status now: `IsConnected True, Address 192.168.1.42` |
| any other | prints the list of keys |

The same program as [esp32s3-wifi](../esp32s3-wifi/README.md), with this board's LED pin and console. A program that uses `Wifi` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip and its Wi-Fi driver, and the program runs in one of its tasks, the CPU at 160 MHz ([ESP-IDF builds](../../docs/targets/esp-idf.md#the-classic-esp32-esp32-devkitc-esp32-cam), [Wi-Fi](../../docs/hardware/wifi.md)). Nothing in the program or the command says so: `chipsharp build` sees the calls to `Wifi` and picks the build. So it runs in neither chipsim nor Wokwi as the other examples do; it was proven in Espressif's QEMU over its Ethernet card (below). It has **not yet been tried on a real board**, and this page is the checklist for its first real join.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23), optional | an LED's anode (long leg), through a 220 ohm resistor: the heartbeat, which toggles every half second while the program runs |
| `GND` | the LED's cathode |
| the board's USB port | the PC: the console, UART0 at 115200 baud (the board's USB-to-UART bridge) |

The console of the ESP32 is UART0, on the board's one USB port through its USB-to-UART bridge (a CP2102N on Espressif's board, a CH340 or CH9102 on others): what the program prints, the 10-second status lines and the keys it reads are there. GPIO 23 is the LED pin of the other ESP32 examples (their READMEs say why it is safe).

## The first real join: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once.** In any folder:

```
chipsharp setup -t esp32-devkitc --with-wifi
chipsharp setup -t esp32-devkitc --with-wifi --check
```

The first downloads ESP-IDF v6.1.1, its GCC for the Xtensa chips, CMake, Ninja and a portable Python into ChipSharp's tools folder (the same as the ESP32-S3's: one download serves both). No installer runs and your PATH is not changed. The second must say `found` on every tool line and end with `Every tool esp32-devkitc needs is here.` (the driver lines may say `no driver ... is installed yet` until the board has been plugged in once: Windows Update installs the bridge's driver then).

**2. Put your network into the program.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network
```

The ESP32 joins **2.4 GHz** networks only (802.11 b/g/n): a router that gives its 2.4 and 5 GHz bands different names needs the 2.4 GHz one. WPA2 or WPA3 (Personal) with a password, or an open network with `""`. **Fill them in on your own PC only and never commit them**: whatever is committed ends up on GitHub for anyone to read. `git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Wifi.dll -t esp32-devkitc
```

The first build of a Wi-Fi program compiles ESP-IDF itself and takes a few minutes; after that a build takes seconds. Its last lines must say ESP-IDF, 160 MHz and the size:

```
esp32-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
ESP-IDF app 762.5 KB of its 1536 KB partition (49.6%): code 559.7 KB and constants 99.5 KB in flash, internal RAM 138.6 KB of 304.5 KB (45.5%) (the program's stack of 16 KB in it)
```

(measured 2026-12-23: the app's partition is 1.5 MB, and Storage has the rest of the 4 MB). The four files are in `chipsharp-output\esp32-devkitc`: `Esp32Wifi.bin` (the app), `Esp32Wifi.bootloader.bin`, `Esp32Wifi.partitions.bin` and `Esp32Wifi.merged.bin` (the three in one, for QEMU).

**4. Plug in the board and flash.** Plug the board's USB port into the PC. Its COM port is in Device Manager, under "Ports (COM & LPT)": "Silicon Labs CP210x USB to UART Bridge (COM7)", or "USB-SERIAL CH340 (COM7)" on a board with WCH's bridge. Then:

```
chipsharp flash bin\Release\net10.0\Esp32Wifi.dll -t esp32-devkitc
```

It builds the program again (seconds) and writes three files with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python): the bootloader at `0x1000`, where the ESP32's ROM looks for it, the partition table at `0x8000` and the app at `0x10000`, each checked (the ROM's MD5 of what was written), then resets the board. `--port COM7` picks the port when there are several. If it cannot connect: hold **Boot**, press and release **EN**, release **Boot**, and flash again (then press **EN** to run). Close the serial monitor before you flash: only one program can have the port open. Should `esp-rom` fail on your board, `--flasher esptool` writes the same three files with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed.

**5. Open a serial monitor at 115200 baud and press EN.** Any serial terminal on the same COM port at **115200** baud, 8N1: PuTTY (Connection type "Serial") or the Arduino IDE's Serial Monitor. Press **EN**. First come the chip's ROM lines (`ets Jul 29 2019 ...`, `rst:0x1 (POWERON_RESET)...`, `load:...`, `entry ...`): ESP-IDF itself prints only warnings and errors. Then the program:

```
ChipSharp on an ESP32: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2345 ms
Wifi.Address: 192.168.1.42
[10 s] IsConnected True, Address 192.168.1.42
[20 s] IsConnected True, Address 192.168.1.42
```

(your time and address). The bridge's DTR and RTS lines are wired to **EN** and **Boot**, so a terminal that changes them as it opens the port can reset the chip: the program then starts again. Check the address in your router's list of connected devices: the board shows up as `espressif` or by its MAC address. Let it run a few minutes: every status line should still say `True`.

**6. Then try these, one at a time**, as on the S3 ([its table](../esp32s3-wifi/README.md#the-first-real-join-the-checklist), step 6): a wrong password (`False` after about 30 s, `0.0.0.0`), a network that is not there, an open hotspot with `Password = ""`, `d`, `c`, `c` while connected, and the router's Wi-Fi off for a minute. Write down the time each Connect took.

**7. Send the whole log back**: everything the monitor showed, for each try, with the build's two lines and what flash printed.

## If something goes wrong

| What you see | What to check |
|---|---|
| No output at all | The right COM port, 115200 baud; press **EN** after the monitor is open; a USB cable that carries data (some only charge) |
| Unreadable characters | The speed: 115200 (the ROM's lines are at 115200 too) |
| `Wifi.Connect: False` after 30 s | The name exactly (capitals, spaces), the password, a **2.4 GHz** network (the ESP32 sees no 5 GHz one), WPA2 or WPA3 Personal (not Enterprise), the router's MAC filter or guest isolation, the distance to the router; press `c` to try again without flashing |
| A reboot loop: the ROM's `rst:` lines again and again | Power: the radio draws its biggest bursts of current when it starts, which some USB ports and long, thin cables cannot give without a dip; try another port, a short cable or a powered hub. Send the last lines before each restart (`Brownout detector was triggered`, a watchdog's name) |
| The program stops with `Unhandled exception. System.ArgumentException: ...` | A name of more than 32 bytes or a password of more than 64: the message says which |
| Nothing after `Wifi.Connect: joining` for more than 30 s | Wait a minute, then send the log: a Connect that never returns is a bug |
| `chipsharp flash` finds no port, or the COM port is missing in Device Manager | The cable, the bridge's driver (`chipsharp setup -t esp32-devkitc --check` says whether it is there), a monitor that still has the port open |
| `flash` cannot connect | Hold **Boot**, press and release **EN**, release **Boot**, flash again |

## Without a board: QEMU

Espressif's QEMU has no radio, but it has an Ethernet card that ESP-IDF drives the same way up to the address, and `chipsharp setup -t esp32-devkitc --with-emulators` installs it (`qemu-system-xtensa`). Build the program as it is, placeholders and all, for a board that inherits `esp32-devkitc` with that card: copy the repository's `targets` folder (here to `my-targets`), put in its `board` folder a file `esp32-devkitc-openeth.json` that says

```
{ "name": "esp32-devkitc-openeth", "inherits": "esp32-devkitc", "espIdf": { "network": "openeth" } }
```

and build and boot it in PowerShell, in this folder (QEMU's flash is a file of the module's 4 MB, the merged image at its start; quit QEMU with Ctrl+A, then X):

```
chipsharp build bin\Release\net10.0\Esp32Wifi.dll -t esp32-devkitc-openeth --targets ..\..\my-targets -o qemu
$flash = [byte[]]((,255) * 4MB)
[IO.File]::ReadAllBytes("$PWD\qemu\Esp32Wifi.merged.bin").CopyTo($flash, 0)
[IO.File]::WriteAllBytes("$PWD\flash.bin", $flash)
qemu-system-xtensa -machine esp32 -nographic -drive file=flash.bin,if=mtd,format=raw -nic user,model=open_eth
```

QEMU's DHCP server gives `10.0.2.15`. A run of 2026-12-23 with the keys `s`, `d`, `c`, `c` and `x` typed once it had joined, ESP-IDF's own log lines left out (open_eth's "mac filter not supported" at each start and stop):

```
ChipSharp on an ESP32: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 1163 ms
Wifi.Address: 10.0.2.15
IsConnected True, Address 10.0.2.15
Wifi.Disconnect: after 6 ms, IsConnected False, Address 0.0.0.0
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 1008 ms
Wifi.Address: 10.0.2.15
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 1012 ms
Wifi.Address: 10.0.2.15
Keys: c connects again, d disconnects, s prints the status
[10 s] IsConnected True, Address 10.0.2.15
[20 s] IsConnected True, Address 10.0.2.15
```

The radio's own join (WPA2, WPA3, a wrong password, an open network, the times on a real network) is the board's, above.
