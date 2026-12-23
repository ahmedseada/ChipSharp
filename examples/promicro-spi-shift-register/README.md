# promicro-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift register on the Pro Micro's SPI bus: three pins drive the eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. It prints each number on the USB console too (`digit 0`, `digit 1`, ...).

`Spi.WriteByte` shifts the segments' byte into the 74HC595, most significant bit first, so its output Qn holds bit n (bit 0 = segment A); a pulse on the latch (STCP) puts the byte on its outputs all at once, so the digit never flickers through the bits on their way. No pin reads anything back, so `Spi.Open` gets no RX pin (-1). It is `examples/pico-spi-shift-register` on the Pro Micro's pins.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Pro Micro | To |
|---|---|
| `D16` (MOSI) | the 74HC595's DS (serial data, pin 14) |
| `D15` (SCK) | its SHCP (shift clock, pin 11) |
| `D10` | its STCP (latch, pin 12) |
| `VCC` | its VCC (pin 16) and MR (pin 10): 5 V on the 5 V Pro Micro |
| `GND` | its GND (pin 8) and OE (pin 13), and the display's common pin (COM) |
| the USB-C port | the PC, which powers the board, flashes it and reads the console |

The 74HC595's outputs Q0 to Q6 (pins 15, 1 to 6) drive a common-cathode display's segments A to G, and Q7 (pin 7) its decimal point, each through a 220 ohm resistor. `Spi.Open` also makes PB0, SPI's SS, an output, high: it is the RX LED's pin, so the RX LED stays off, and the chip stays the bus's controller.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroSpiShiftRegister.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroSpiShiftRegister.dll -t promicro
```

It takes **8.5 KB** of the Pro Micro's 28 KB of flash and **79 bytes** of its 2.5 KB of RAM (`build` says `flash 8.5 KB of 28 KB (30.2%), RAM 79 bytes of 2.5 KB (stack 512 bytes reserved)`). `flash` resets the board into Caterina through its USB console (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial), as `examples/promicro-blink` says. When no port answers (the first upload), touch RST to GND twice within a second, and `flash` takes Caterina's port as it appears.

## On the board

The digit counts 0, 1, 2, ... 9 and starts again, a number every half second. A terminal on the board's port (any speed but 1200 baud) shows `digit 3`, `digit 4`, ... from when it opens; the lines before are dropped, as the Leonardo's `Serial` drops them.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated 74HC595, its latch on D10:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroSpiShiftRegister.hex --ms 1600 --spi 0=74hc595@D10
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroSpiShiftRegister.hex --chip atmega32u4 --ms 1600 --spi 0=74hc595@D10
```

It prints `SPI0 mode 0, 1000000 Hz`, then the 74HC595's outputs at each latch: Q0 to Q5 high for 0 at once, Q0, Q3, Q4 and Q5 low for 1 at 501 ms (`SPI0 74HC595 Q0 low`), and so on, with `USB: digit 1`, `digit 2` and `digit 3` (`digit 0` came before the PC opened the port, at 124 ms).

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
