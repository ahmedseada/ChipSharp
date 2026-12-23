# uno-pwm-fade

Fades an LED on the Arduino Uno's D9 up and down, forever: a PWM output at 1 kHz whose pulse grows from 0 to the whole period in a second, then shrinks back in another. `Pwm.Output(9, 1000)` makes D9 a PWM output, a period of 1000 us, and `Pwm.PulseMicroseconds` sets how long it is high in each period, 20 us more (or less) every 20 ms; the chip switches the pin itself, and the eye sees the pulse's share of each period as the LED's brightness. D9 is Timer1's, which makes any frequency from 1 Hz to 10 kHz, its edges to the half microsecond. It is `examples/stm8-pwm-fade`'s fade with the Uno's pin.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Uno | To |
|---|---|
| `D9` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoPwmFade.dll -t uno
chipsharp flash bin\Release\net10.0\UnoPwmFade.dll -t uno
```

It takes **6.9 KB** of the Uno's 31.5 KB of flash and **48 bytes** of its 2 KB of RAM (`build` says `flash 6.9 KB of 31.5 KB (21.8%), RAM 48 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoPwmFade.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead.

## On the board

The LED glows up from dim to bright in a second, then back down in another, over and over, with no flicker (1000 periods a second are too fast to see). At the bottom it is out for one step (a pulse of 0) and at the top fully on for one (the whole period).

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\uno\UnoPwmFade.hex --ms 2100
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoPwmFade.hex --ms 2100
```

It prints D9's pulse as measured, each time a period differs from the one before: from `D9 PWM 1000.00 Hz, duty 2.00% (20.00 us high)` at 21 ms up through `duty 50.00% (500.00 us high)` at about half a second to 980 us, `D9 PWM steady high` at the top (1006 ms), then down again, `D9 PWM steady low` at the bottom (2009 ms), and up again. Every pulse comes out as asked, the shortest (20 us) and the longest (980 us, a gap of 20) too: each edge's interrupt sets Timer1's compare to the next edge from the edge's own count (`docs/targets/uno.md` says a pulse or gap below 20 us is not made).

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the circuit: an LED above the Uno, its anode on D9 and its cathode on the GND beside D13, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi**. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoPwmFade.hex`.
