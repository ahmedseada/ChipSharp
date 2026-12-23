# esp32s3-ble-serial

Bluetooth LE on the ESP32-S3-DevKitC-1's own radio, through ESP-IDF's NimBLE host: the board advertises **ChipSharp
S3**; a serial terminal on a phone connects and gets back every byte it sends (`BleSerial`, Nordic's UART Service:
service `6E400001-B5A3-F393-E0A9-E50E24DCCA9E`, the phone writes RX `6E400002-...`, the board notifies TX
`6E400003-...`), and a characteristic of the board's own counts the lines that came: one byte, which nRF Connect reads
and subscribes to (service `6E7C0101-2B5E-4C1A-9C33-5E1D0B7A0001`, characteristic `6E7C0102-...`). The LED on GPIO 4 is
on while a phone is connected. The same program runs on the ESP32-DevKitC (`-t esp32-devkitc`), GPIO 4 too.

A program that uses `Ble` or `BleSerial` is built as an **ESP-IDF app** by itself, as one that uses `Wifi` is:
Espressif's framework runs the chip and its Bluetooth controller, and NimBLE, its Bluetooth LE host, runs the radio
([Bluetooth LE](../../docs/hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble), [ESP-IDF
builds](../../docs/targets/esp-idf.md)). Nothing in the program or the command says so: `chipsharp build` sees the calls
to `Ble` and `BleSerial` and picks the build. Espressif's QEMU has no Bluetooth, so this program has been built, not run:
this page is the checklist for its **first run on a board**.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4), optional | an LED's anode (long leg), through a 220 ohm resistor: on while a phone is connected |
| `GND` | the LED's cathode |
| the Micro-USB port marked **UART** | the PC: the console, UART0 at 115200 baud |

Nothing for the radio: its antenna is the module's.

## Build and flash

ESP-IDF is installed once, as for Wi-Fi (about 0.8 GB to download; no installer runs, your PATH is not changed):

```
chipsharp setup -t esp32s3-devkitc --with-wifi
chipsharp setup -t esp32s3-devkitc --with-wifi --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3BleSerial.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3BleSerial.dll -t esp32s3-devkitc --port COM7
```

`build` says `esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160 MHz)` and what it takes:
the app **416.4 KB** of its 1536 KB partition, **119.1 KB** of the 349.8 KB of internal RAM (the program's 16 KB stack
among it). The first build of a program that uses Bluetooth LE builds ESP-IDF's Bluetooth component, a few minutes; the
next ones only link. `flash` writes the three files (the bootloader, the partition table and the app) through the port
marked UART. For the ESP32-DevKitC, `-t esp32-devkitc` in both: **391.7 KB**, **128.6 KB** of 249.7 KB.

## With a phone: the checklist

Do these in order and keep the console's whole log.

1. **The console.** Open the port marked UART at 115200 baud and reset the board: `ChipSharp on an ESP32-S3: Bluetooth
   LE`, then `connect to "ChipSharp S3" in Serial Bluetooth Terminal, or read its count in nRF Connect`. Nothing else:
   ESP-IDF's and NimBLE's own logs show warnings and errors only.
2. **The scan.** In **nRF Connect for Mobile** (Nordic, Android and iOS), **Scan**: **ChipSharp S3** is in the list,
   connectable, its advertising data the flags and the name (nRF Connect's details: "LE General Discoverable",
   "BR/EDR Not Supported", Complete Local Name `ChipSharp S3`).
3. **The characteristic.** **Connect**: the console says `a phone connected` and the LED on GPIO 4 comes on. The
   service `6E7C0101-2B5E-4C1A-9C33-5E1D0B7A0001` has one characteristic, `6E7C0102-...`, Read and Notify: read it
   (0: no line yet), then tap its notifications on. Beside it, the Nordic UART Service with RX (Write, Write Without Response) and
   TX (Notify), and the Generic Access and Generic Attribute services NimBLE makes itself (Device Name `ChipSharp S3`).
4. **Disconnect** in nRF Connect: the console says `the phone went: advertising again`, the LED goes off, and the board
   is in the scan again.
5. **The serial port.** Install **Serial Bluetooth Terminal** (Kai Morich, Android). The menu, **Devices**, the
   **Bluetooth LE** tab, **Scan**, then tap **ChipSharp S3**: the app connects and opens the port; the console says `a
   phone connected` and `the port opened`. Send `hello`: `hello` comes back. Each line (the app's newline is CR+LF by
   default) makes the console say `lines so far: 1`, `2`, ...; a line of more than 20 bytes goes in several writes and
   comes back whole, 20 bytes a notification.
6. **Both at once.** With the terminal connected, a second phone with nRF Connect cannot connect (one phone at a time):
   disconnect the terminal, connect nRF Connect, turn on the count's notifications, read it: the lines sent so far.
7. **The ESP32.** Build and flash the same program with `-t esp32-devkitc` (an ESP32-DevKitC, its port marked by the
   USB bridge) and do steps 1 to 6 again: the console's first line says `ChipSharp on an ESP32-S3` there too (the text
   is the program's), everything else the same.

## Wi-Fi and Bluetooth LE in one program

The last step of the checklist: the same program with Wi-Fi beside it, through ESP-IDF's coexistence, which shares the
one 2.4 GHz radio between the two. Add these lines to `Program.cs` before `BleSerial.Open(Name);`, with your network's
name and password filled in **on your PC only, never committed** (`git checkout -- Program.cs` puts the file back):

```csharp
const string Network = "your-network-name";   // 2.4 GHz only
const string Password = "your-password";
var joined = Wifi.Connect(Network, Password, 30_000);
Console.WriteLine("Wi-Fi: " + joined + ", " + Wifi.Address);
```

Build again: `build` says `... an ESP-IDF 6.1.1 app, as the program uses wifi and ble ...`. Flash it; the console says
`Wi-Fi: True, 192.168.1.42` (your network's address), and steps 2 to 5 above work as before while Wi-Fi stays connected
(the address answers a ping from the PC). Then put the file back.

Things that should not happen, and what they mean: the board not in the scan at all (the console says why in a line that
starts `Bluetooth LE:`; else note the board and the phone); a line `Bluetooth LE: ESP-IDF could not start the Bluetooth
controller and NimBLE (... ESP_ERR_NO_MEM)` (the static memory left ESP-IDF's heap too little); a line `... refused ...
This is a bug in ChipSharp` (report it, with the phone's model).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) build the same program with their own target, which knows their 16 MB of flash and their 8 MB of PSRAM; the steps above are the same, with `-t esp32s3-n16r8` (the setup too: `chipsharp setup -t esp32s3-n16r8 --with-wifi`):

```
chipsharp build bin\Release\net10.0\Esp32s3BleSerial.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3BleSerial.dll -t esp32s3-n16r8 --port COM7
```

`build` says `esp32s3-n16r8: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160 MHz)` and `ESP-IDF app 422.9 KB of its 1536 KB partition (27.5%): code 258.4 KB and constants 64.9 KB in flash, internal RAM 122.4 KB of 349.8 KB (35.0%) (the program's stack of 16 KB in it)` (measured 2026-12-23). The app's partition is the same 1536 KB, and the 16 MB leave Storage 14784 KB after it; ESP-IDF brings the PSRAM up as it starts. The console of an ESP-IDF build is UART0: on this board the USB-C port marked **COM** (a CH343P bridge, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there), where the DevKitC-1 has its port marked **UART**; `flash` writes the board through either port. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
