# h743-storage

Counts the board's starts in its own flash: each start reads the count, adds one, keeps it with `Settings.SetInt` (ChipSharp.Components) and prints `boot 1`, `boot 2`, ... on the console, then ends. Settings keeps it in the flash's last two 128 KB sectors, at the end of bank 2 ([Storage](../../docs/hardware/storage.md)), so the count stays while the board has no power, and when the program is flashed again. No heap. It is `bluepill-storage` on the WeAct H743: the same program. (`h743-external-flash` keeps a boot count in the board's QUADSPI flash instead.)

## Wiring

Only the console. It is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB (the console of `-t weact-h743-usb`), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Storage.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Storage.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Storage.elf` and says what it takes, and where Storage's area is (the 128 KB sectors after the program, to the end of the 2 MB):

```
flash 10.6 KB of 2048 KB (0.5%), dtcm 64 bytes of 128 KB (stack 16 KB reserved)
storage 1920 KB: flash 0x8020000-0x81fffff, erased 131072 bytes at a time
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up. It erases only the sectors the program takes (the first, here), never Settings' two.

## What to expect

1. Open the terminal before `flash`: the chip runs the program as soon as it is written and says `boot 1` on a board that never kept the count, about a second later (a 128 KB sector is erased first, 1.1 s).
2. Each press of the board's reset button after that: `boot 2`, `boot 3`, ... at once.
3. Unplug the board and plug it in again, or flash the program again: the count goes on from where it was.

## In Renode

Renode's STM32H743 has the H7's flash controller, which erases the sectors and writes the flash words ([the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)), an erase in a few milliseconds rather than the chip's second. Run with two resets of the core in between (`H743RenodeTests`), the program says `boot 1`, then `boot 2`, then `boot 3`.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
