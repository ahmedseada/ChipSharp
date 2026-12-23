# atmega328p-blink

Blinks an LED on an ATmega328P on its own, on a breadboard: half a second on, half a second off, with a delay loop.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

This is the Arduino Uno's chip without the Uno: an ATmega328P-PU in its DIP-28, with no bootloader, flashed through ISP by a **USBASP** or an **Arduino Uno running ArduinoISP**. It has two targets, one for each clock: `atmega328p-bare`, 8 MHz from the chip's own oscillator, with the chip as it comes (no fuse changed), and `atmega328p-bare-16mhz`, 16 MHz from a crystal, once `chipsharp fuses` has written its fuses (below). The pins are the Uno's numbers, so this is `examples/uno-blink`'s program, the LED's pin named: D13 is PB5, the DIP-28's pin 19 (`docs/targets/atmega328p.md`).

## Wiring

The chip's pins (DIP-28, the notch at the top, pin 1 at its dot, 1 to 14 down the left, 15 to 28 up the right): 1 RESET, 7 VCC, 8 GND, 9 and 10 XTAL1 and XTAL2, 19 PB5 (D13, SCK), 20 AVCC, 22 GND. The chip on the breadboard:

| ATmega328P | To |
|---|---|
| pin 7 (`VCC`) and pin 20 (`AVCC`) | 5 V, each with a 100 nF capacitor to the GND beside it (8 and 22), close to the chip. AVCC must be wired even without the ADC: it feeds port C |
| pin 8 (`GND`) and pin 22 (`GND`) | GND |
| pin 1 (`RESET`) | a 10 kOhm resistor to 5 V; a push button from pin 1 to GND restarts the program |
| pin 19 (`D13`) | a 1 kOhm resistor, then the LED's anode (long leg); its cathode to GND |

