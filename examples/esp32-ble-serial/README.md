# esp32-ble-serial

Bluetooth LE on the ESP32-DevKitC's own radio, through ESP-IDF's NimBLE host: the board advertises **ChipSharp ESP32**; a
serial terminal on a phone connects and gets back every byte it sends (`BleSerial`, Nordic's UART Service), and a
characteristic of the board's own counts the lines that came: one byte, which nRF Connect reads and subscribes to. The
program prints ESP-IDF's free memory before and after the radio starts: what Bluetooth LE takes on this chip. The LED on
GPIO 23 is on while a phone is connected. The same program as [esp32s3-ble-serial](../esp32s3-ble-serial/README.md), with
this board's LED pin and the memory lines of [esp32c3-ble-serial](../esp32c3-ble-serial/README.md).

A program that uses `Ble` or `BleSerial` is built as an **ESP-IDF app** by itself, as one that uses `Wifi` is
([Bluetooth LE](../../docs/hardware/ble.md#the-esp32-s3-and-the-esp32-esp-idfs-nimble), [ESP-IDF
builds](../../docs/targets/esp-idf.md#bluetooth-le-in-the-esp-idf-build)). Nothing in the program or the command says so:
`chipsharp build` sees the calls to `Ble` and `BleSerial` and picks the build. Espressif's QEMU has no Bluetooth, so this
program has been built, not run: it has **not yet been tried on a real board**, and this page is the checklist for its
first run.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23), optional | an LED's anode (long leg), through a 220 ohm resistor: on while a phone is connected |
| `GND` | the LED's cathode |
| the board's USB port | the PC: the console, UART0 at 115200 baud (the board's USB-to-UART bridge) |

Nothing for the radio: its antenna is the module's. GPIO 23 is the LED pin of the other ESP32 examples.

## Build and flash

ESP-IDF is installed once, as for Wi-Fi (no installer runs, your PATH is not changed):

```
chipsharp setup -t esp32-devkitc --with-wifi
chipsharp setup -t esp32-devkitc --with-wifi --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32BleSerial.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32BleSerial.dll -t esp32-devkitc
```

`build` says `esp32-devkitc: an ESP-IDF 6.1.1 app, as the program uses ble (the CPU at 160 MHz)` and what it takes:
the app **392.6 KB** of its 1536 KB partition, **192.7 KB of the 249.7 KB** of internal RAM (the 64 KB heap the text of
the memory lines needs and the 16 KB stack among it; measured 2026-12-23). The first build of a program that uses
Bluetooth LE builds ESP-IDF's Bluetooth component, a few minutes; the next ones only link. `flash` writes the bootloader
at `0x1000`, the partition table and the app with ChipSharp's own client of the chip's ROM loader (`esp-rom`), through
the board's USB-to-UART bridge; `--port COM7` picks the port when there are several. If it cannot connect: hold
**Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `--flasher
esptool` writes the same three files with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback`
installs it).

## With a phone: the checklist

Do these in order and keep the console's whole log.

1. **The console.** Open the board's port at 115200 baud and press **EN**: `ChipSharp on an ESP32: Bluetooth LE`,
   `connect to "ChipSharp ESP32" ...`, then `ESP-IDF's free memory: N bytes` and `with Bluetooth LE on: M bytes`. **Write
   both numbers down**: their difference is what the controller and NimBLE take on this chip, which only a board can
   measure. Nothing else: ESP-IDF's and NimBLE's own logs show warnings and errors only.
2. **The scan.** In **nRF Connect for Mobile** (Nordic, Android and iOS), **Scan**: **ChipSharp ESP32** is in the list,
   connectable, with the flags and the name.
3. **The characteristic.** **Connect**: the console says `a phone connected` and the LED on GPIO 23 comes on. The
   service `6E7C0101-2B5E-4C1A-9C33-5E1D0B7A0001` has one characteristic, `6E7C0102-...`, Read and Notify: read it (0: no
   line yet), turn its notifications on. Beside it, the Nordic UART Service with RX (Write, Write Without Response) and
   TX (Notify), and the Generic Access and Generic Attribute services NimBLE makes itself.
4. **Disconnect** in nRF Connect: `the phone went: advertising again`, the LED off, the board in the scan again.
5. **The serial port.** In **Serial Bluetooth Terminal** (Kai Morich, Android), **Devices**, the **Bluetooth LE** tab,
   **Scan**, tap **ChipSharp ESP32**: the console says `a phone connected` and `the port opened`. Send `hello`: it comes
   back; each line makes the console say `lines so far: 1`, `2`, ... A line of more than 20 bytes goes in several writes
   and comes back whole, 20 bytes a notification.
6. **One phone at a time.** With the terminal connected, a second phone cannot connect; disconnect the terminal, connect
   nRF Connect, turn on the count's notifications, read it: the lines sent so far.

## Wi-Fi and Bluetooth LE in one program

The last step: Wi-Fi beside it, through ESP-IDF's coexistence, which shares the one 2.4 GHz radio between the two. Add
these lines before `BleSerial.Open(Name);`, with your network filled in **on your PC only, never committed** (`git
checkout -- Program.cs` puts the file back):

```csharp
const string Network = "your-network-name";   // 2.4 GHz only
const string Password = "your-password";
var joined = Wifi.Connect(Network, Password, 30_000);
Console.WriteLine("Wi-Fi: " + joined + ", " + Wifi.Address);
```

Build again: `... as the program uses wifi and ble ...`. On the ESP32 the Bluetooth controller keeps 54.8 KB of the
static DRAM, so a program that uses both and makes objects (as this one does, for its memory lines) gets a 32 KB heap,
not 64 ([ESP-IDF builds](../../docs/targets/esp-idf.md#bluetooth-le-in-the-esp-idf-build)). Flash it: `Wi-Fi: True,
192.168.1.42` (your network's address), the two memory lines (write them down: Wi-Fi and Bluetooth LE together), and
steps 2 to 5 above work while Wi-Fi stays connected (the address answers a ping from the PC). Then put the file back.

Things that should not happen, and what they mean: the board not in the scan (the console says why in a line that starts
`Bluetooth LE:`); `Bluetooth LE: ESP-IDF could not start the Bluetooth controller and NimBLE (... ESP_ERR_NO_MEM)` (the
static memory left ESP-IDF's heap too little: send both memory lines); a line `... refused ... This is a bug in
ChipSharp` (report it, with the phone's model).
