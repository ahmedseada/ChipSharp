# esp32c5-ble-serial

Bluetooth LE on the ESP32-C5-DevKitC-1's own radio, through ESP-IDF's NimBLE host: the board advertises **ChipSharp C5**; a
serial terminal on a phone connects and gets back every byte it sends (`BleSerial`, Nordic's UART Service), and a
characteristic of the board's own counts the lines that came: one byte, which nRF Connect reads and subscribes to. The
program prints ESP-IDF's free memory before and after the radio starts: what Bluetooth LE takes on this chip. The same
program as [esp32s3-ble-serial](../esp32s3-ble-serial/README.md), with this board's LED and console.

A program that uses `Ble` or `BleSerial` is built as an **ESP-IDF app** by itself, as one that uses `Wifi` is
([Bluetooth LE](../../docs/hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble), [ESP-IDF
builds](../../docs/targets/esp-idf.md#bluetooth-le-in-the-esp-idf-build)). Espressif's QEMU has no Bluetooth (its
ESP32-C5 machine stops in the controller's start), so this program has been built, not run: it has
**not yet been tried on a real board**, and this page is the checklist for its first run.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4), optional | an LED's anode (long leg), through a 220 ohm resistor: on while a phone is connected |
| `GND` | the LED's cathode |
| either USB-C port | the PC: the console and the flash |

The LED is an LED of your own on GPIO 4 (wiring below), on while a phone is connected. The console is either USB-C port: **USB Type-C to UART Port** at 115200 baud, or **ESP32-C5 USB Type-C Port**. Nothing for the radio: its antenna
is on the board.

## Build and flash

ESP-IDF is installed once, as for Wi-Fi (no installer runs, your PATH is not changed):

```
chipsharp setup -t esp32c5-devkitc --with-wifi
chipsharp setup -t esp32c5-devkitc --with-wifi --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5BleSerial.dll -t esp32c5-devkitc
chipsharp flash bin\Release\net10.0\Esp32c5BleSerial.dll -t esp32c5-devkitc
```

`build` says `esp32c5-devkitc: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160 MHz)` and what it takes:
the app **585.9 KB** of its 1536 KB partition, **183.1 KB of the 313.4 KB** of internal RAM (the 64 KB heap and the 16 KB stack among it;
measured 2026-12-22). The first build of a program that uses Bluetooth LE builds ESP-IDF's Bluetooth component; the next
ones only link. `flash` writes the bootloader, the partition table and the app. If it cannot connect: hold **BOOT**,
press and release **RESET**, release **BOOT**, and flash again.

## With a phone: the checklist

Do these in order and keep the console's whole log.

1. **The console.** Open the port and press **RESET**: `ChipSharp on an ESP32-C5: Bluetooth LE`, `connect to "ChipSharp
   C5" ...`, then `ESP-IDF's free memory: N bytes` and `with Bluetooth LE on: M bytes`. **Write both numbers down**: their
   difference is what the controller and NimBLE take on this chip, which only a board can measure.
2. **The scan.** In **nRF Connect for Mobile**, **Scan**: **ChipSharp C5** is in the list, connectable, with the flags
   and the name.
3. **The characteristic.** **Connect**: the console says `a phone connected` and the LED comes on. The service
   `6E7C0101-2B5E-4C1A-9C33-5E1D0B7A0001` has one characteristic, Read and Notify: read it (0), turn its notifications on.
   Beside it, the Nordic UART Service and the Generic Access and Generic Attribute services NimBLE makes itself.
4. **Disconnect**: `the phone went: advertising again`, the LED off, the board in the scan again.
5. **The serial port.** In **Serial Bluetooth Terminal** (Android), **Devices**, **Bluetooth LE**, **Scan**, tap
   **ChipSharp C5**: `the port opened`. Send `hello`: it comes back; each line makes the console say `lines so far: 1`,
   `2`, ... A line of more than 20 bytes goes in several writes and comes back whole.
6. **One phone at a time.** With the terminal connected, a second phone cannot connect; disconnect the terminal, connect
   nRF Connect, read the count.

## Wi-Fi and Bluetooth LE in one program

The last step: Wi-Fi beside it, through ESP-IDF's coexistence, which shares the one 2.4 GHz radio between the two in
time (on this chip of one core, the program, Wi-Fi's tasks and NimBLE's share the core too). Add these lines before
`BleSerial.Open(Name);`, with your network filled in **on your PC only, never committed** (`git checkout -- Program.cs`
puts the file back):

```csharp
const string Network = "your-network-name";   // 2.4 or 5 GHz
const string Password = "your-password";
var joined = Wifi.Connect(Network, Password, 30_000);
Console.WriteLine("Wi-Fi: " + joined + ", " + Wifi.Address);
```

Build again: `... as the program uses wifi and ble ...`, about **1240.5 KB** and **237.3 KB** of internal RAM with
the heap (measured on a program like it). Flash it: `Wi-Fi: True, 192.168.1.42`, the two memory lines (write them down:
Wi-Fi and Bluetooth LE together), and steps 2 to 5 above work while Wi-Fi stays connected (the address answers a ping
from the PC). Then put the file back.

Things that should not happen, and what they mean: the board not in the scan (the console says why in a line that starts
`Bluetooth LE:`); `Bluetooth LE: ESP-IDF could not start the Bluetooth controller and NimBLE (... ESP_ERR_NO_MEM)` (the
static memory left ESP-IDF's heap too little: send both memory lines); a line `... refused ... This is a bug in
ChipSharp` (report it, with the phone's model); `System.InvalidOperationException: Ble and BleSerial wait for ESP-IDF's
Bluetooth task ...` (a call between `Interrupts.Off` and `Interrupts.Restore`, which this chip of one core cannot serve).

## On the ESP32-C5 Mini

The same program runs on the ESP32-C5 Mini (`esp32c5-mini`, [its section](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini)): the LED on `IO4` and `GND` (optional), or the Mini's own red LED with nothing to wire: set `Led` to 23 in `Program.cs` (lit when the pin is low, so it is then lit while no phone is connected). The console is its one USB-C port, the chip's USB Serial/JTAG. The checklist above holds, with `-t esp32c5-mini` in its commands:

```
chipsharp setup -t esp32c5-mini --with-wifi
chipsharp setup -t esp32c5-mini --with-wifi --check
chipsharp build bin\Release\net10.0\Esp32c5BleSerial.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5BleSerial.dll -t esp32c5-mini
```

`build` must say `esp32c5-mini: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160 MHz)`. The Mini's size line is **to be measured**: this build has not been run yet, so send its two lines back with the log (it should be within a few KB of the DevKitC-1's above; the app's partition is the same 1.5 MB in the Mini's 4 MB). `flash` writes the same three files with ChipSharp's own flasher through the Mini's one USB-C port; if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again (then press **RST** to run). Write down the two memory lines for the Mini too.
