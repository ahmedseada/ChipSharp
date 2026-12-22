# esp32c6-thread-button

Two ESP32-C6 SuperMinis or more, and the BOOT button of each switches the LED of all of them: with no Wi-Fi, no router and no PC. They talk over **Thread**, a mesh of small devices on the chip's IEEE 802.15.4 radio: each board passes the others' messages on, so the network reaches further than one radio does.

The first board makes the network, and its key with it. The others get the network's credentials at the console, once. Every board keeps them, so after a restart the network is back by itself. Keys typed on the console:

| Key | What it does |
|---|---|
| `n` | makes a new network (`ThreadNetwork.Create`): on the first board only |
| `i` | takes a network's credentials (`ThreadNetwork.Import`): paste them and press Enter. On the others |
| `e` | prints the credentials of this board's network (`ThreadNetwork.Export`), to paste into the next board |
| `f` | forgets the network (`ThreadNetwork.Forget`) |
| `s` | prints the status now: `Leader, fd12:...` |
| any other | prints the list of keys |

A program that uses `ThreadNetwork` is built as an **ESP-IDF app** by itself, with ESP-IDF's OpenThread ([Thread](../../docs/hardware/thread.md), [ESP-IDF builds](../../docs/targets/esp-idf.md)). It has **not yet been tried on a real board**, and this page is the checklist for its first run.

## Who can switch your LED

- **Whoever has the credentials is in the network**, and any board in the network can switch the LEDs: a message is one byte, and the program does not ask who sent it. That is enough for a lamp on a desk, not for a door.
- **The credentials are not in the program**, so nothing secret can end up on GitHub. Never commit the line that `e` prints, and do not send it with a log.
- **The flash is not encrypted**: who holds a board can read them out of it. Press `f` before you give a board away.

## Wiring

| Board | To |
|---|---|
| the USB-C port | the PC, for the console and the flash; later any USB power supply |

The LED is the board's status LED on GPIO 15, the button its BOOT button on GPIO 9. BOOT held down while the board starts puts it into the ROM's download mode, which is what it is for; once the program runs it is a plain button.

## Build and flash

ESP-IDF is installed once, as for Wi-Fi (no installer runs, your PATH is not changed):

```
chipsharp setup -t esp32c6-supermini --with-wifi
chipsharp setup -t esp32c6-supermini --with-wifi --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6ThreadButton.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6ThreadButton.dll -t esp32c6-supermini
```

The first build of a program that uses Thread compiles ESP-IDF and its OpenThread, which takes a few minutes; after that a build takes seconds. Its last lines say

```
esp32c6-supermini: an ESP-IDF 6.1.1 app, as the program uses thread (the CPU at 160 MHz)
ESP-IDF app 575.1 KB of its 1536 KB partition (37.4%): code 438.3 KB and constants 67.8 KB in flash, internal RAM 115.1 KB of 441.5 KB (26.1%) (the program's stack of 16 KB in it)
```

(measured 2026-12-22). Flash the same program on every board: plug them in one at a time, or name the port (`--port COM5`). If it cannot connect: hold **BOOT**, press and release **RESET** (`RST`), release **BOOT**, and flash again.

## With two boards: the checklist

Do these in order, and keep what both consoles show, without the line of credentials. Any serial terminal on the board's COM port will do.

1. **The first board.** Open its port and press **RESET**: `ChipSharp on an ESP32-C6: Thread`, the list of keys, `This board has no network yet`. Press `n`: after about 7 seconds `ThreadNetwork.Create: True, None`, then `Leader, fd...` with its address.
2. **Its credentials.** Press `e`: one long line of digits. Copy it.
3. **The second board.** On its console press `i`, paste the line and press Enter: `ThreadNetwork.Join: True, None`, then its state and address. It may say `Leader` at first: a board that hears nobody leads alone, and the two find each other within a minute or two.
4. **The button.** Press **BOOT** on one board: both LEDs change. Then on the other one. When a press changes only its own board's LED, press `s` on both and wait a little: one of them should be the leader and the other a child or a router.
5. **A restart.** Press **RESET** on the second board: `ThreadNetwork.Join: True, None` by itself, and the buttons work again.
6. **The first board off.** Take its power away. A third board, if you have one, still reaches the second: after about 2 minutes one of those left leads the network.
7. **The distance.** Carry one board away, on a USB power supply, until its button no longer reaches the other. Write down how far that was and what was between them.
8. **Forget.** Press `f` on one board, then `s`: `Off, ::`. Its button switches its own LED only, and says `Not sent: NotConnected`.

## If something goes wrong

| What you see | What to check |
|---|---|
| `ThreadNetwork.Import: BadCredentials` | The whole line, with nothing before or after it; some terminals drop characters of a long paste: set a small delay for each character |
| `ThreadNetwork.Import: AlreadyHasNetwork` | This board has a network: `f` first, then `i` again |
| Both boards say `Leader` for more than a few minutes | They do not hear each other: closer together, and the same network on both (`f` on the second, then steps 2 and 3 again) |
| The program stops with `Unhandled exception. System.InvalidOperationException: ThreadNetwork could not start ...` | Send the line above it, which says which step of ESP-IDF failed |
| `chipsharp flash` finds no port | The cable (some only charge); a terminal that still has the port open; hold **BOOT** while you press **RESET** and flash again |

## Without a board: QEMU

Espressif's QEMU has no IEEE 802.15.4 radio, and ESP-IDF stops where it turns the radio on. The test `The_example_makes_a_network_hands_out_its_credentials_and_forgets_it_on_QEMUs_C6` (`tests/ChipSharp.Tests/EspIdf/EspIdfThreadExampleTests.cs`) builds this program as it is, lets that one function of ESP-IDF's return at once, boots the image in QEMU's `esp32c6` machine and types the keys. So the console, the network's making and its credentials have been run; a second board, the button and the radio are the checklist's, above.
