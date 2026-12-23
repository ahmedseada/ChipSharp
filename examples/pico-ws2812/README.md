# pico-ws2812

A strip of 8 WS2812B LEDs (a NeoPixel stick) on the Raspberry Pi Pico's GPIO 2: a red dot runs along it over a dim
blue, five steps a second. `Ws2812Pin` (ChipSharp.Components) makes the LEDs' pulses with one of the RP2040's PIO state
machines (`Bitstream` in ChipSharp.Hardware), at the WS2812B-V5's times, so any GPIO serves; `Ws2812` over SPI0's TX
(docs/components/displays.md) is the other way on a Pico. It has no RP2350-Zero twin: `rp2350zero-rgb-led` lights that
board's own LED.

**Not yet tried on a real board**: it has run in the rp2040js simulator only (below).

## Wiring

The strip's DIN to GPIO 2 (a 330 ohm resistor in series is kind to the first LED), its GND to the Pico's GND, its 5V to
VBUS (pin 40, the USB's 5 V). Eight LEDs at this brightness draw some 10 to 60 mA; at full white each LED draws up to
60 mA, too much for a USB port beyond a few. A strip at 5 V wants 3.5 V on DIN by the earlier WS2812B datasheet; the
Pico's 3.3 V usually works, and a level shifter (a 74AHCT125) makes it sure. If red and green come out the other way
round, give the strip's order as the third argument of `new Ws2812Pin(...)` (`Ws2812Order.Rgb`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoWs2812.dll -t pico
chipsharp flash bin\Release\net10.0\PicoWs2812.dll -t pico
```

`build` writes `chipsharp-output\pico\PicoWs2812.uf2` (6.4 KB of flash, 208 bytes of RAM). To flash, hold BOOTSEL while
plugging the Pico in: it shows a drive named `RPI-RP2`, and `flash` copies the .uf2 there.

## In the simulator

chipsim runs it (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), its PIO run cycle by cycle in
simulated time; the simulator's WS2812 chain (`--pin 2=ws2812`) decodes the pin's pulses back into the LEDs' colours:

```
chipsim rp2040 chipsharp-output\pico\PicoWs2812.uf2 --ms 700 --pin 2=ws2812
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoWs2812.uf2 --ms 700 --pin 2=ws2812
```

```
[     0.875 ms] WS2812 GPIO2 bits: 0 is 288/960 ns, 1 is 624/624 ns
[     0.875 ms] WS2812 GPIO2 400000 00000a 00000a 00000a 00000a 00000a 00000a 00000a
[   201.428 ms] WS2812 GPIO2 00000a 400000 00000a 00000a 00000a 00000a 00000a 00000a
...
```

Each bit within the WS2812B-V5's times and the SK6812's (the device says so when one is not); `Ws2812PinSimulatorTests`
checks it. The interpreter does not run this example: the bit stream is the native code's alone.
