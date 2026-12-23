# attiny85-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift register: three pins drive the eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. That is the trick for a chip with five pins.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

The ATtiny85 has no SPI controller: ChipSharp's `Spi` drives the bus with the chip's USI in its three-wire mode, as Atmel's AVR319 does, the clock on PB2 (USCK) and the data on PB1 (DO). `Spi.WriteByte` shifts the segments' byte into the 74HC595, most significant bit first, so its output Qn holds bit n (bit 0 = segment A); a pulse on the latch (STCP) puts the byte on its outputs all at once. The latch is PB0: the USI's DI, which `Spi.Open` takes as its RX pin (the USI's pins are fixed), but nothing is read back here, so `Pin.Output(0)` makes PB0 a plain output after it. The program writes nothing to the console. It is `examples/pico-spi-shift-register` on the ATtiny85's pins.

All three pins are free on the Digispark too (P0, P1, P2), so the same program builds for both targets: `attiny85`, the chip on its own on a breadboard at 8 MHz, and `digispark` at 16.5 MHz (below, "On the Digispark").

## Wiring

The ATtiny85 wired to the Uno as ISP (or to a USBASP), as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 6 (`PB1`) | the 74HC595's DS (serial data, pin 14) |
| pin 7 (`PB2`) | its SHCP (shift clock, pin 11) |
| pin 5 (`PB0`) | its STCP (latch, pin 12) |
| pin 8 (`VCC`) | its VCC (pin 16) and MR (pin 10) |
| pin 4 (`GND`) | its GND (pin 8) and OE (pin 13), and the display's common pin (COM) |

The 74HC595's outputs Q0 to Q6 (pins 15, 1 to 6) drive a common-cathode display's segments A to G, and Q7 (pin 7) its decimal point, each through a 220 ohm resistor. PB0 to PB2 are also the ISP's lines: the 74HC595's inputs do not load them, so the chip can be flashed with it wired (its outputs flicker meanwhile).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85SpiShiftRegister.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85SpiShiftRegister.dll -t attiny85 --port COM5
```

It takes **4.7 KB** of the ATtiny85's 8 KB of flash and **25 bytes** of its 512 bytes of RAM (`build` says `flash 4.7 KB of 8 KB (58.4%), RAM 25 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says; through a USBASP, `--programmer usbasp` in place of `--port COM5`.

## On the chip

The digit counts 0, 1, 2, ... 9 and starts again, a number every half second.

## In the simulator

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated 74HC595, its latch on PB0:

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85SpiShiftRegister.hex --ms 1600 --spi 0=74hc595@PB0
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85SpiShiftRegister.hex --chip attiny85 --ms 1600 --spi 0=74hc595@PB0
```

It prints `SPI0 mode 0, 222222 Hz` (the fastest at or below the 250 kHz asked for), then the 74HC595's outputs at each latch: Q0 to Q5 high for 0 at once, Q0, Q3, Q4 and Q5 low for 1 at 500 ms (`SPI0 74HC595 Q0 low`), and so on to 3 at 1500 ms.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.

## On the Digispark

**Not yet tried on a real board.** The same wiring on the Digispark's P1 (DS), P2 (SHCP) and P0 (STCP), its 5V and GND; P1 is also the board's LED, which flickers with the data. Build and flash it for `digispark`:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85SpiShiftRegister.dll -t digispark
chipsharp flash bin\Release\net10.0\Attiny85SpiShiftRegister.dll -t digispark
```

It takes **4.8 KB** of the Digispark's 5.9 KB of flash and **26 bytes** of its 512 bytes of RAM (`build` says `flash 4.8 KB of 5.9 KB (82.6%), RAM 26 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it with ChipSharp's own client of the micronucleus bootloader: **unplug the Digispark, run `flash`, then plug it in** (within 60 s), as `examples/digispark-blink` says. In the simulator, at the Digispark's 16.5 MHz, with `--console none`: P0 is the Digispark's console pin, which the simulator would otherwise read as text, and here it is the latch:

```
chipsim attiny85 chipsharp-output\digispark\Attiny85SpiShiftRegister.hex --board digispark --console none --ms 1600 --spi 0=74hc595@PB0
```

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85SpiShiftRegister.hex --chip attiny85 --board digispark --console none --ms 1600 --spi 0=74hc595@PB0
```

Both print `SPI0 mode 0, 242647 Hz` and the same outputs at each latch as the chip's run.
