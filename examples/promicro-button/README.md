# promicro-button

A push button toggles the Pro Micro's RX LED: each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns D2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: D2 is the chip's INT1 (PD1), which catches every falling edge.

**Not yet tried on a real board.** It is built and checked on the PC only; the board arrives later.

It is `examples/nano-button`'s program with the Pro Micro's LED: the RX LED on PB0 (pin 17), lit while the pin is low, so it lights as the program starts and each press toggles it.

## Wiring

| Pro Micro | To |
|---|---|
| `D2` | one side of the push button |
| `GND` | the button's other side |

The usual Arduino wiring (`INPUT_PULLUP`): D2 reads high until the button takes it to GND. The ATmega32U4's pins have no pull-down, so a button to VCC would need a resistor to GND instead. A real button bounces, so one press may toggle the LED more than once. The pins with an interrupt of their own are D0, D1, D2, D3 and D7 (INT2, INT3, INT1, INT0, INT6); D8, D9, D10, D14, D15 and D16 can be watched too, through port B's pin change interrupt; D4, D5, D6 and A0-A3 cannot.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroButton.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroButton.dll -t promicro
```

It takes **3.6 KB** of the Pro Micro's 28 KB of flash and **41 bytes** of its 2.5 KB of RAM (`build` says `flash 3.6 KB of 28 KB (13.0%), RAM 41 bytes of 2.5 KB (stack 512 bytes reserved)`). `flash` resets the board into its bootloader through its USB console (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial) on the port the bootloader comes up as, as `examples/promicro-blink` says. When no port answers (the first upload), touch RST to GND twice within a second, and `flash` takes the bootloader's port as it appears.

## Simulate

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 0.2 s and at 0.5 s, 100 ms each:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroButton.hex --chip atmega32u4 --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms
```

It prints `D17 low` (the LED lit) and `D2 input pull-up` as the program starts, then `D17 high` right after the first press and `D17 low` after the second.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
