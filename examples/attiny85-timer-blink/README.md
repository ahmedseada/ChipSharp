# attiny85-timer-blink

Blinks an LED on an ATtiny85's PB1 from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` has Timer0's compare A run the `[Interrupt(Event.Timer)]` method every 500 ms.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

PB1 is the Digispark's LED (P1, on its Model A), so the same program builds for both targets: `attiny85`, the chip on its own on a breadboard at 8 MHz with an LED of your own, and `digispark` at 16.5 MHz (below, "On the Digispark").

## Wiring

The ATtiny85 wired to the Uno as ISP (or to a USBASP), as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 6 (`PB1`) | a 330 ohm resistor, then the LED's anode (long leg); its cathode to GND |

PB1 is also the ISP's MISO: the LED flickers while the chip is written, and the Uno as ISP (or the USBASP) still reads the chip through it.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85TimerBlink.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85TimerBlink.dll -t attiny85 --port COM5
```

It takes **1.6 KB** of the ATtiny85's 8 KB of flash and **30 bytes** of its 512 bytes of RAM (`build` says `flash 1.6 KB of 8 KB (19.5%), RAM 30 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says; through a USBASP, `--programmer usbasp` in place of `--port COM5`.

## On the chip

The LED stays off for half a second, then goes on and off every half second.

## In the simulator

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85TimerBlink.hex --ms 1600
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85TimerBlink.hex --chip attiny85 --ms 1600
```

It prints `PB1 low` as the program starts, then `PB1 high` at 500 ms, `low` at 1000 ms and `high` at 1500 ms.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.

## On the Digispark

**Not yet tried on a real board.** The Digispark's own LED on P1 blinks; nothing to wire. Build and flash it for `digispark`:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85TimerBlink.dll -t digispark
chipsharp flash bin\Release\net10.0\Attiny85TimerBlink.dll -t digispark
```

It takes **1.8 KB** of the Digispark's 5.9 KB of flash and **30 bytes** of its 512 bytes of RAM (`build` says `flash 1.8 KB of 5.9 KB (31.3%), RAM 30 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it with ChipSharp's own client of the micronucleus bootloader: **unplug the Digispark, run `flash`, then plug it in** (within 60 s), as `examples/digispark-blink` says, which also names the WinUSB driver the bootloader needs once on Windows. In the simulator, at the Digispark's 16.5 MHz:

```
chipsim attiny85 chipsharp-output\digispark\Attiny85TimerBlink.hex --board digispark --ms 1600
```

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85TimerBlink.hex --chip attiny85 --board digispark --ms 1600
```

Both print `PB1 low` as the program starts, then a change at 500, 1000 and 1500 ms.
