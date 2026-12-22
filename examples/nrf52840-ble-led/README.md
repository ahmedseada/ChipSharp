# nrf52840-ble-led

A Bluetooth LE peripheral on the nRF52840 SuperMini's own radio: a phone connects to **ChipSharp LED**, switches the
board's LED by writing a characteristic, and gets a notification each time a button is pressed or let go. The service
is Nordic's LED Button Service (service `00001523-1212-EFDE-1523-785FEABCD123`; the button's characteristic
`00001524-...`, read and notified, 1 pressed, 0 released; the LED's `00001525-...`, read and written, 1 on, 0 off),
which Nordic's apps know. The program holds no hex: the pins and the UUIDs are named constants, the access is
`BleAccess`'s names ([Names, not numbers](../../docs/hardware/names.md)). It runs on Nordic's SoftDevice S140 6.1.1,
which the board's Adafruit UF2 bootloader keeps at 0x1000-0x26000, below the program: ChipSharp ships no part of it.

## Wiring

| Board | To |
|---|---|
| `P0.22` (the Pro Micro's D4) | one leg of a push button |
| `GND` | its other leg |

The button needs no resistor: `Pin.Input` with `Pull.Up` turns the pin's pull-up on, so the pin is high until the
button takes it to GND. The LED is the board's own (P0.15, lit while high); the radio and its antenna are the board's.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`, through a USB-UART
adapter at 3.3 V: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND`. Bluetooth LE runs on this
board, `nrf52840-supermini`; `nrf52840-supermini-usb`, whose console is the chip's USB port, refuses it for now (the
SoftDevice keeps the USB power events' interrupt; a later step).

## First: does the board have S140 6.1.1?

Double-tap the board's reset button (`RST` to `GND` twice within half a second): the bootloader's drive `NICENANO`
shows up. Open `INFO_UF2.TXT` on it: the line `SoftDevice: S140 6.1.1` says it has it. `SoftDevice: not found`, or
another version, and the program stops at its start saying so, in one line on the console
([Bluetooth LE](../../docs/hardware/ble.md#the-nrf52840-beacon) says what to do then).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840BleLed.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840BleLed.dll -t nrf52840-supermini
```

The program calls `Ble`, so `build` links it for the SoftDevice (`nrf52840-supermini: linked for Nordic's SoftDevice
S140 6.1.1, as the program uses Bluetooth LE ...`): its RAM starts at 0x20003000, above the SoftDevice's. It writes
`chipsharp-output\nrf52840-supermini\Nrf52840BleLed.uf2` and says what it takes: **20.3 KB** of the 784 KB of flash
the bootloader leaves and **1.9 KB** of the 244 KB of RAM the SoftDevice leaves. `flash` builds it and copies the .uf2
onto the board's `NICENANO` drive (double-tap the reset button first); the board writes the program from 0x26000 on,
after the SoftDevice, restarts and runs it.

## With a phone

1. Install Nordic's **nRF Connect for Mobile** (Android or iOS) and open its scanner: **ChipSharp LED** is in the list.
   The console says `ChipSharp LED: connect to "ChipSharp LED" in nRF Connect`.
2. Tap **Connect**. The console says `a phone connected`. nRF Connect lists the services: Generic Access, Generic
   Attribute, and Nordic's LED Button Service (it may show it and its two characteristics by name, or as their UUIDs
   `00001523-...`, `00001524-...` and `00001525-...`).
3. **The LED**: on the LED's characteristic (`00001525-...`) tap the up arrow (write), choose a byte array, write `01`:
   the board's LED lights and the console says `LED on`; write `00`: it goes out, `LED off`. The down arrow (read) gives
   back the last byte written.
4. **The button**: on the button's characteristic (`00001524-...`) tap the triple arrow (notifications on). Press the
   button: its value turns `01`; let it go: `00`. Each press and release comes at once, as a notification.
5. **Disconnect** (the button at the top): the console says `the phone went: advertising again`, and the board is in
   the scanner's list again. Connect again: the notifications are off until you turn them on (nothing is bonded), and
   the LED's characteristic reads the last byte written.

Things that should not happen, and what they mean: the board not in the list at all (no SoftDevice: the console says so
at the start; or the 32.768 kHz crystal did not start, so the program waits in the SoftDevice's enable and prints only
its first line); a line `Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x...` (put that address in
the chip file's `"ramStart"` and build again); a line `... refused ... This is a bug in ChipSharp` (report it with the
phone's model).

## In Renode

The program runs in Renode's nRF52840 on ChipSharp's own stand-in for the MBR and the SoftDevice
([Bluetooth LE](../../docs/hardware/ble.md#in-renode-the-gatt-server-and-a-scripted-phone)), with a phone that a script
plays: it connects, asks for a larger MTU, a longer data length and the 2 Mbps PHY (each answered), subscribes to the
button (the system attributes asked for and set), writes `01` and `00` to the LED (the LED follows), reads it back,
gets the button's two notifications when the run takes P0.22 low and high again, disconnects (the board advertises
again) and connects again.

**Not yet tried on a real board**: the peripheral is built from Nordic's S140 6.1.1 headers and specification, and has
run on the stand-in only.
