# h743-external-flash

A table and a boot count in the WeAct H743's own flash chip, the W25Q64 (8 MB) on QUADSPI, through `ExternalFlash`, which maps it into memory at `0x90000000`:

- the first run finds the flash erased, and writes a table of 256 sine steps after a `SINE` mark in its first 4 KB sector;
- every run reads the table back and draws a quarter of the wave on the console;
- every run counts itself: one byte a boot in the second sector, written in the first place that still reads 255, all bits 1 as an erase leaves them (no erase needed), so the count goes on across power cycles and new programs.

## Wiring

Nothing: the W25Q64 is the board's, on QUADSPI bank 1 (CLK PB2, NCS PB6, IO0-IO3 PD11, PD12, PE2, PD13). Those pins are the flash's while the program runs: not I2C bus 0 (its SCL is PB6), not PWM on PD12 and PD13. The board's other W25Q64, on SPI1, is the one of [h743-flash](../h743-flash).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB, which ChipSharp does not use yet, so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND`. Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743ExternalFlash.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743ExternalFlash.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743ExternalFlash.elf` and says what it takes of the chip. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK on the board's SWD header; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32H743 (`H743ExternalFlashRenodeTests`), whose QUADSPI has a flash model behind it (Renode's `GenericSpiFlash` with a W25Q64's ID, its memory mapped at `0x90000000`). It prints:

```
External flash: 8 MB at 0x90000000
Table written: True
128
...
Boot 1 of this sector
```

**Not yet tried on a real board**: the QUADSPI support is built from ST's manuals, Winbond's datasheet and WeAct's sources, and no board has run it yet.
