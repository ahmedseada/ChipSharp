# nano-timer-blink

Blinks the Arduino Nano's LED "L" (D13) from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` has Timer1's compare B run the `[Interrupt(Event.Timer)]` method every 500 ms, to the microsecond.

It is `examples/uno-timer-blink`'s program, line for line: the Nano's chip, clock and timers are the Uno's.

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
chipsharp build bin\Release\net10.0\NanoTimerBlink.dll -t nano
chipsharp flash bin\Release\net10.0\NanoTimerBlink.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` uploads `NanoTimerBlink.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoTimerBlink.dll -t nano-old-bootloader
```
