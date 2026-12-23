# uno-timer-blink

Blinks the Arduino Uno's LED "L" (D13) from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` has Timer1's compare B run the `[Interrupt(Event.Timer)]` method every 500 ms, to the microsecond.

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

Nothing: the LED "L" is on the board. To see an LED of your own blink with it:

| Uno | To |
|---|---|
| `D13` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoTimerBlink.dll -t uno
chipsharp flash bin\Release\net10.0\UnoTimerBlink.dll -t uno
```

It takes **1.6 KB** of the Uno's 31.5 KB of flash and **26 bytes** of its 2 KB of RAM (`build` says `flash 1.6 KB of 31.5 KB (5.0%), RAM 26 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoTimerBlink.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead.

## On the board

The LED "L" stays off for half a second, then goes on and off every half second.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\uno\UnoTimerBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoTimerBlink.hex --ms 1600
```

It prints `D13 low` as the program starts, then `D13 high` at 500 ms, `low` at 1000 ms and `high` at 1500 ms, each within a microsecond of it.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is `examples/uno-blink`'s circuit: an LED plugged into D13 and the GND beside it. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoTimerBlink.hex`.
