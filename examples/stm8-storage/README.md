# stm8-storage

Counts the start-ups of the blue STM8S103F3P6 board in its data EEPROM, and prints the count on UART1 at each one:
`boot 1` the first time, `boot 2` after a reset, and so on.

It uses `Storage` itself, not `Settings`: with SDCC, `Settings`' code alone is bigger than the chip's 8 KB of flash
([Storage](../../docs/hardware/storage.md)). On the STM8S103 the area is the whole 640-byte data EEPROM, which the
program is never in, so flashing a new program leaves it as it was. An EEPROM needs no erase: `Storage.Write` writes
any byte at any time (6 ms each, the CPU and its interrupts waiting meanwhile) and skips a byte that already holds its
value. The count is two bytes, the lower first, at the end of the area (offsets counted back from `Storage.Size`). A new
chip's EEPROM reads 0, an erased one `Storage.Erased` (255): from either, the count starts at 1.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| Board | To |
|---|---|
| PD5 (D5, TX) | a 3.3 V USB-to-serial adapter's RX (115200 baud, 8N1) |
| GND | the adapter's GND |
| The SWIM header | an ST-LINK V2, to flash it (see `stm8-blink`) |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Stm8Storage.dll -t stm8s103-board
chipsharp flash bin\Release\net10.0\Stm8Storage.dll -t stm8s103-board
```

It takes **6.1 KB** of the 8 KB of flash and **19 bytes** of the 1 KB of RAM; `build` says where the area is:

```
flash 6.1 KB of 8 KB (76.0%), RAM 19 bytes of 1 KB (stack 256 bytes reserved)
storage 640 bytes: eeprom 0x4000-0x427f, erased 1 byte at a time
```

`flash` writes it through an ST-LINK V2 with ChipSharp's own client (`stlink-swim`), as `stm8-blink`'s README says. It
writes the flash only, never the EEPROM, so the count survives a new flash too.

## On the board

Open the adapter's port in a terminal at 115200 baud, then press the board's reset button (or unplug the ST-LINK and
plug it in again): the terminal shows `boot 1`, and one more at each start-up after it, `boot 2`, `boot 3`, ... A board
that has had other programs may start from another number: whatever they left in the EEPROM's last two bytes.

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`. `--flash-file` keeps the chip's EEPROM in a
file from one run to the next: run it twice, and it prints `UART1: boot 1`, then `UART1: boot 2` (delete
`eeprom.bin` to start again):

```
chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8Storage.hex --ms 100 --flash-file eeprom.bin
```

Each run prints `EEPROM: programmed 1 bytes at 0x427e` as the count is written, then its line at 7.063 ms.
