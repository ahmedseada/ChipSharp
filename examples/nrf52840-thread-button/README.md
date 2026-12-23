# nrf52840-thread-button

Two nRF52840 SuperMinis or more, and the button of each switches the LED of all of them: with no Wi-Fi, no router and no PC. They talk over **Thread**, a mesh of small devices on the chip's IEEE 802.15.4 radio: each board passes the others' messages on, so the network reaches further than one radio does.

The first board makes the network, and its key with it. The others get the network's credentials at the console, once. Every board keeps them, so after a restart the network is back by itself. Keys typed on the console:

| Key | What it does |
|---|---|
| `n` | makes a new network (`ThreadNetwork.Create`): on the first board only |
| `i` | takes a network's credentials (`ThreadNetwork.Import`): paste them and press Enter. On the others |
| `e` | prints the credentials of this board's network (`ThreadNetwork.Export`), to paste into the next board |
| `f` | forgets the network (`ThreadNetwork.Forget`) |
| `s` | prints the status now: `Leader, fd12:...` |
| any other | prints the list of keys |

A program that uses `ThreadNetwork` is built with **OpenThread** by itself ([Thread](../../docs/hardware/thread.md#on-the-nrf52840)). Two emulated boards have talked to each other with it. It is **not yet tried on a real board**, and this page is the checklist for its first run.

The same program works with [esp32c6-thread-button](../esp32c6-thread-button/README.md): the port and the message are the same, so a SuperMini of each kind can be in one network.

## Who can switch your LED

- **Whoever has the credentials is in the network**, and any board in the network can switch the LEDs: a message is one byte, and the program does not ask who sent it. That is enough for a lamp on a desk, not for a door.
- **The credentials are not in the program**, so nothing secret can end up on GitHub. Never commit the line that `e` prints, and do not send it with a log.
- **The flash is not encrypted**: who holds a board can read them out of it. Press `f` before you give a board away.

## Wiring

For each board:

| Board | To |
|---|---|
| `P0.22` | one leg of a push button |
| `GND` | its other leg |
| the USB-C port | the PC, for the console and the flash; later any USB power supply |

The button needs no resistor: `Pin.Input` with `Pull.Up` keeps the pin high until the button takes it to GND. The LED is the board's own, on P0.15. No button at hand? Touch `P0.22` with a wire from `GND`.

**The console** has two ways, and the checklist is the same for both:

| Target | Console | |
|---|---|---|
| `nrf52840-supermini-usb` | the board's own USB port | nothing more to wire |
| `nrf52840-supermini` | P0.06 (TX) and P0.08 (RX), 115200 baud | through a USB-UART adapter at 3.3 V: its `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND`. The emulator ran this one |

## Build and flash

OpenThread's sources, and the radio's driver, are installed once (18.6 MB, on Windows 20.2 MB with 7-Zip, which unpacks one of them; no installer runs, your PATH is not changed):

```
chipsharp setup -t nrf52840-supermini-usb
chipsharp setup -t nrf52840-supermini-usb --check
```

Then, in this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840ThreadButton.dll -t nrf52840-supermini-usb
chipsharp flash bin\Release\net10.0\Nrf52840ThreadButton.dll -t nrf52840-supermini-usb
```

The first build compiles OpenThread, which takes longer than the ones after it. Its last lines say

```
nrf52840-supermini-usb: built with OpenThread as a router, as the program uses ThreadNetwork
flash 194.3 KB of 784 KB (24.8%), RAM 22.6 KB of 256.0 KB (stack 8 KB reserved)
```

(measured 2026-12-23; with `-t nrf52840-supermini` 190.4 KB and 22.1 KB). Flash the same program on every board, one at a time: double-tap the board's reset (`RST` to `GND` twice within half a second) so that its `NICENANO` drive shows up, and `flash` copies the .uf2 onto it.

## With two boards: the checklist

Do these in order, and keep what both consoles show, without the line of credentials. Open the port with DTR on, as PuTTY does.

1. **The first board.** Open its port and press `s`: `Off, ::`. (On the USB console the lines from before you opened the port are gone. Any other key prints the list of keys.)
2. **Make the network.** Press `n`: within about 10 seconds `ThreadNetwork.Create: True, None`, then `Leader, fd...` with its address. This is the first proof that the 32.768 kHz crystal and the radio start.
3. **Its credentials.** Press `e`: one long line of digits. Copy it.
4. **The second board.** On its console press `i`, paste the line and press Enter: `ThreadNetwork.Join: True, None`, then its state and address. It may say `Leader` at first: a board that hears nobody leads alone, and the two find each other within a minute or two.
5. **The button.** Press the button of one board: both LEDs change. Then the other one's. When a press changes only its own board's LED, press `s` on both and wait a little: one of them should be the leader and the other a child or a router.
6. **A restart.** Reset the second board once (`RST` to `GND`): `ThreadNetwork.Join: True, None` by itself, and the buttons work again. Give it a minute.
7. **The first board off.** Take its power away. A third board, if you have one, still reaches the second: after about 2 minutes one of those left leads the network.
8. **The distance.** Carry one board away, on a USB power supply, until its button no longer reaches the other. Write down how far that was and what was between them.
9. **Forget.** Press `f` on one board, then `s`: `Off, ::`. Its button switches its own LED only, and says `Not sent: NotConnected`.

## If something goes wrong

| What you see | What to check |
|---|---|
| `the board's 32.768 kHz crystal (P0.00 and P0.01) does not start` | Some copies of the board come without that crystal, or with a bad one. Thread cannot work on it; try another board, and tell which one it was |
| `ThreadNetwork.Import: BadCredentials` | The whole line, with nothing before or after it; some terminals drop characters of a long paste: set a small delay for each character |
| `ThreadNetwork.Import: AlreadyHasNetwork` | This board has a network: `f` first, then `i` again |
| Both boards say `Leader` for more than a few minutes | They do not hear each other: closer together, and the same network on both (`f` on the second, then steps 3 and 4 again) |
| The build says a source tree was not found | `chipsharp setup -t nrf52840-supermini-usb` |
| Nothing on the USB console | The terminal must open the port with DTR on; press a key, as what was printed before is gone |

## Without a board: Renode

The test `The_example_makes_a_network_hands_out_its_credentials_and_forgets_it_in_Renode` (`tests/ChipSharp.Tests/Nrf52840/Nrf52840ThreadExampleTests.cs`) runs this program in Renode's nRF52840 and types the keys. Two emulated boards that talk are `Nrf52840ThreadRenodeTests`. The emulator has no USB for this chip, and none of the radio's real times: those are the checklist's.