Pin 19 is also the ISP's SCK: the LED flickers while the chip is written, as the Uno's LED "L" does, and does no harm. The 5 V comes from the programmer (the USBASP with its supply jumper on 5 V, or the Uno's 5V pin) or from a USB-UART adapter's 5V pin: one of them, not two.

**Through a USBASP** (ChipSharp's own USBASP client, no port), its 10-pin header (take GND from pin 10 or 8):

| USBASP 10-pin header | ATmega328P (DIP-28) |
|---|---|
| 1, MOSI | pin 17 (PB3, D11) |
| 5, RST | pin 1 (RESET) |
| 7, SCK | pin 19 (PB5, D13) |
| 9, MISO | pin 18 (PB4, D12) |
| 10, GND | pin 8 (and 22) |
| 2, VCC | pins 7 and 20, when the USBASP powers the chip (its supply jumper on, 5 V) |

On Windows the USBASP needs WinUSB once, with [Zadig](https://zadig.akeo.ie) (Options > List All Devices, "USBasp", USB 16c0:05dc, WinUSB, Install Driver); `chipsharp setup -t atmega328p-bare --check` names it.

**Or through an Arduino Uno as ISP** (`--port` with the Uno's port): upload Arduino's ArduinoISP sketch to the Uno once (File > Examples > 11.ArduinoISP > ArduinoISP, with nothing on its RESET), then put a **10 uF capacitor** from the Uno's RESET to GND (the minus leg to GND), so that opening its port does not reset it, and wire:

| Uno | ATmega328P (DIP-28) |
|---|---|
| `D10` | pin 1 (RESET) |
| `D11` | pin 17 (MOSI, PB3) |
| `D12` | pin 18 (MISO, PB4) |
| `D13` | pin 19 (SCK, PB5) |
| `5V` | pins 7 and 20 |
| `GND` | pins 8 and 22 |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, for the chip at 8 MHz as it comes:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare
chipsharp flash bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare --programmer usbasp
```

or, through the Uno as ISP on COM5 (the Arduino IDE shows its port under Tools > Port):

```
chipsharp flash bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare --port COM5
```

It takes **1.2 KB** of the chip's 32 KB of flash and **17 bytes** of its 2 KB of RAM (`build` says `flash 1.2 KB of 32 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)`): no bootloader, so the program has all 32 KB.

`flash` builds the program, then writes it through ISP with ChipSharp's own flashers: `--programmer usbasp` with its USBASP client (the flasher `usbasp`, its ISP clock slow enough for a new chip at 1 MHz), `--port` with its STK500 client (avr-serial, docs/tools/avr-serial.md) at 19200 baud to ArduinoISP. Either checks the chip's signature, erases it (through ISP the flash is erased first), writes the pages and reads them back; it never writes a fuse. When the programmer does not reach the chip, the message gives the wiring for the programmer used. `--flasher avrdude` runs avrdude instead (`avrdude -c usbasp -p atmega328p -B 10 -U flash:w:Atmega328pBlink.hex:i`, or `avrdude -c stk500v1 -p atmega328p -P COM5 -b 19200 -U flash:w:Atmega328pBlink.hex:i`), when avrdude is installed (`chipsharp setup -t atmega328p-bare --with-fallback`).

## On the chip

The LED lights at once, then goes off and on every half second. A new chip's clock is its oscillator's 8 MHz divided by 8 (its CKDIV8 fuse); the program sets the divider to 1 as it starts, so it runs at 8 MHz with the fuses as they came. The oscillator is the chip's own, factory-calibrated within 10% (usually far closer at 5 V and room temperature), so the half seconds are that close.

## In the simulator

Without a chip, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), at 8 MHz:

```
chipsim atmega328p chipsharp-output\atmega328p-bare\Atmega328pBlink.hex --clock 8000000 --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\atmega328p-bare\Atmega328pBlink.hex --clock 8000000 --ms 1600
```

It prints `D13 low` and `D13 high` as the program starts, then a change every 500 ms (`D13 low` at 500.073 ms, `high` at 1000.101 ms). The simulator starts the chip at the clock it is given: not the oscillator's own error, nor the fuses.

## Wokwi

Wokwi has no ATmega328P on its own (the 16 MHz board's `.hex` runs on Wokwi's Arduino Uno, `wokwi-arduino-uno`, as the Uno's does, and Wokwi has no chip at 8 MHz), so there is no `diagram.json` here.

## On the 16 MHz board

The same chip with a 16 MHz crystal between pins 9 and 10 (XTAL1, XTAL2) and a 22 pF capacitor from each of them to GND; the rest of the wiring as above. It runs at 16 MHz, as the Uno does, once its fuses pick the crystal. Build and flash it for `atmega328p-bare-16mhz`:

```
chipsharp build bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare-16mhz
chipsharp flash bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare-16mhz --programmer usbasp
```

(or `--port COM5` through the Uno as ISP). It takes `flash 1.2 KB of 32 KB (3.6%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)`.

**The fuses, once (optional until you want 16 MHz).** With the crystal and its two capacitors already on the breadboard, `chipsharp fuses` writes the fuses the board file states (the crystal, CKDIV8 off; `docs/targets/atmega328p.md`, "The fuses"):

```
chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp
```

(or `--port COM5` through the Uno as ISP). It reads the chip's fuses first, says by name what will change and asks before it writes (`--yes` for a script), then reads them back. `chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp --read` only says what the fuses are. From then on the chip runs, and answers ISP, only with the crystal in place; `chipsharp fuses -t atmega328p-bare` (with the crystal still in place) puts the factory's back. A program built for `atmega328p-bare` on a chip with the crystal's fuses runs twice as fast; one built for `atmega328p-bare-16mhz` on a chip without them runs at half speed. `chipsharp fuses` never writes SPIEN off, RSTDISBL on or DWEN on, which take ISP away, whatever a board file asks.

In the simulator the 16 MHz board is the default clock:

```
chipsim atmega328p chipsharp-output\atmega328p-bare-16mhz\Atmega328pBlink.hex --ms 1600
```

It prints the same changes, at 500.036 ms, 1000.051 ms and 1500.066 ms.
