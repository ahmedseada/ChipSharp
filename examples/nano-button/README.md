# nano-button

A push button toggles the Arduino Nano's LED "L" (D13): each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns D2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: D2 is the chip's INT0, which catches every falling edge.

It is `examples/uno-button`'s program, line for line.

## Wiring

| Nano | To |
|---|---|
| `D2` | one side of the push button |
| `GND` | the button's other side |

The usual Arduino wiring (`INPUT_PULLUP`): D2 reads high until the button takes it to GND. The ATmega328P's pins have no pull-down, so a button to 5V would need a resistor to GND instead. A real button bounces, so one press may toggle the LED more than once.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoButton.dll -t nano
chipsharp flash bin\Release\net10.0\NanoButton.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` uploads `NanoButton.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoButton.dll -t nano-old-bootloader
```
