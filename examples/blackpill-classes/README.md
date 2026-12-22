# blackpill-classes

The traffic light again, written to show what the heap is for: a `record struct` for each lane, a class for each signal, an iterator for the steps of a turn, a `List` of lanes, strings, and the board's KEY button, whose interrupt cuts a green short.

## Wiring

| Board | To |
|---|---|
| `B13`, `B14`, `B15` | lane 1's red, yellow and green LEDs (each through 220 ohm, cathode to `GND`) |
| `B5`, `B8`, `B9` | lane 2's |

The button is the board's KEY (PA0): nothing to wire for it.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (which ChipSharp does not use yet), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillClasses.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillClasses.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillClasses.elf` and says what it takes: **18.2 KB** of flash and **1.1 KB** of SRAM, besides the heap's 96 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): the console says each second what the turn is and what the signal shows, and a press of the KEY at 2.5 s cuts the green short.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
