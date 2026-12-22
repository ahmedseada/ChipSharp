# bluepill-button

A button toggles the Blue Pill's LED: each press turns it on or off through the pin event (`[Interrupt(Event.Pin)]`, EXTI line 12), while `Main` does nothing at all.

## Wiring

| Board | To |
|---|---|
| `B12` (PB12) | one leg of a push button |
| `G` | its other leg |

The button needs no resistor: `Pin.Input` with `Pull.Up` turns the pin's pull-up on. A real button bounces, so one press may toggle the LED more than once.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillButton.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillButton.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillButton.elf` and says what it takes: **4.0 KB** of flash and **52 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): each time the test takes PB12 low, the LED changes within a few microseconds: the pin event, through EXTI line 12.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
