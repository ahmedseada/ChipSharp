# h743-serial

A command prompt on the WeAct H743's console: `on`, `off`, `blink 200` (the LED blinks from the timer event while the prompt waits) and `status`; anything else is answered with what was typed. The lines are strings and the commands a `Dictionary` of methods, in the heap (864 KB: the AXI SRAM, SRAM1-SRAM3 and SRAM4).

## Wiring

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB, which ChipSharp does not use yet, so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1. Turn on the terminal's local echo to see what you type.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Serial.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Serial.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Serial.elf` and says what it takes: **26.4 KB** of the 2 MB of flash and **1.3 KB** of the DTCM's 128 KB, besides the heap's 864 KB in the AXI SRAM, SRAM1-SRAM3 and SRAM4. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): the test types `on`, `blink 200`, `status`, `off`, `hello world` and `status`, and the console answers each as above; `on` lights the LED as its last byte comes in, and `blink 200` changes it 200 ms later, while the prompt waits for the next line.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
