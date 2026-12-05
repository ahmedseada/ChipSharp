# rp2350zero-seven-segment

Counts from 0 to 9 on a 7-segment display, one pin per segment (GPIO 2 to GPIO 8), one digit a second, no heap.

## Wiring

Segments A to G on GPIO 2 to GPIO 8, each through a 220 ohm resistor; COM to GND (common cathode).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroSevenSegment.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroSevenSegment.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroSevenSegment.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

rp2350js runs it through the RP2350's own bootrom (tools/rp2350-sim: `npm ci` there once):

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroSevenSegment.uf2 --ms 2100
```

GPIO 2 to GPIO 8 show each digit in turn, a second apart (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in rp2350js only, not on an RP2350-Zero yet.
