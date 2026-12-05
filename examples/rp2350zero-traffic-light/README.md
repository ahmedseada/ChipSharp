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

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk and has not run on an RP2350-Zero yet.
