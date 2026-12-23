# uno-servo

A servo follows a potentiometer: turn the knob, and the servo's arm turns with it, from 0 to 180 degrees. The Uno reads the knob on A0, 0 to 1023 for 0 to 5 V (`Adc.Read`), and makes the servo's pulses on D9 (`Pwm.Output(9, 50)`, then `Pwm.PulseMicroseconds` of 1000 to 2000 us): D9 is Timer1's, whose edges come to the half microsecond, the Uno's pin for a servo. Each change of 5 degrees or more goes to the console:

```
knob 0, servo at 0 degrees
knob 512, servo at 90 degrees
```

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

| Uno | To |
|---|---|
| `D9` | the servo's signal (orange) |
| `A0` | the potentiometer's wiper (its middle pin) |
| `5V` | the servo's + (red) and one end of the potentiometer |
| `GND` | the servo's - (brown) and the potentiometer's other end |
| the board's USB port | the PC, for the console lines (USART0, **115200 baud**) |

A real servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the Uno's GND too.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoServo.dll -t uno
chipsharp flash bin\Release\net10.0\UnoServo.dll -t uno
```

It takes **10.1 KB** of the Uno's 31.5 KB of flash and **98 bytes** of its 2 KB of RAM (`build` says `flash 10.1 KB of 31.5 KB (32.0%), RAM 98 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoServo.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead.

## On the board

The servo turns as the knob does: one end of the knob is 0 degrees, the middle 90, the other end 180. The serial monitor, at 115200 baud, shows a line for each change of 5 degrees.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knob at 0 V, at 2.5 V from 0.4 s and at 5 V from 0.8 s:

```
chipsim atmega328p chipsharp-output\uno\UnoServo.hex --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoServo.hex --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

It prints the three console lines (`knob 0`, `knob 512`, `knob 1023`: 0, 90 and 180 degrees) and the pulses as measured on D9, `D9 PWM 50.00 Hz, duty 5.00% (1000.00 us high)`, then 1500 and 2000 us, each time a period differs from the one before.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the circuit, wired directly: a `wokwi-servo` below the Uno on D9, 5V and GND, and a `wokwi-potentiometer` to its right on A0, 5V and GND. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoServo.hex`; turn the knob, and the serial monitor under the circuit says where the servo is.
