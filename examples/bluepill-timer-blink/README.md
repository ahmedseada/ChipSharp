# bluepill-timer-blink

Blinks the Blue Pill's LED from the timer event (`Timing.EveryMilliseconds(500)`, on TIM4's compare) while `Main` prints, once a second, how long the program has run: a `Stopwatch`, `DateTime.Now` (from 1 January 2000) and the event's count of its ticks, all on SysTick's count of the core's 72 MHz.

## Wiring

The LED is the board's own (PC13).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillTimerBlink.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillTimerBlink.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillTimerBlink.elf` and says what it takes: **12.0 KB** of flash and **244 bytes** of SRAM, besides the heap's 12 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): the console says `uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles` each second, and the LED changes every 500 ms.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
