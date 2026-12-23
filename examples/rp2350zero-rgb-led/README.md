# rp2350zero-rgb-led

The RP2350-Zero's own LED cycles colours: red, yellow, green, cyan, blue and magenta, half a second each, at an eighth of
its brightness. The LED is the board's WS2812 RGB LED on GPIO 16, which takes its colour as 24 timed pulses that a
plain pin cannot make: `Ws2812Pin` (ChipSharp.Components) makes them with one of the RP2350's PIO state machines
(`Bitstream` in ChipSharp.Hardware), at the WS2812B-V5's times. It has no Pico twin; `pico-ws2812` drives a strip on
a Pico instead.

**Not yet tried on a real board**: it has run in rp2350js only (below), not on an RP2350-Zero yet.

## Wiring

None: the LED is on the board. If red and green come out the other way round (yellow and cyan look right, red shows
green), the board's LED takes its colours as red, green, blue: give `Ws2812Order.Rgb` as the third argument of
`new Ws2812Pin(...)`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroRgbLed.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroRgbLed.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroRgbLed.uf2` (6.1 KB of flash, 236 bytes of SRAM). To flash, hold
the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named
`RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md)
has the rest, and [the WS2812 part](../../docs/components/displays.md#addressable-rgb-leds-ws2812b-sk6812) how the
pulses are made.

## In the simulator

chipsim runs it through the RP2350's own bootrom, its PIO driving GPIO 16 (`chipsim` is
`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from
`chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names); the simulator's WS2812
(`--pin 16=ws2812`) decodes the pin's pulses back into the LED's colour:

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroRgbLed.uf2 --ms 3200 --pin 16=ws2812
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is
ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroRgbLed.uf2 --ms 3200 --pin 16=ws2812
```

```
[     0.687 ms] WS2812 GPIO16 bits: 0 is 320/960 ns, 1 is 640/640 ns
[     0.687 ms] WS2812 GPIO16 200000
[   501.023 ms] WS2812 GPIO16 202000
[  1001.359 ms] WS2812 GPIO16 002000
...
```

Each bit within the WS2812B-V5's times and the SK6812's (the device says so when one is not); `Rp2350SimulatorTests`
checks it.
