# blackpill-traffic-light

A traffic light with no heap: red, yellow and green LEDs, the board's KEY as a pedestrian button that cuts a green short, and the board's LED as a heartbeat from the timer event. It prints exactly what the other boards' traffic lights print, line for line (`road : 1`, `    green 4`, ..., `lane : 1 interrupted, move to lane 2`).

## Wiring

| Board | To |
|---|---|
| `B13` (PB13) | the red LED's anode, through 220 ohm; its cathode to `GND` |
| `B14` (PB14) | the yellow LED, the same way |
| `B15` (PB15) | the green LED, the same way |

The button is the board's KEY (PA0) and the heartbeat the board's LED (PC13): nothing to wire for them.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (which ChipSharp does not use yet), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillTrafficLight.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillTrafficLight.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillTrafficLight.elf` and says what it takes: **7.1 KB** of flash and **76 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): the console counts the turns down, line for line as the other boards' traffic lights, and a press of the KEY at 2.5 s cuts lane 1's green short.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
