# bluepill-storage

Counts the board's starts in its own flash: each start reads the count, adds one, keeps it with `Settings.SetInt` (ChipSharp.Components) and prints `boot 1`, `boot 2`, ... on the console, then ends. Settings keeps it in the last two 1 KB pages of the flash the program leaves free ([Storage](../../docs/hardware/storage.md)), so the count stays while the board has no power, and when the program is flashed again. No heap.

## Wiring

Only the console. It is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, the console of `-t bluepill-usb`), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillStorage.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillStorage.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillStorage.elf` and says what it takes, and where Storage's area is (the flash after the program, to the end of the 64 KB):

```
flash 10.4 KB of 64 KB (16.2%), SRAM 64 bytes of 20 KB (stack 4 KB reserved)
storage 53 KB: flash 0x8002c00-0x800ffff, erased 1024 bytes at a time
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up. It erases only the pages the program takes, never Settings' two at the end of the flash.

## What to expect

1. Open the terminal before `flash`: the chip runs the program as soon as it is written and says `boot 1` on a board that never kept the count (a page of the flash is erased first, 20 to 40 ms).
2. Each press of RESET after that: `boot 2`, `boot 3`, ...
3. Unplug the board and plug it in again, or flash the program again: the count goes on from where it was.

## In Renode

Renode's STM32F103 has no flash interface; the tests' overlay puts a small model of it there ([the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)), which erases and writes the flash's memory. Run with two resets of the core in between (`BluePillRenodeTests`), the program says `boot 1`, then `boot 2`, then `boot 3`.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
