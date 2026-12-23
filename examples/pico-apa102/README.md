# pico-apa102

A rainbow that turns round a strip of 30 APA102 LEDs ("DotStar"; SK9822 strips take the same data) on the Raspberry Pi Pico's SPI0 (`Apa102`), dimmed with the LEDs' own 5-bit brightness. A press of the button freezes the strip in white, the next one brings the rainbow back. No heap.

**Not yet tried with real LEDs.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | To |
|---|---|
| `GP18` (pin 24), SPI0's SCK | the strip's CI (clock in; CKI, C) through a 74AHCT125, or straight for a short strip |
| `GP19` (pin 25), SPI0's TX | the strip's DI (data in; SDI, D) the same way |
| `GP15` (pin 20) | one leg of a push button, its other leg to GND |
| `GND` | the strip's GND, and its supply's |

- The LEDs run on 5 V: a supply of their own for more than a few, about 60 mA an LED at full white. The program keeps them dim (`Current = 4` of 31), so 30 LEDs draw little; raise it only with a supply that can.
- The LEDs want about 3.5 V on CI and DI; the Pico gives 3.3 V. A 74AHCT125 (powered from 5 V) between them is the sure way; a short strip often works without.
- Wire the strip's input end (the arrows point away from it).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoApa102.dll -t pico
chipsharp flash bin\Release\net10.0\PicoApa102.dll -t pico
```

It takes 6.0 KB of the Pico's flash and 24 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 200 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoApa102.uf2 --ms 400 --spi 0=apa102 --input 15=high --input 15=low@200ms --input 15=high@260ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoApa102.uf2 --ms 400 --spi 0=apa102 --input 15=high --input 15=low@200ms --input 15=high@260ms
```

It prints `SPI0 mode 0, 3906250 Hz`, then the strip's 30 colours every 50 ms as the rainbow turns (`SPI0 APA102 30 LEDs: ff0000/4 ff3300/4 ...`, each LED's red, green and blue and its brightness), `UART0: white` at the press, and the strip all `ffffff/4`.

More: [APA102 and SK9822 LEDs](../../docs/components/displays.md#apa102-and-sk9822-leds).
