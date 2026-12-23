# bluepill-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on SPI1: three pins (PA5, PA7, PB0) for the eight segments (`Spi.WriteByte`, then a pulse on the latch). Each number goes to the console too: `digit 0`, `digit 1`, ... No heap.

## Wiring

| Board | 74HC595 |
|---|---|
| `A7` (PA7, SPI1's MOSI) | DS (pin 14), the serial data |
| `A5` (PA5, SPI1's SCK) | SHCP (pin 11), the shift clock |
| `B0` (PB0) | STCP (pin 12), the latch |
| `G` | OE (pin 13) and GND (pin 8) |
| `3.3` | MR (pin 10) and VCC (pin 16) |

The 74HC595's Q0 to Q6 (pins 15 and 1 to 6) go to the display's segments A to G, and Q7 (pin 7) to its decimal point, each through a 220 ohm resistor; the display's COM to `G` (a common-cathode display). PA6, SPI1's MISO, stays free: nothing is read back.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, the console of `-t bluepill-usb`), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillSpiShiftRegister.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillSpiShiftRegister.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillSpiShiftRegister.elf` and says what it takes:

```
flash 6.6 KB of 64 KB (10.3%), SRAM 64 bytes of 20 KB (stack 4 KB reserved)
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## What to expect

1. The digit shows 0, then 1, 2, ... 9 and 0 again, one number every half second, with no flicker between them.
2. The console says `digit 0`, `digit 1`, ... in step with it.
3. A segment that never lights, or a digit drawn wrong, is a swapped wire between Q0-Q6 and the segments: Q0 is A (the top), then clockwise, G the middle.

## In Renode

Not run there: Renode's STM32F103 has no SPI controller ([the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)), so the program waits for ever in its first `Spi.WriteByte`. It is built only; `blackpill-spi-shift-register`, the same program, runs on the Black Pill's SPI1 in Renode.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
