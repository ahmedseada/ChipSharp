# esp32c3-wifi

The Wi-Fi example on the ESP32-C3 SuperMini: it joins your Wi-Fi network, prints whether it joined, the address the network gave it and how long that took, then prints every 10 seconds that it is still connected. Keys typed on the console try the rest:

| Key | What it does |
|---|---|
| `c` | connects again (`Wifi.Connect`; while connected it leaves the network first, so `c` twice is "Connect twice") |
| `d` | disconnects (`Wifi.Disconnect`) |
| `s` | prints the status now: `IsConnected True, Address 192.168.1.42` |
| any other | prints the list of keys |

The same program as [esp32s3-wifi](../esp32s3-wifi/README.md), with this board's LED and console. A program that uses `Wifi` is built as an **ESP-IDF app** by itself: Espressif's own framework runs the chip and its Wi-Fi driver, and the program runs in one of its tasks, the CPU at 160 MHz ([ESP-IDF builds](../../docs/targets/esp-idf.md#the-risc-v-chips-esp32-c3-esp32-c6-esp32-c5), [Wi-Fi](../../docs/hardware/wifi.md)). Nothing in the program or the command says so: `chipsharp build` sees the calls to `Wifi` and picks the build. It was proven in Espressif's QEMU over its Ethernet card (below); it has **not yet been tried on a real board**, and this page is the checklist for its first real join.

## Wiring

| Board | To |
|---|---|
| the USB-C port | the PC: the console and the flash |

The heartbeat is the board's blue LED on GPIO 8 (lit when the pin is low; a toggle does not mind). The console is the board's one USB-C port, the chip's own USB Serial/JTAG controller (no USB-to-UART bridge, no driver: Windows has the driver built in): what the program prints, the 10-second status lines and the keys it reads are there.

## The first real join: the checklist

Do these in order, one at a time, and keep the serial monitor's whole log.

**1. Install ESP-IDF, once.** In any folder:

```
chipsharp setup -t esp32c3-supermini --with-wifi
chipsharp setup -t esp32c3-supermini --with-wifi --check
```

The first downloads about 1.4 GB on Windows (0.9 GB on Linux; about 4.3 GB on disk) into ChipSharp's tools folder: ESP-IDF v6.1.1, its GCC for the RISC-V chips (`riscv32-esp-elf`, the biggest part), CMake, Ninja, a portable Python and esptool. No installer runs and your PATH is not changed. The second must say `found` on every tool line and end with `Every tool esp32c3-supermini needs is here.`

**2. Put your network into the program.** Open `Program.cs` and fill in the two constants at the top:

```csharp
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network
```

The ESP32-C3 joins **2.4 GHz** networks only (802.11 b/g/n at 2.4 GHz): a router that gives its 2.4 and 5 GHz bands different names needs the 2.4 GHz one. WPA2 or WPA3 (Personal) with a password, or an open network with `""`. **Fill them in on your own PC only and never commit them**: whatever is committed ends up on GitHub for anyone to read. `git diff` shows them before a commit; `git checkout -- Program.cs`, in this folder, puts the placeholders back.

**3. Build.** In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Wifi.dll -t esp32c3-supermini
```

The first build of a Wi-Fi program compiles ESP-IDF itself and takes a few minutes; after that a build takes seconds. Its last lines must say ESP-IDF, 160 MHz and the size:

```
esp32c3-supermini: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)
ESP-IDF app 807.8 KB of its 1536 KB partition (52.6%): code 623.6 KB and constants 100.5 KB in flash, internal RAM 118.2 KB of 313.8 KB (37.7%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22). The four files are in `chipsharp-output\esp32c3-supermini`: `Esp32c3Wifi.bin` (the app), `Esp32c3Wifi.bootloader.bin`, `Esp32c3Wifi.partitions.bin` and `Esp32c3Wifi.merged.bin` (the three in one, for QEMU).

**4. Plug in the board and flash.** Plug the USB-C port into the PC. Its COM port is in Device Manager, under "Ports (COM & LPT)": "USB Serial Device (COM5)". Then:

```
chipsharp flash bin\Release\net10.0\Esp32c3Wifi.dll -t esp32c3-supermini
```

It builds the program again (seconds) and writes three files with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python): the bootloader at `0x0`, the partition table at `0x8000` and the app at `0x10000`, then resets the board. `--flasher esptool` writes them with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it). `--port COM5` picks the port when there are several. If it cannot connect: hold **BOOT**, press and release **RESET** (`RST`), release **BOOT**, and flash again (then press **RESET** to run). Close the serial monitor before you flash: only one program can have the port open.

