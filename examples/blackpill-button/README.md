# blackpill-button

The board's KEY button toggles the Black Pill's LED: each press turns it on or off through the pin event (`[Interrupt(Event.Pin)]`, EXTI line 0), while `Main` does nothing at all.

## Wiring

Nothing: the KEY button (PA0, through a resistor to GND) and the blue LED (PC13) are the board's. `Pin.Input` with `Pull.Up` turns the pin's pull-up on, so PA0 is high until the button is pressed. A real button bounces, so one press may toggle the LED more than once.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillButton.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillButton.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillButton.elf` and says what it takes: **4.4 KB** of flash and **56 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): PA0 is an input with its pull-up, and each time the test takes it low, the LED changes within a few microseconds: the pin event, through EXTI line 0.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
