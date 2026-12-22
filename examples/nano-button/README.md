# nano-button

A push button toggles the Arduino Nano's LED "L" (D13): each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns D2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: D2 is the chip's INT0, which catches every falling edge.

It is `examples/uno-button`'s program, line for line.

## Wiring

| Nano | To |
|---|---|
| `D2` | one side of the push button |
| `GND` | the button's other side |

The usual Arduino wiring (`INPUT_PULLUP`): D2 reads high until the button takes it to GND. The ATmega328P's pins have no pull-down, so a button to 5V would need a resistor to GND instead. A real button bounces, so one press may toggle the LED more than once.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoButton.dll -t nano
chipsharp flash bin\Release\net10.0\NanoButton.dll -t nano
```

It takes **1.6 KB** of the Nano's 30 KB of flash and **26 bytes** of its 2 KB of RAM (`build` says `flash 1.6 KB of 30 KB (5.3%), RAM 26 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoButton.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoButton.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 0.2 s and at 0.5 s, 100 ms each:

```
chipsim atmega328p chipsharp-output\nano\NanoButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

It prints `D2 input pull-up` as the program starts, then `D13 high` 10 microseconds after the first press and `D13 low` after the second.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit: a `wokwi-pushbutton` (`"bounce": "0"`, so one press is one edge) between D2 and the GND beside it, wired directly. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:2`, `nano:GND.2`, `btn:1.l`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoButton.hex`.
