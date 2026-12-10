# nrf52840-servo

A servo sweeps from 0 to 180 degrees and back, two degrees every 20 ms: 50 pulses a second on P0.24, 1000 to 2000 us long, made by the chip's PWM0 (16 MHz / 16, 20000 counts of 1 us a period). Each 30 degrees go to the console with the pulse's length.

## Wiring

| Board | To |
|---|---|
| `P0.24` (D5) | the servo's signal (orange) |
| `B+`/`RAW`, or a 5 V supply | its + (red) |
| `GND` | its - (brown) |

Most servos take the 3.3 V signal as it is. A servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the board's `GND` too.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB, which the bootloader uses for its drive and ChipSharp does not use yet, so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840Servo.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840Servo.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840Servo.uf2` and says what it takes: **7.3 KB** of flash and **208 bytes** of RAM. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: the console says each 30 degrees; Renode's nRF52840 has no PWM, so the pulses themselves are not there.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
