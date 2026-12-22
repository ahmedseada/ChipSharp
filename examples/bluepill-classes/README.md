# bluepill-classes

The traffic light again, written to show what the heap is for: a `record struct` for each lane, a class for each signal, an iterator for the steps of a turn, a `List` of lanes, strings, and a button whose interrupt cuts a green short.

## Wiring

| Board | To |
|---|---|
| `B13`, `B14`, `B15` | lane 1's red, yellow and green LEDs (each through 220 ohm, cathode to `G`) |
| `B5`, `B8`, `B9` | lane 2's |
| `B12` (PB12) | a push button, its other leg to `G` |

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillClasses.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillClasses.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillClasses.elf` and says what it takes: **18.2 KB** of flash and **1.1 KB** of SRAM, besides the heap's 12 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): the console says each second what the turn is and what the signal shows, and a press of the button at 2.5 s cuts the green short.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
