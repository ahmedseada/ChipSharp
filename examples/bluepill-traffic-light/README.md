# bluepill-traffic-light

A traffic light with no heap: red, yellow and green LEDs, a pedestrian button that cuts a green short, and the board's LED as a heartbeat from the timer event. It prints exactly what the other boards' traffic lights print, line for line (`road : 1`, `    green 4`, ..., `lane : 1 interrupted, move to lane 2`).

## Wiring

| Board | To |
|---|---|
| `B13` (PB13) | the red LED's anode, through 220 ohm; its cathode to `G` |
| `B14` (PB14) | the yellow LED, the same way |
| `B15` (PB15) | the green LED, the same way |
| `B12` (PB12) | a push button, its other leg to `G` |

The heartbeat is the board's LED (PC13).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillTrafficLight.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillTrafficLight.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillTrafficLight.elf` and says what it takes: **7.1 KB** of flash and **76 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): the console counts the turns down, line for line as the other boards' traffic lights, and a press of the button at 2.5 s cuts lane 1's green short.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
