# ch32v003-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on the
CH32V003's SPI1: three pins (PC4, PC5, PC6) for eight segments, no heap. A second 74HC595 chained after the first would
drive eight more segments on the same three pins. It is `stm8-spi-shift-register` on the same pins (the two chips share
a pinout) and `pico-spi-shift-register` with the CH32V003's, and it prints each number on USART1 too (`digit 0`,
`digit 1`, ...).

SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n (bit 0 is
segment A). The latch is the shift register's own chip select: its outputs show the new byte when it goes high, so the
digit never flickers through the bits on their way. Nothing is read back, so `Spi.Open` gets no RX pin and PC7 stays
free. SPI1 runs from 48 MHz divided by a power of two: 750 kHz is the nearest to the 1 MHz asked for, at or below it.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| 74HC595 | To |
|---|---|
| DS (pin 14, serial data) | `PC6` (SPI1's MOSI) |
| SHCP (pin 11, shift clock) | `PC5` (SPI1's SCK) |
| STCP (pin 12, latch) | `PC4` |
| OE (pin 13) | `GND` |
| MR (pin 10), VCC (pin 16) | `VCC` (3.3 V) |
| GND (pin 8) | `GND` |
| Q0 to Q6 (pins 15, 1 to 6) | the display's segments A to G, each through a 220 ohm resistor |
| Q7 (pin 7) | the decimal point, through a 220 ohm resistor (it stays off) |

The display is a common-cathode one: its COM to `GND`. For the lines, a WCH-LinkE's RX on `PD5` (USART1's TX), at
115200 baud. The WCH-LinkE goes to the debug header (SWDIO to SWIO, PD1; GND; 3V3 to VCC) to flash it. There is no
`diagram.json`: Wokwi has no CH32V003 part.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003SpiShiftRegister.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003SpiShiftRegister.dll -t ch32v003-evt
```

It takes **4.8 KB** of the 16 KB of flash and **52 bytes** of the 2 KB of SRAM (`build` says `flash 4.8 KB of 16 KB
(29.8%), SRAM 52 bytes of 2 KB (stack 512 bytes reserved)`). `flash` writes it through a WCH-LinkE with ChipSharp's own
client (`wch-link`; `--flasher wlink` runs wlink instead), as the
[CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says.

## On the board

The digit shows 0, then 1, 2, ... 9 and 0 again, a number every half second, and the WCH-LinkE's serial port shows
`digit 0`, `digit 1`, ... as they change. A digit that shows the wrong segments has two of Q0 to Q6 swapped; one that
stays dark, check OE (to GND) and MR (to VCC).

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`. A simulated 74HC595, its latch on PC4:

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003SpiShiftRegister.bin --ms 2000 --spi 0=74hc595@PC4
```

It prints `SPI0 mode 0, 750000 Hz`, then at each latch (`PC4 high`) the outputs that changed: Q0 to Q5 high for the 0,
then Q0, Q3, Q4 and Q5 low for the 1, and so on, with `USART1: digit 0`, `USART1: digit 1`, ... every 500 ms.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The 74HC595 goes to the pins marked `PC4`, `PC5`
and `PC6`, its VCC and MR to `V`, its GND and OE to `G`. The WCH-LinkE goes to the debug header: SWDIO to `SWD`, GND to
`G`, 3V3 to `V` (the USB-C unplugged). Its RX goes to the pin marked `TX` (PD5), for the lines.
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
