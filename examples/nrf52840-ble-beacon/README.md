# nrf52840-ble-beacon

A Bluetooth LE beacon on the nRF52840 SuperMini's own radio: phones in reach list **ChipSharp** in their scan, with
manufacturer data from `BleCompany.Testing` (the company identifier the Bluetooth SIG keeps for tests, which
`Ble.Advertise(name, company, data)` puts in front of the program's bytes) and a count that goes up once a second; the
LED (P0.15) toggles with each. The program names the company: it holds no hex and packs no bytes by hand
([Names, not numbers](../../docs/hardware/names.md#bluetooths-assigned-numbers)). Nothing connects: a beacon only advertises. It runs on Nordic's SoftDevice
S140 6.1.1, which the board's Adafruit UF2 bootloader keeps at 0x1000-0x26000, below the program: ChipSharp ships no
part of it.

## Wiring

Nothing for the beacon: the radio, its antenna and the LED (P0.15, lit while high) are the board's.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`, through a USB-UART
adapter at 3.3 V: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND`. Bluetooth LE runs on this board,
`nrf52840-supermini`, and on `nrf52840-supermini-usb` too, whose console is the chip's USB port (no adapter: the
console is a serial port on the PC through the board's USB-C cable; build and flash with `-t nrf52840-supermini-usb`).

## First: does the board have S140 6.1.1?

Double-tap the board's reset button (`RST` to `GND` twice within half a second): the bootloader's drive `NICENANO`
shows up. Open `INFO_UF2.TXT` on it: the line `SoftDevice: S140 6.1.1` says it has it. `SoftDevice: not found`, or
another version, and the program stops at its start saying so, in one line on the console
([Bluetooth LE](../../docs/hardware/ble.md#the-nrf52840-beacon) says what to do then).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840BleBeacon.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840BleBeacon.dll -t nrf52840-supermini
```

The program calls `Ble`, so `build` links it for the SoftDevice (`nrf52840-supermini: linked for Nordic's SoftDevice
S140 6.1.1, as the program uses Bluetooth LE ...`): its RAM starts at 0x20003000, above the SoftDevice's. It writes
`chipsharp-output\nrf52840-supermini\Nrf52840BleBeacon.uf2` and says what it takes: **12.1 KB** of the 784 KB of
flash the bootloader leaves and **260 bytes** of the 244 KB of RAM the SoftDevice leaves (the SoftDevice's event pump,
which a beacon does not use, among them). `flash` builds it and copies
the .uf2 onto the board's `NICENANO` drive (double-tap the reset button first); the board writes the program from
0x26000 on, after the SoftDevice, restarts and runs it.

## With a phone

Install Nordic's **nRF Connect for Mobile** (Android or iOS) and open its scanner: **ChipSharp** is in the list, its
signal strength beside it. Tap it to see its advertising data: the flags, the name, and the manufacturer data: the
company `0xFFFF` (nRF Connect writes it so; `BleCompany.Testing` in the program) with one byte after it that counts up by
one each second (pull down to scan again). The console says once:

```
ChipSharp beacon: look for "ChipSharp" in nRF Connect's scan
```

If the SoftDevice wants more RAM for ChipSharp's settings than the program leaves it, the console says the address it
wants and which setting to change (the chip file's `"ramStart"`), and the program stops.

## In Renode

The tests run it in Renode's nRF52840 on ChipSharp's own stand-in for the MBR and the SoftDevice
(`Nrf52840BleRenodeTests`; [Bluetooth LE](../../docs/hardware/ble.md#in-renode-the-softdevice-stand-in)): the
SoftDevice enabled with the 32.768 kHz crystal, the name and the bytes with count 0 advertised, then count 1 a second
later from the other buffer, then count 2; the LED changes each second.

**Not yet tried on a real board**: the beacon is built from Nordic's S140 6.1.1 headers and specification, and has run
on the stand-in only.
