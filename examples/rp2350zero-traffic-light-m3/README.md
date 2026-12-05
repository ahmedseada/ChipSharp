# rp2350zero-traffic-light-m3

The traffic light of `rp2350zero-traffic-light` written with classes, a list, an enum, a table of steps and an event; it uses the heap.

## Wiring

The same as `rp2350zero-traffic-light`: lane 1 on GPIO 17-19, lane 2 on GPIO 20-22 (pads under the board), the step display on GPIO 2-8, the turn display on GPIO 9-15, the button from GPIO 26 to GND.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLightM3.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

rp2350js runs it through the RP2350's own bootrom (tools/rp2350-sim: `npm ci` there once):

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLightM3.uf2 --ms 9000 --input 26=low@2500ms --input 26=high@2700ms
```

It prints what `rp2350zero-traffic-light` prints, line for line (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in rp2350js only, not on an RP2350-Zero yet.
