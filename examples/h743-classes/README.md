# h743-classes

A traffic light that shows what the heap is for: a record struct for each lane, a class for each signal, an iterator for the steps of a turn, a `List` of lanes, strings, and a button whose interrupt cuts a green short. Two lanes take turns; the console says each second what the turn is and what the signal shows.

## Wiring

| Board | To |
|---|---|
| `PB13`, `PB14`, `PB15` | lane 1's red, yellow and green LEDs, each through 220 ohm to `GND` |
| `PB5`, `PB10`, `PB11` | lane 2's red, yellow and green LEDs |
| `PB12` | one leg of a push button, its other leg to `GND` (`Pull.Up`: no resistor) |

These pins are free on the WeAct board (none of its LCD, flash, SD card or camera uses them). The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB, which ChipSharp does not use yet, so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Classes.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Classes.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Classes.elf` and says what it takes: **18.6 KB** of the 2 MB of flash and **1.2 KB** of the DTCM's 128 KB, besides the heap's 864 KB in the AXI SRAM, SRAM1-SRAM3 and SRAM4. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): the console says each second what the turn is and what the signal shows, and a press of the button (the test takes PB12 low) at 2.5 s cuts the green short: PB15 goes low within the 10 ms the program polls the flag in.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
