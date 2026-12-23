# h743-flash

A log file on the WeAct H743's second flash chip, the W25Q64 (8 MB) on SPI1, through `W25q`, `W25qBlocks` and `Fat`: each run appends a line to `LOG.TXT` (`boot 3: 12 ms after start-up`), puts it on the flash, then reads the file back and prints it.

## Wiring

Nothing: the W25Q64 is the board's, on SPI1 (SCK PB3, MOSI PD7, MISO PB4) with its /CS on PD6 (through the board's solder bridge SB3). The board's other W25Q64, on QUADSPI, is not this one: ChipSharp has no QUADSPI driver yet.

The volume must be there first: `Fat` uses a FAT16 volume, it does not make one. Make one on a PC, `mkfs.fat -C -F 16 -S 512 -s 1 -f 1 flash.img 8192`, and write `flash.img` to the chip with a programmer, or from a program over `W25q.Program`. Without one, the program says so.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB, which ChipSharp does not use yet, so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Flash.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Flash.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Flash.elf` and says what it takes: **30.7 KB** of the 2 MB of flash and **4.3 KB** of the DTCM's 128 KB, besides the heap's 864 KB in the AXI SRAM, SRAM1-SRAM3 and SRAM4. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): Renode has no W25Q64, and SPI1 has nothing on it, so the chip's Release Power-down and Read JEDEC ID (with /CS low around each) get 0s back, and the program says `No W25Q answers on SPI1 (PB3, PD7, PB4, /CS PD6)` and ends: the log file and `Fat` are not run there.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
