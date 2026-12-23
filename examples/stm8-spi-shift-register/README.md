# stm8-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on the
STM8S103's SPI: three pins (PC4, PC5, PC6) for eight segments, no heap. A second 74HC595 chained after the first would
drive eight more segments on the same three pins: the trick for a chip with 16 pins. It is `pico-spi-shift-register`
on the board's pins, the same table of segments and the same loop, and it prints each number on UART1 too
(`digit 0`, `digit 1`, ...).

SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n (bit 0 is
segment A). The latch is the shift register's own chip select: its outputs show the new byte when it goes high, so the
digit never flickers through the bits on their way. Nothing is read back, so `Spi.Open` gets no RX pin and PC7 stays
free.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| 74HC595 | To |
|---|---|
| DS (pin 14, serial data) | PC6 (SPI's MOSI) |
| SHCP (pin 11, shift clock) | PC5 (SPI's SCK) |
| STCP (pin 12, latch) | PC4 |
| OE (pin 13) | GND |
| MR (pin 10), VCC (pin 16) | 3.3 V |
| GND (pin 8) | GND |
| Q0 to Q6 (pins 15, 1 to 6) | the display's segments A to G, each through a 220 ohm resistor |
| Q7 (pin 7) | the decimal point, through a 220 ohm resistor (it stays off) |

The display is a common-cathode one: its COM to GND. For the lines, a 3.3 V USB-to-serial adapter's RX on PD5 (TX)
and its GND to GND, at 115200 baud. The SWIM header goes to an ST-LINK V2, to flash it (see `stm8-blink`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Stm8SpiShiftRegister.dll -t stm8s103-board
chipsharp flash bin\Release\net10.0\Stm8SpiShiftRegister.dll -t stm8s103-board
```

It takes **5.4 KB** of the 8 KB of flash and **20 bytes** of the 1 KB of RAM (`build` says `flash 5.4 KB of 8 KB
(68.0%), RAM 20 bytes of 1 KB (stack 256 bytes reserved)`). `flash` writes it through an ST-LINK V2 with ChipSharp's
own client (`stlink-swim`), as `stm8-blink`'s README says.

## On the board

The digit shows 0, then 1, 2, ... 9 and 0 again, a number every half second, and a terminal on the adapter's port
shows `digit 0`, `digit 1`, ... as they change. A digit that shows the wrong segments has two of Q0 to Q6 swapped; one
that stays dark, check OE (to GND) and MR (to 3.3 V).

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`. A simulated 74HC595, its latch on PC4:

```
chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8SpiShiftRegister.hex --ms 2000 --spi 0=74hc595@PC4
```

It prints `SPI0 mode 0, 1000000 Hz`, then at each latch (`PC4 high`) the outputs that changed: Q0 to Q5 high for the
0, then Q0, Q3, Q4 and Q5 low for the 1, and so on, with `UART1: digit 0`, `UART1: digit 1`, ... every 500 ms.
