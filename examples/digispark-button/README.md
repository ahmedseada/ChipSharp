# digispark-button

A push button toggles the Digispark's LED: each press turns it on or off, through the pin event, while `Main` does nothing at all. `Pin.Input(2, Pull.Up)` turns P2's own pull-up on, so the button needs no resistor, and `Pin.WatchFalling(2)` runs the `[Interrupt(Event.Pin)]` method at each press: P2 (PB2) is the chip's INT0, which catches every falling edge.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

It is `examples/attiny85-button` with the Digispark's LED: that one lights PB4, which on the Digispark is the USB's D+. The LED here is on P1 (PB1) on the Model A, the common one, lit while the pin is high; on the Model B it is on P0: change `Led` to 0.

## Wiring

| Digispark | To |
|---|---|
| `P2` | one side of the push button |
| `GND` | the button's other side |
| the micro-USB plug | the PC, which powers the board and flashes it |

The usual Arduino wiring (`INPUT_PULLUP`): P2 reads high until the button takes it to GND. The ATtiny85's pins have no pull-down. P2 is free of the USB (P3, P4) and of the LED (P1).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\DigisparkButton.dll -t digispark
chipsharp flash bin\Release\net10.0\DigisparkButton.dll -t digispark
```

It takes **1.1 KB** of the Digispark's 5.9 KB of flash and **24 bytes** of its 512 bytes of RAM (`build` says `flash 1.1 KB of 5.9 KB (19.2%), RAM 24 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it with ChipSharp's own client of the micronucleus bootloader: **unplug the Digispark, run `flash`, then plug it in** (within 60 s), as `examples/digispark-blink` says, which also names the WinUSB driver the bootloader needs once on Windows (`--flasher micronucleus` runs micronucleus's own tool instead).

## On the board

After the plug-in, micronucleus waits some 6 s, then the program starts with the LED off. Each press of the button turns it on, or off. A real button bounces, so one press may toggle the LED more than once.

## In the simulator

Without a board, in the ATtiny85's model in ChipSharp's simulator at the Digispark's 16.5 MHz (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 0.2 s and at 0.5 s, 100 ms each:

```
chipsim attiny85 chipsharp-output\digispark\DigisparkButton.hex --board digispark --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkButton.hex --chip attiny85 --board digispark --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms
```

It prints `PB1 low` and `PB2 input pull-up` as the program starts (P1 is PB1, P2 is PB2), then `PB1 high` 6 microseconds after the first press and `PB1 low` after the second.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
