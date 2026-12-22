# nrf52840-ble-serial

A serial port over Bluetooth LE on the nRF52840 SuperMini's own radio: a terminal app on a phone connects to
**ChipSharp serial**, and each line it sends comes back with its number, `1: hello`, `2: ...`. It is `BleSerial`,
Nordic's UART Service (service `6E400001-B5A3-F393-E0A9-E50E24DCCA9E`; the phone writes RX, `6E400002-...`; the chip
notifies TX, `6E400003-...`), which Serial Bluetooth Terminal (Android) and Nordic's nRF Toolbox know. The count is
kept in the chip's flash with `Settings`, so it goes on after a reset. The program holds no hex: the characters it
looks for are named constants ([Names, not numbers](../../docs/hardware/names.md)). It runs on Nordic's SoftDevice S140
6.1.1, which the board's Adafruit UF2 bootloader keeps at 0x1000-0x26000, below the program: ChipSharp ships no part of
it.

## Wiring

Nothing for the radio: its antenna is the board's. The console is either:

- **UARTE0** at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`, through a USB-UART adapter at
  3.3 V (the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND`), when you build for
  `nrf52840-supermini`; or
- **the board's own USB-C port**, a serial port on the PC with no adapter, when you build for `nrf52840-supermini-usb`.

## First: does the board have S140 6.1.1?

Double-tap the board's reset button (`RST` to `GND` twice within half a second): the bootloader's drive `NICENANO`
shows up. Open `INFO_UF2.TXT` on it: the line `SoftDevice: S140 6.1.1` says it has it. `SoftDevice: not found`, or
another version, and the program stops at its start saying so, in one line on the console
([Bluetooth LE](../../docs/hardware/ble.md#the-nrf52840-beacon) says what to do then).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840BleSerial.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840BleSerial.dll -t nrf52840-supermini
```

(or `-t nrf52840-supermini-usb` in both, for the console on the USB port). The program calls `BleSerial`, so `build`
links it for the SoftDevice (`nrf52840-supermini: linked for Nordic's SoftDevice S140 6.1.1, as the program uses
Bluetooth LE ...`): its RAM starts at 0x20003000, above the SoftDevice's. It writes
`chipsharp-output\nrf52840-supermini\Nrf52840BleSerial.uf2` and says what it takes: **23.2 KB** of the 784 KB of flash
the bootloader leaves and **2.2 KB** of the 244 KB of RAM the SoftDevice leaves (28.8 KB and 2.8 KB for
`nrf52840-supermini-usb`, its USB console among them). `flash` builds it and copies the .uf2 onto the board's `NICENANO`
drive (double-tap the reset button first; a ChipSharp program built for the USB console board is rebooted into the
drive by `flash` itself, the 1200-baud touch); the board writes the program from 0x26000 on, after the SoftDevice,
restarts and runs it.

## With a phone

1. Install **Serial Bluetooth Terminal** (Kai Morich, Android). Open the console (the adapter's port, or the board's USB
   serial port, at any speed): it says `ChipSharp serial: connect to "ChipSharp serial" in Serial Bluetooth Terminal`
   and `lines so far: 0` (the first time).
2. In the app: the menu, **Devices**, the **Bluetooth LE** tab, **Scan**: **ChipSharp serial** is in the list. Tap it:
   the app connects and opens the port (it says `Connected`), and the console says `a phone opened the port`.
3. Type `hello` and send it: `1: hello` comes back, and the console says `line 1: 5 bytes`. Send a few more: the number
   goes up. A line longer than 20 bytes goes in several writes and comes back whole (cut at 64 bytes); the reply comes
   20 bytes a notification.
4. The app's newline must be CR+LF or LF (its default is CR+LF: the menu, **Settings**, **Send**, **Newline**); with
   none, a line never ends.
5. **Disconnect** (the app's connect button): the console says `the port closed`, and the board advertises again on its
   own: tap it in the app to connect again.
6. **The count is kept**: reset the board (`RST` to `GND` once), connect again and send a line: its number goes on from
   the last one, and the console's `lines so far:` says the count at the start. It is in the last 8 KB of the board's
   storage area, through the SoftDevice's flash calls ([Beside the
   SoftDevice](../../docs/hardware/ble.md#beside-the-softdevice-storage-the-temperature-and-the-usb-console)); flashing
   the program again leaves it.
7. **On the USB console board** (built with `-t nrf52840-supermini-usb`): the console is the board's USB port while the
   phone is connected. With another supply on the board (a battery on its battery pads), unplug the USB cable and plug
   it in again: the program runs on, the port comes back and the console's lines go on (without one, unplugging restarts
   the program). `chipsharp flash` still reboots the board into its drive through that port (the 1200-baud touch) while
   a phone is connected.

nRF Toolbox's UART (Nordic, Android and iOS) works the same way: connect to **ChipSharp serial**, send a line, read the
reply in its log.

Things that should not happen, and what they mean: the board not in the scan at all (no SoftDevice: the console says so
at the start; or the 32.768 kHz crystal did not start, so the program waits in the SoftDevice's enable and prints only
its first lines); a line `Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x...` (put that address in
the chip file's `"ramStart"` and build again); a line `... refused ... This is a bug in ChipSharp` (report it with the
phone's model).

## In Renode

The program runs in Renode's nRF52840 on ChipSharp's own stand-in for the MBR and the SoftDevice, with a phone that a
script plays ([Bluetooth LE](../../docs/hardware/ble.md#in-renode-and-on-the-pc-the-nordic-uart-service)): it connects,
subscribes to TX, sends `hi` and a line of 27 bytes in two writes (both come back numbered, the second in two
notifications), is refused what a phone is refused (reading TX, writing TX, a write of 21 bytes), closes the port (the
next line's reply is dropped), disconnects, connects again and sends an empty line (`4: `). Settings' writes go through
the stand-in's flash calls between the lines.

**Not yet tried on a real board**: `BleSerial` on the nRF52840 is built from Nordic's S140 6.1.1 headers and
specification, and has run on the stand-in only.
