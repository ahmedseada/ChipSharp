# nano-servo

A servo follows a potentiometer: turn the knob, and the servo's arm turns with it, from 0 to 180 degrees. The Nano reads the knob on A0, 0 to 1023 for 0 to 5 V (`Adc.Read`), and makes the servo's pulses on D9 (`Pwm.Output(9, 50)`, then `Pwm.PulseMicroseconds` of 1000 to 2000 us): D9 is Timer1's, whose edges come to the half microsecond, the pin for a servo. Each change of 5 degrees or more goes to the console:

```
knob 0, servo at 0 degrees
knob 512, servo at 90 degrees
```

It is `examples/uno-servo`'s program, line for line.

## Wiring

| Nano | To |
|---|---|
| `D9` | the servo's signal (orange) |
| `A0` | the potentiometer's wiper (its middle pin) |
| `5V` | the servo's + (red) and one end of the potentiometer |
| `GND` | the servo's - (brown) and the potentiometer's other end |
| the board's USB port | the PC, for the console lines (USART0, **115200 baud**) |

A real servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the Nano's GND too.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoServo.dll -t nano
chipsharp flash bin\Release\net10.0\NanoServo.dll -t nano
```

It takes **10.1 KB** of the Nano's 30 KB of flash and **98 bytes** of its 2 KB of RAM (`build` says `flash 10.1 KB of 30 KB (33.7%), RAM 98 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoServo.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoServo.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knob at 0 V, at 2.5 V from 0.4 s and at 5 V from 0.8 s:

```
chipsim atmega328p chipsharp-output\nano\NanoServo.hex --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoServo.hex --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

It prints the three console lines (`knob 0`, `knob 512`, `knob 1023`: 0, 90 and 180 degrees) and the pulses as measured on D9, `D9 PWM 50.00 Hz, duty 5.00% (1000.00 us high)`, then 1500 and 2000 us, each time a period differs from the one before.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit, wired directly: a `wokwi-servo` on D9, 5V and GND to the right of the Nano, a `wokwi-potentiometer` on A0, 5V and GND below it. Wires cross in two places: the knob's 5V crosses A0's wire, and the knob's GND the servo's 5V. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:9`, `nano:A0`, `servo:PWM`, `knob:SIG`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoServo.hex`; turn the knob, and the console (the serial monitor under the circuit) says where the servo is.
