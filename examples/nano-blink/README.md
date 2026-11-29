# nano-blink

Blinks the Arduino Nano's LED "L" (D13): half a second on, half a second off, with a delay loop.

It is `examples/uno-blink`'s program, line for line: the Nano numbers its pins D0 to D13 and A0 to A5 as the Uno does, so `Pin.Output(13)` is D13 on both.

## Wiring

Nothing: the LED "L" is on the board. To see a LED of your own blink with it:

| Nano | To |
|---|---|
| `D13` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoBlink.dll -t nano
chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` builds the program, then uploads `NanoBlink.hex` through the Nano's USB port with avrdude, as the Arduino IDE does: to optiboot at 115200 baud (`avrdude -c arduino -p atmega328p -P COM7 -b 115200 -D -U flash:w:...:i`). Without `--port` it takes the one serial port with the Nano's USB serial chip: an FT232RL on Arduino's own Nano, a CH340G on most clones (on Windows a CH340G needs WCH's driver). A Nano whose upload fails at 115200 baud (`did not answer as its bootloader should`) likely has the old bootloader, as many clones do; flash it at 57600 baud with

```
chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano-old-bootloader
```

The program is the same for both: only avrdude's speed differs.
