# nrf52840-classes

The traffic light with records, classes, an iterator and a `List`: a `readonly record struct` for each lane, a class for each signal, an iterator for the steps of a turn, and a button whose interrupt cuts a green short. It uses the heap, 224 KB on the nRF52840.

## Wiring

Each LED's anode to its pin through 220 ohm, its cathode to `GND`:

| Lane | Red | Yellow | Green |
|---|---|---|---|
| 1 | `P0.24` (D5) | `P1.00` (D6) | `P0.11` (D7) |
| 2 | `P1.04` (D8) | `P1.06` (D9) | `P1.11` (D14) |

The button between `P0.22` (D4) and `GND`.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB, which the bootloader uses for its drive and ChipSharp does not use yet, so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840Classes.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840Classes.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840Classes.uf2` and says what it takes: **18.1 KB** of flash and **1.2 KB** of RAM, besides the heap's 224 KB. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: the console says each turn's steps, and the test's press at 2.5 s cuts lane 1's green short.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
