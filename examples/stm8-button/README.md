# stm8-button

A push button toggles the LED of the blue STM8S103F3P6 board: each press turns it on or off, through a pin interrupt,
while `Main` does nothing at all.

`Pin.Input(28, Pull.Up)` turns PD4's pull-up on, so the pin is high until the button takes it to GND and the button
needs no resistor; `Pin.WatchFalling(28)` starts the pin event, which runs the `[Interrupt(Event.Pin)]` method on each
press. A real button bounces, so one press may toggle the LED more than once. The STM8 has no pull-down, so the button
goes to GND, as the traffic light's does (`stm8-traffic-light`, the same pin). The Pico's, the Uno's and the
CH32V003's button examples are the same calls with their own pins.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| Board | To |
|---|---|
| PD4 (D4 on the board) | one leg of a push button |
| GND | the button's other leg |
| The SWIM header | an ST-LINK V2, to flash it (see `stm8-blink`) |

The LED is the board's own, on PB5 (pin 13 by ChipSharp's numbers, port * 8 + bit), lit while PB5 is low.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Stm8Button.dll -t stm8s103-board
chipsharp flash bin\Release\net10.0\Stm8Button.dll -t stm8s103-board
```

It takes **2.1 KB** of the 8 KB of flash and **29 bytes** of the 1 KB of RAM (`build` says `flash 2.1 KB of 8 KB
(25.7%), RAM 29 bytes of 1 KB (stack 256 bytes reserved)`). `flash` writes it through an ST-LINK V2 with ChipSharp's
own client (`stlink-swim`), as `stm8-blink`'s README says.

## On the board

The LED lights as the program starts. Each press of the button puts it out or lights it again; letting the button go
does nothing.

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`. The button pressed at 200 ms and let go at
400 ms:

```
chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8Button.hex --ms 1600 --input PD4=low@200ms --input PD4=high@400ms
```

It prints `PB5 low` (lit) and `PD4 input pull-up` at once, then `PB5 input` (let go: dark) when PD4 goes low at
200 ms; the release does nothing, and the next press (`--input PD4=low@600ms`) lights the LED again (`PB5 low`).
