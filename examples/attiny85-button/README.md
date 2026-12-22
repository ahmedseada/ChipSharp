# attiny85-button

A push button toggles an LED on an ATtiny85: each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns PB2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: PB2 is the chip's INT0, which catches every falling edge.

**Not yet tried on a real chip.** It is built and checked on the PC only; the chips arrive later.

## Wiring

The ATtiny85 wired to the Uno as ISP, as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 7 (`PB2`) | one side of the push button |
| pin 4 (`GND`) | the button's other side |
| pin 3 (`PB4`) | a 330 ohm resistor, then the LED's anode; its cathode to GND |

The usual Arduino wiring (`INPUT_PULLUP`): PB2 reads high until the button takes it to GND. The ATtiny85's pins have no pull-down. A real button bounces, so one press may toggle the LED more than once. PB2 is also the ISP's SCK: leave the button up while the chip is flashed. Every pin of PB0-PB4 can be watched: PB2 through INT0, the others through the pin change interrupt.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Button.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85Button.dll -t attiny85 --port COM5
```

It takes **1.1 KB** of the ATtiny85's 8 KB of flash and **23 bytes** of its 512 bytes of RAM (`build` says `flash 1.1 KB of 8 KB (13.3%), RAM 23 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says.

## Simulate

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85Button.hex --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Button.hex --chip attiny85 --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms
```

The button is pressed at 0.2 s and at 0.5 s, 100 ms each. It prints `PB4 low` and `PB2 input pull-up` as the program starts, then `PB4 high` right after the first press and `PB4 low` after the second.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
