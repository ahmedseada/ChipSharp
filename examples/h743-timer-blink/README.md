# h743-timer-blink

Blinks the WeAct H743's LED from the timer event (`Timing.EveryMilliseconds(500)`, on TIM5's compare) while `Main` prints, once a second, how long the program has run: a `Stopwatch`, `DateTime.Now` (from 1 January 2000) and the event's count of its ticks, all on SysTick's count of the core's 400 MHz.

## Wiring

The LED is the board's own (PE3).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB, which ChipSharp does not use yet, so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743TimerBlink.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743TimerBlink.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743TimerBlink.elf` and says what it takes: **11.1 KB** of the 2 MB of flash and **312 bytes** of the DTCM's 128 KB, besides the heap's 864 KB in the AXI SRAM, SRAM1-SRAM3 and SRAM4. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): USART1 runs at 115207 baud (BRR 868), the console says `uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles` each second, and the LED changes every 500 ms.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
