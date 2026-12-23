# blackpill-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on SPI1: three pins (PA5, PA7, PB0) for the eight segments (`Spi.WriteByte`, then a pulse on the latch). Each number goes to the console too: `digit 0`, `digit 1`, ... No heap. It is `bluepill-spi-shift-register` on the Black Pill: the same pins, the same program.

## Wiring

| Board | 74HC595 |
|---|---|
| `A7` (PA7, SPI1's MOSI) | DS (pin 14), the serial data |
| `A5` (PA5, SPI1's SCK) | SHCP (pin 11), the shift clock |
| `B0` (PB0) | STCP (pin 12), the latch |
| `GND` | OE (pin 13) and GND (pin 8) |
| `3V3` | MR (pin 10) and VCC (pin 16) |

The 74HC595's Q0 to Q6 (pins 15 and 1 to 6) go to the display's segments A to G, and Q7 (pin 7) to its decimal point, each through a 220 ohm resistor; the display's COM to `GND` (a common-cathode display). PA6, SPI1's MISO, stays free: nothing is read back. (The place on the board's back for an SPI flash chip, U3, is on the same SPI1 pins with its select on PA4: leave it empty for this circuit.)

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (the console of `-t blackpill-f411-usb`), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillSpiShiftRegister.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillSpiShiftRegister.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillSpiShiftRegister.elf` and says what it takes:

```
flash 6.7 KB of 512 KB (1.3%), SRAM 64 bytes of 128 KB (stack 8 KB reserved)
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## What to expect

1. The digit shows 0, then 1, 2, ... 9 and 0 again, one number every half second, with no flicker between them.
2. The console says `digit 0`, `digit 1`, ... in step with it.
3. A segment that never lights, or a digit drawn wrong, is a swapped wire between Q0-Q6 and the segments: Q0 is A (the top), then clockwise, G the middle.

## In Renode

Renode's STM32F412, the Black Pill's machine, has the SPI controller, with nothing on its bus ([the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode); Renode has no 74HC595, so no digit). Run for 1.2 s (`BlackPillRenodeTests`), the console says `digit 0`, `digit 1`, `digit 2`; SPI1 sends one byte each half second, each digit's segments (63 for 0, 6 for 1, 91 for 2), and PB0, the latch, goes high then low again after each byte.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
