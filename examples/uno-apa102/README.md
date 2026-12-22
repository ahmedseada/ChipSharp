# uno-apa102

A rainbow that turns round a strip of 16 APA102 LEDs ("DotStar"; SK9822 strips take the same data) on the Arduino Uno's SPI bus (`Apa102`), dimmed with the LEDs' own 5-bit brightness; a press of the button on D2 freezes it in white and back. No heap, which the Uno has none of: the strip's 64 bytes are on the stack. Unlike a WS2812, an APA102 has a clock wire, so the Uno's SPI bus drives it at 4 MHz with no timing of the chip's own. It is `examples/pico-apa102` on the Uno.

**Not yet tried with real LEDs**: it has run in the simulators only, chipsim and avr8js (below). Wokwi has no APA102, so there is no `diagram.json`.

## Wiring

| Uno | To |
|---|---|
| `D13` (SCK) | the strip's CI (clock in; CKI, C) |
| `D11` (MOSI) | the strip's DI (data in; SDI, D) |
| `D2` | one leg of a push button, its other leg to GND |
| `5V`, `GND` | the strip's 5V and GND, for a few LEDs at this brightness; a supply of their own for more |

The Uno's 5 V logic is what the LEDs want on CI and DI: no level shifter. D10, SPI's chip select, stays an output the bus needs; the strip does not use it. Wire the strip's input end (the arrows point away from it).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoApa102.dll -t uno
chipsharp flash bin\Release\net10.0\UnoApa102.dll -t uno
```

It takes 8.7 KB of the Uno's 31.5 KB of flash and 68 bytes of its 2 KB of RAM.

## Simulate

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 200 ms:

```
chipsim atmega328p chipsharp-output\uno\UnoApa102.hex --ms 400 --spi 0=apa102 --input D2=high --input D2=low@200ms --input D2=high@260ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoApa102.hex --ms 400 --spi 0=apa102 --input D2=high --input D2=low@200ms --input D2=high@260ms
```

It prints `SPI0 mode 0, 4000000 Hz`, the strip's 16 colours every 50 ms as the rainbow turns (`SPI0 APA102 16 LEDs: ff0000/4 ff5d00/4 ...`), `USART0: white` at the press, and the strip all `ffffff/4`.

More: [APA102 and SK9822 LEDs](../../docs/components/displays.md#apa102-and-sk9822-leds).
