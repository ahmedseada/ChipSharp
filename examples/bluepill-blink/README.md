# bluepill-blink

Blinks the Blue Pill's own LED, on PC13: half a second on, half a second off, with a delay loop. The LED is wired from 3.3 V through a resistor to the pin, so it is lit while PC13 is low; toggling it does not care.

## Wiring

Nothing: the LED is the board's (marked `PC13`, next to the power LED).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillBlink.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillBlink.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillBlink.elf` and says what it takes: **2.4 KB** of the 64 KB of flash and **60 bytes** of the 20 KB of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): PC13 goes low as the program starts, then changes every 500 ms (500.0 ms of virtual time apart).

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