**5. Open a serial monitor and press RESET.** Any serial terminal on the same COM port, 8N1 (at 115200 baud on the bridge; the chip's own USB port does not mind the speed): PuTTY (Connection type "Serial"), the Arduino IDE's Serial Monitor, or `pyserial-miniterm COM5 115200` from esptool's Python (Ctrl+] quits). Press **RESET**. The chip's ROM lines may come first (`ESP-ROM:esp32c3-...`, `rst:...`, `load:...`, `entry ...`): ESP-IDF itself prints only warnings and errors. Then the program:

```
ChipSharp on an ESP32-C3: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2345 ms
Wifi.Address: 192.168.1.42
[10 s] IsConnected True, Address 192.168.1.42
[20 s] IsConnected True, Address 192.168.1.42
```

(your time and address). On the chip's own USB port, a monitor opened after the reset misses the lines before it: press **RESET** with the monitor open (the port comes back after the reset; some terminals reopen it by themselves). Check the address in your router's list of connected devices: the board shows up as `espressif` or by its MAC address. Let it run a few minutes: every status line should still say `True`.

**6. Then try these, one at a time**, as on the S3 ([its table](../esp32s3-wifi/README.md#the-first-real-join-the-checklist), step 6): a wrong password (`False` after about 30 s, `0.0.0.0`), a network that is not there, an open hotspot with `Password = ""`, `d`, `c`, `c` while connected, and the router's Wi-Fi off for a minute. Write down the time each Connect took.

**7. Send the whole log back**: everything the monitor showed, for each try, with the build's two lines and what flash printed.

## If something goes wrong

| What you see | What to check |
|---|---|
| No output at all | The right COM port; press **RESET** with the monitor open; a USB cable that carries data (some only charge) |
| `Wifi.Connect: False` after 30 s | The name exactly (capitals, spaces), the password, a **2.4 GHz** network (the ESP32-C3 sees no 5 GHz one), WPA2 or WPA3 Personal (not Enterprise), the router's MAC filter or guest isolation, the distance to the router (the SuperMini's small antenna reaches less far than a DevKit's); press `c` to try again without flashing |
| A reboot loop: the ROM's `rst:` lines again and again | Power: the radio draws its biggest bursts of current when it starts, which some USB ports and long, thin cables cannot give without a dip; try another port, a short cable or a powered hub. Send the last lines before each restart (`Brownout detector was triggered`, a watchdog's name) |
| The program stops with `Unhandled exception. System.ArgumentException: ...` | A name of more than 32 bytes or a password of more than 64: the message says which |
| Nothing after `Wifi.Connect: joining` for more than 30 s | Wait a minute, then send the log: a Connect that never returns is a bug |
| `chipsharp flash` finds no port | The cable; a monitor that still has the port open; hold **BOOT** while you press **RESET** and flash again |

## Without a board: QEMU

Espressif's QEMU has no radio, but it has an Ethernet card that ESP-IDF drives the same way up to the address. The test `The_Wi_Fi_example_joins_QEMUs_network_answers_its_keys_and_prints_its_status` (`tests/ChipSharp.Tests/EspIdf/EspIdfRiscvExampleTests.cs`) builds this program as it is for a board that inherits `esp32c3-supermini` with that card, boots it in QEMU's `esp32c3` machine with `-nic user,model=open_eth`, and types the keys `s`, `d`, `c`, `c` and `x` on UART0 (with spaces after them, which it skips, as on the C6 and the C5, whose QEMU UARTs raise their receive interrupt only once 16 bytes have come). QEMU's DHCP server gives `10.0.2.15`. A run of 2026-12-22, ESP-IDF's own log lines left out:

```
ChipSharp on an ESP32-C3: Wi-Fi
Keys: c connects again, d disconnects, s prints the status
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 1139 ms
Wifi.Address: 10.0.2.15
IsConnected True, Address 10.0.2.15
Wifi.Disconnect: after 4 ms, IsConnected False, Address 0.0.0.0
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2602 ms
Wifi.Address: 10.0.2.15
Wifi.Connect: joining, at most 30 s
Wifi.Connect: True after 2603 ms
Wifi.Address: 10.0.2.15
Keys: c connects again, d disconnects, s prints the status
[10 s] IsConnected True, Address 10.0.2.15
[20 s] IsConnected True, Address 10.0.2.15
```

The radio's own join (WPA2, WPA3, a wrong password, an open network, the times on a real network) is the board's, above.
