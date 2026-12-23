# uno-button

A push button toggles the Arduino Uno's LED "L" (D13): each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns D2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: D2 is the chip's INT0, which catches every falling edge.

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

| Uno | To |
|---|---|
| `D2` | one side of the push button |
| `GND` | the button's other side |

The usual Arduino wiring (`INPUT_PULLUP`): D2 reads high until the button takes it to GND. The ATmega328P's pins have no pull-down, so a button to 5V would need a resistor to GND instead.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoButton.dll -t uno
chipsharp flash bin\Release\net10.0\UnoButton.dll -t uno
```

It takes **1.6 KB** of the Uno's 31.5 KB of flash and **26 bytes** of its 2 KB of RAM (`build` says `flash 1.6 KB of 31.5 KB (5.1%), RAM 26 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoButton.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead.

## On the board

The LED "L" is off at first. Each press of the button turns it on, or off. A real button bounces, so one press may toggle the LED more than once.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 0.2 s and at 0.5 s, 100 ms each:

```
chipsim atmega328p chipsharp-output\uno\UnoButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

It prints `D13 low` and `D2 input pull-up` as the program starts, then `D13 high` 10 microseconds after the first press and `D13 low` after the second.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the circuit: a `wokwi-pushbutton` (`"bounce": "0"`, so one press is one edge) between D2 and the GND beside D13, wired directly. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoButton.hex`.
