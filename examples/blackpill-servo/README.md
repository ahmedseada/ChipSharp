# blackpill-servo

A servo sweeps from 0 to 180 degrees and back, two degrees every 20 ms: 50 pulses a second on PA8 (TIM1's channel 1, `Pwm.Output` at 50 Hz), each 1 ms (0 degrees) to 2 ms (180 degrees) long (`Pwm.PulseMicroseconds`). Each 30 degrees go to the console with the pulse's length.

## Wiring

| Board | To |
|---|---|
| `A8` (PA8) | the servo's signal (orange) |
| `5V` | its + (red) |
| `GND` | its - (brown) |

A servo may draw more than a USB port gives while it moves: power it from its own 5 V then, its - to `GND` too.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (which ChipSharp does not use yet), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillServo.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillServo.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillServo.elf` and says what it takes: **6.9 KB** of flash and **100 bytes** of SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): TIM1 makes 50 pulses a second on PA8, 1000 us long at first, a little longer each period.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
