# rp2350zero-blink

Blinks an LED of your own on GPIO 15: half a second on, half a second off, with a delay loop. It is `pico-blink` with the RP2350-Zero's pin.

## Wiring

An LED of your own on GPIO 15: GPIO 15 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode (its long leg), the LED's cathode to GND. The board's own LED, a WS2812 RGB LED on GPIO 16, takes timed pulses that a plain pin cannot give; `rp2350zero-rgb-led` lights it through PIO.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroBlink.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroBlink.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroBlink.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroBlink.uf2 --ms 1200
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroBlink.uf2 --ms 1200
```

GPIO 15 is driven low, then goes high as the loop starts and changes every 500.0 ms; `Rp2350SimulatorTests` checks it, and that the bootrom will not start the image without its IMAGE_DEF.

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.

## On the Pimoroni Pico Plus 2

The same program builds for the Pimoroni Pico Plus 2 (`pico-plus2`, an RP2350B with 16 MB of flash and 8 MB of PSRAM),
which is not one of the owner's boards: not yet tried on a real board. The LED of your own goes on `GP15` as above
(the board's own green LED is on GPIO 25, which this program does not drive).

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroBlink.dll -t pico-plus2
chipsharp flash bin\Release\net10.0\Rp2350ZeroBlink.dll -t pico-plus2
chipsim rp2350 chipsharp-output\pico-plus2\Rp2350ZeroBlink.uf2 --ms 1200 --psram
```

`build` says `flash 2.8 KB of 16384 KB (0.0%), RAM 40 bytes of 40 KB (stack 8 KB reserved)`; to flash, hold BOOT while
plugging the board in, as on the RP2350-Zero. chipsim prints GPIO 15's changes, as above. [The Pico Plus 2's
page](../../docs/targets/pico-plus2.md) has the rest.
