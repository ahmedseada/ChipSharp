# esp32c6-zigbee-light

An ESP32-C6 SuperMini as a light in your home's **Zigbee** network. The home's app switches the board's LED as it does a bought lamp, and the BOOT button switches it at the board, which the app then shows.

A board cannot make a Zigbee network, only join one. Something else runs it: a USB coordinator on a computer, with Home Assistant's ZHA or Zigbee2MQTT, or a smart home's hub that speaks Zigbee.

The board joins once and keeps the network, so after a restart it is back by itself. Keys typed on the console:

| Key | What it does |
|---|---|
| `c` | joins a network with a new install code (`Zigbee.CreateCode`, `Zigbee.JoinWithCode`): the board prints it, and you enter it where the network is run |
| `o` | joins a network that is open to new devices just now, without a code (`Zigbee.Join`) |
| `f` | leaves the network and forgets it (`Zigbee.Forget`) |
| `s` | prints the status now: `Connected, 40:4c:...` |
| any other | prints the list of keys |

A program that uses `Zigbee` is built as an **ESP-IDF app** by itself, with Espressif's Zigbee stack ([Zigbee](../../docs/hardware/zigbee.md), [ESP-IDF builds](../../docs/targets/esp-idf.md)). It has **not yet been tried on a real board**, and this page is the checklist for its first run.

## Prefer the code

- **With a code (`c`)** the network's key travels to the board encrypted with a number that only the board and your coordinator know.
- **Without one (`o`)** it travels under a key that everyone knows: whoever listens at that moment has the network's key, and can read and switch everything in it from then on. Keep the network open for as short a time as you can.
- **The code is not in the program.** The board makes a new one each time you press `c`, and keeps it nowhere. It is of no use to anybody once the board has joined, but do not post it before that.
- **The flash is not encrypted**: who holds the board can read the network's key out of it. Press `f` before you give a board away.

## Wiring

| Board | To |
|---|---|
| the USB-C port | the PC, for the console and the flash; later any USB power supply |

The LED is the board's status LED on GPIO 15, the button its BOOT button on GPIO 9. BOOT held down while the board starts puts it into the ROM's download mode, which is what it is for; once the program runs it is a plain button.

## Build and flash

ESP-IDF and Espressif's Zigbee stack are installed once, as for Wi-Fi (no installer runs, your PATH is not changed). If you installed them before Zigbee was there, the first command adds what is missing:

```
chipsharp setup -t esp32c6-supermini --with-wifi
chipsharp setup -t esp32c6-supermini --with-wifi --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t esp32c6-supermini
```

The first build of a program that uses Zigbee compiles ESP-IDF, which takes a few minutes; after that a build takes seconds. Its last lines say

```
esp32c6-supermini: an ESP-IDF 6.1.1 app, as the program uses zigbee (the CPU at 160 MHz)
ESP-IDF app 557.6 KB of its 1536 KB partition (36.3%): code 426.6 KB and constants 62.3 KB in flash, internal RAM 94.2 KB of 441.5 KB (21.3%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22). If it cannot connect: hold **BOOT**, press and release **RESET** (`RST`), release **BOOT**, and flash again.

## With a board and a coordinator: the checklist

Do these in order, and keep what the console shows. Any serial terminal on the board's COM port will do.

1. **The start.** Open the port and press **RESET**: `ChipSharp on an ESP32-C6: a Zigbee light`, the list of keys, `This board has no network yet`. Press **BOOT**: the LED changes, and the console says `Not reported: NotConnected`.
2. **The code.** Press `c`. The board prints one line, `Z:`, its address, `$I:` and the code: the form of the QR code on a bought device's label. Copy the whole line. The board tries again and again until you press a key, so take your time.
3. **Enter it where the network is run**, and open the network:
   - **Home Assistant's ZHA**: run the action *Zigbee Home Automation: Permit* (`zha.permit`) with the line as its `qr_code`. It opens the network too.
   - **Zigbee2MQTT**: *Add install code* in its frontend, or the line as `{"value": "..."}` published to `zigbee2mqtt/bridge/request/install_code/add`. Then permit joining, which it does not do by itself.
   - **Another hub**: its app asks for a code or scans a QR code when it knows install codes. Not every hub does, and not every USB coordinator: then use `o`.
4. **It joins.** Until the code is entered the console says `Zigbee.JoinWithCode: Timeout` or `CodeRefused`; a few seconds after it, `Connected` and the address. The app shows a new device: the maker is `ChipSharp`, the model `Zigbee board`. Write down what it calls it.
5. **From the app.** Switch the light on and off: the LED follows at once, and the console says `OnOff is 1` and `OnOff is 0`.
6. **From the board.** Press **BOOT**: the LED changes, and the app shows it within a second or so.
7. **A restart.** Press **RESET**: `Zigbee.Join: True, None` by itself within a few seconds. Switch it from the app again.
8. **The coordinator off.** Unplug it for a minute, then plug it in again. Press `s` now and then: `Searching` after about 10 seconds without it, `Connected` again a little after it is back.
9. **Forget.** Press `f`: the app shows that the device left, or does not reach it any more. Then `c` again, with the new code: it joins as before.
10. **Without a code, if you like to compare.** Press `f`, remove the device in the app, open the network there, and press `o`: `Zigbee.Join: True, None`.

## If something goes wrong

| What you see | What to check |
|---|---|
| `Zigbee.JoinWithCode: CodeRefused` again and again | A network is open and does not know this code: the whole line, and the last one the board printed (each `c` makes a new one) |
| `Zigbee.JoinWithCode: Timeout` again and again | No network is open: permit joining again (it closes by itself after a minute or a few), and bring the board nearer to the coordinator |
| `o` ends with `Zigbee.Join: False, Timeout`, and the network is open | A coordinator that still has a code for this board does not take it without one: `c`, or remove the device and its code there. Some networks take nobody without a code |
| The app shows the light and cannot switch it | Remove the device in the app, press `f`, and join again: the app asks a board what it is only when it joins |
| The program stops with `Unhandled exception. System.InvalidOperationException: Zigbee could not start the board's radio ...` | Send the line above it, which says which step of Espressif's stack failed |
| `chipsharp flash` finds no port | The cable (some only charge); a terminal that still has the port open; hold **BOOT** while you press **RESET** and flash again |

## Without a board: QEMU and the PC

Espressif's QEMU has no IEEE 802.15.4 radio, and ESP-IDF stops where it turns the radio on. The test `The_example_prints_a_new_code_for_the_network_and_a_key_stops_the_joining_on_QEMUs_C6` (`tests/ChipSharp.Tests/EspIdf/EspIdfZigbeeExampleTests.cs`) builds this program as it is, lets that one function of ESP-IDF's return at once, boots the image in QEMU's `esp32c6` machine and types the keys. So the console and the start and stop of Zigbee's software have been run. A network, the LED and the button are the checklist's, above.

On the PC (`-t host`) a script plays the network: [Zigbee, on the PC](../../docs/hardware/zigbee.md#on-the-pc).
