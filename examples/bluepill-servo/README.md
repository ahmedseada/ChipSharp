# bluepill-servo

A servo sweeps from 0 to 180 degrees and back, two degrees every 20 ms: 50 pulses a second on PA8 (TIM1's channel 1, `Pwm.Output` at 50 Hz), each 1 ms (0 degrees) to 2 ms (180 degrees) long (`Pwm.PulseMicroseconds`). Each 30 degrees go to the console with the pulse's length.

## Wiring

| Board | To |
|---|---|
| `A8` (PA8) | the servo's signal (orange) |
| `5V` | its + (red) |
| `G` | its - (brown) |

A servo may draw more than a USB port gives while it moves: power it from its own 5 V then, its - to `G` too.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillServo.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillServo.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillServo.elf` and says what it takes: **6.7 KB** of flash and **84 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): TIM1 makes 50 pulses a second on PA8, 1000 us long at first, a little longer each period.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
