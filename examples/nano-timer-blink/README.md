# nano-timer-blink

Blinks the Arduino Nano's LED "L" (D13) from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` has Timer1's compare B run the `[Interrupt(Event.Timer)]` method every 500 ms, to the microsecond.

It is `examples/uno-timer-blink`'s program, line for line: the Nano's chip, clock and timers are the Uno's.

## Wiring

Nothing: the LED "L" is on the board. To see a LED of your own blink with it:

| Nano | To |
|---|---|
| `D13` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoTimerBlink.dll -t nano
chipsharp flash bin\Release\net10.0\NanoTimerBlink.dll -t nano
```

It takes **1.6 KB** of the Nano's 30 KB of flash and **26 bytes** of its 2 KB of RAM (`build` says `flash 1.6 KB of 30 KB (5.2%), RAM 26 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoTimerBlink.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoTimerBlink.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\nano\NanoTimerBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoTimerBlink.hex --ms 1600
```

It prints `D13 low` as the program starts, then `D13 high` at 500 ms, `low` at 1000 ms and `high` at 1500 ms, each within a microsecond of it.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is `examples/nano-blink`'s circuit: an LED from D13 to the GND beside it, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoTimerBlink.hex`.
