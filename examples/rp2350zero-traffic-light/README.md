# rp2350zero-traffic-light

A traffic light: two lanes of LEDs, two countdown 7-segment displays and a button, with no heap (static methods, arrays, an interrupt).

## Wiring

| What | RP2350-Zero |
|---|---|
| lane 1: red, yellow, green | GPIO 17, 18, 19 (pads under the board) |
| lane 2: red, yellow, green | GPIO 20, 21, 22 (pads under the board) |
| step display, segments A..G | GPIO 2..8 |
| turn display, segments A..G | GPIO 9..15 |
| button | GPIO 26, to GND |

Each LED and segment through a 220 ohm resistor; the displays common cathode, COM to GND. The board's edge pins are too few: the lights are on the pads underneath (GPIO 16 is the WS2812's).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroTrafficLight.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroTrafficLight.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLight.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLight.uf2 --ms 9000 --input 26=low@2500ms --input 26=high@2700ms
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLight.uf2 --ms 9000 --input 26=low@2500ms --input 26=high@2700ms
```

The button pressed at 2.5 s cuts lane 1's green short: `UART0: lane : 1 interrupted, move to lane 2` (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
