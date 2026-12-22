# blackpill-serial

A command prompt on the console: `on`, `off`, `blink 200`, `status`; anything else is answered with what was typed. The commands are a `Dictionary<string, Action<string>>` and the lines strings: it uses the heap (96 KB on the Black Pill). `Console.ReadLine` does not echo what is typed: turn on the terminal's local echo.

## Wiring

The LED is the board's own (PC13, lit while low).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (which ChipSharp does not use yet), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillSerial.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillSerial.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillSerial.elf` and says what it takes: **27.8 KB** of flash and **1.2 KB** of SRAM, besides the heap's 96 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): the test types `on`, `blink 200`, `status`, `off`, `hello world` and `status`, and the console answers each as above.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
