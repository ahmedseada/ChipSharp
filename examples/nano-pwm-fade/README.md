# nano-pwm-fade

Fades an LED on the Arduino Nano's D9 up and down, forever: a PWM output at 1 kHz whose pulse grows from 0 to the whole period in a second, then shrinks back in another. `Pwm.Output(9, 1000)` makes D9 a PWM output, a period of 1000 us, and `Pwm.PulseMicroseconds` sets how long it is high in each period, 20 us more (or less) every 20 ms; the chip switches the pin itself, and the eye sees the pulse's share of each period as the LED's brightness. D9 is Timer1's, which makes any frequency from 1 Hz to 10 kHz, its edges to the half microsecond.

It is `examples/uno-pwm-fade`'s program, line for line.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Nano | To |
|---|---|
| `D9` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoPwmFade.dll -t nano
chipsharp flash bin\Release\net10.0\NanoPwmFade.dll -t nano
```

It takes **6.6 KB** of the Nano's 30 KB of flash and **48 bytes** of its 2 KB of RAM (`build` says `flash 6.6 KB of 30 KB (22.0%), RAM 48 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoPwmFade.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoPwmFade.dll -t nano-old-bootloader
```

## On the board

The LED glows up from dim to bright in a second, then back down in another, over and over, with no flicker (1000 periods a second are too fast to see). At the bottom it is out for one step (a pulse of 0) and at the top fully on for one (the whole period).

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\nano\NanoPwmFade.hex --ms 2100
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoPwmFade.hex --ms 2100
```

It prints D9's pulse as measured, each time a period differs from the one before: from `D9 PWM 1000.00 Hz, duty 4.96% (49.63 us high)` at 21 ms up through `duty 50.00% (500.00 us high)` at about half a second to some 955 us, `D9 PWM steady high` at the top (1006 ms), then down again, `D9 PWM steady low` at the bottom (2009 ms), and up again. The pulses of 20 and 40 us come out at about 50 us, and those of 960 and 980 us at about 950, as on the Uno (`examples/uno-pwm-fade`).

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): an LED above the Nano, its anode straight down onto D9 and its cathode on the GND beside D2, a wire that crosses the anode's. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:9`, `nano:GND.2`, `led:A`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoPwmFade.hex`.
