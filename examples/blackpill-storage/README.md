# blackpill-storage

Counts the board's starts in its own flash: each start reads the count, adds one, keeps it with `Settings.SetInt` (ChipSharp.Components) and prints `boot 1`, `boot 2`, ... on the console, then ends. Settings keeps it in the flash's last two 128 KB sectors, 6 and 7 ([Storage](../../docs/hardware/storage.md)), so the count stays while the board has no power, and when the program is flashed again. No heap. It is `bluepill-storage` on the Black Pill: the same program.

## Wiring

Only the console. It is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (the console of `-t blackpill-f411-usb`), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillStorage.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillStorage.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillStorage.elf` and says what it takes, and where Storage's area is (the 128 KB sectors 5 to 7):

```
flash 10.3 KB of 512 KB (2.0%), SRAM 64 bytes of 128 KB (stack 8 KB reserved)
storage 384 KB: flash 0x8020000-0x807ffff, erased 131072 bytes at a time
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up. It erases only the sectors the program takes (sector 0, here), never Settings' two.

## What to expect

1. Open the terminal before `flash`: the chip runs the program as soon as it is written and says `boot 1` on a board that never kept the count, about a second later (a 128 KB sector is erased first; serial bytes that come meanwhile are lost).
2. Each press of the board's NRST button after that: `boot 2`, `boot 3`, ... at once.
3. Unplug the board and plug it in again, or flash the program again: the count goes on from where it was.

## In Renode

Renode's STM32F412, the Black Pill's machine, has the STM32F4's flash interface, which erases the sectors and writes the bytes ([the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)), an erase in a few milliseconds rather than the chip's second. Run with two resets of the core in between (`BlackPillRenodeTests`), the program says `boot 1`, then `boot 2`, then `boot 3`.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
