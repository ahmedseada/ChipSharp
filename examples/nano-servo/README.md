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

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoServo.dll -t nano
chipsharp flash bin\Release\net10.0\NanoServo.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` uploads `NanoServo.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoServo.dll -t nano-old-bootloader
```
