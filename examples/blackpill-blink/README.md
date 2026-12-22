# blackpill-blink

Blinks the Black Pill's own LED, the blue one on PC13: half a second on, half a second off, with a delay loop. The LED is wired from 3.3 V through a resistor to the pin, so it is lit while PC13 is low; toggling it does not care.

## Wiring

Nothing: the LED is the board's (the blue one, `C13`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillBlink.elf` and says what it takes: **2.8 KB** of the 512 KB of flash and **56 bytes** of the 128 KB of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): PC13 goes low as the program starts, then changes every 500 ms (500.0 ms of virtual time apart).

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
