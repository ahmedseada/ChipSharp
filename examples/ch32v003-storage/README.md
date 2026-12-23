# ch32v003-storage

Counts the CH32V003's start-ups with `Settings`, which keeps them in the chip's own flash, and prints the count on
USART1 at each one: `boot 1` the first time, `boot 2` after a reset, and so on.

`Settings` (ChipSharp.Components) keeps numbered values in `Storage`'s area, the CH32V003's 16 KB of flash after the
program: in its last two units of 256 bytes (four of the chip's 64-byte pages each), which a bigger program never
reaches, so a new build of this program, flashed over it, keeps the count. Each `SetInt` adds a record after the last
one, so the same pages are not erased again and again; `GetInt` finds the key's last one, or 0 when there is none
([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). While the flash works, the chip and its
interrupts wait: 2.4 ms typical for each page erased and each half-word written.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| Board | To |
|---|---|
| `PD5` (USART1's TX) | a WCH-LinkE's `RX`: the text on the LinkE's own serial port, at 115200 baud |
| The debug header: SWIO (PD1), GND, VCC | A WCH-LinkE's SWDIO, GND and 3V3, to flash it; it powers the board too |

There is no `diagram.json`: Wokwi has no CH32V003 part.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Storage.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003Storage.dll -t ch32v003-evt
```

It takes **8.4 KB** of the 16 KB of flash and **48 bytes** of the 2 KB of SRAM; `build` says where the area is:

```
flash 8.4 KB of 16 KB (52.3%), SRAM 48 bytes of 2 KB (stack 512 bytes reserved)
storage 7.6 KB: flash 0x8002180-0x8003fff, erased 64 bytes at a time
```

`flash` writes it through a WCH-LinkE with ChipSharp's own client (`wch-link`; `--flasher wlink` runs wlink instead),
as the [CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says. It erases and writes only the pages
the program covers, never the area after it, so the count survives a new flash of the same or a smaller program. A
read-protected chip is unprotected first, which erases the whole flash: the count starts again at 1.

## On the board

Open the WCH-LinkE's serial port in a terminal at 115200 baud, then press the board's reset button (or unplug the
WCH-LinkE and plug it in again): the terminal shows `boot 1`, and one more at each start-up after it, `boot 2`,
`boot 3`, ...

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`. `--flash-file` keeps the chip's flash in a
file from one run to the next: run it twice, and it prints `USART1: boot 1`, then `USART1: boot 2` (delete `flash.bin`
to start again):

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Storage.bin --ms 100 --flash-file flash.bin
```

The first run erases Settings' unit first (`flash: erased 64 bytes at 0x08003e00`, four pages), then writes the unit's
header and the record, half-word by half-word; the second adds one record after the first.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The WCH-LinkE goes to the debug header: SWDIO to
`SWD`, GND to `G`, 3V3 to `V` (the USB-C unplugged). Its RX goes to the pin marked `TX` (PD5), for the count.
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
