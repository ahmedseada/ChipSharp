# d1mini-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on the WEMOS D1 Mini's SPI: three pins (D5, D7 and D6) for eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. Each number goes to the console too, with no heap:

```
digit 0
digit 1
```

It is `examples/pico-spi-shift-register` with the D1 Mini's pins. The ESP8266 has no SPI controller a program can use, so the runtime drives the bus in software on any pins (modes 0 to 3, up to 2 MHz; 1 MHz here). `Spi.WriteByte` sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n, and the latch (STCP, a plain pin) puts the byte on the outputs at once, so the digit never flickers through the bits on their way.

## Wiring

| Board | To |
|---|---|
| `D7` (GPIO13, the usual MOSI) | the 74HC595's DS (serial data, its pin 14) |
| `D5` (GPIO14, the usual SCK) | its SHCP (shift clock, pin 11) |
| `D6` (GPIO12) | its STCP (latch, pin 12) |
| `3V3` | its VCC (pin 16) and MR (pin 10) |
| `G` | its GND (pin 8) and OE (pin 13), and the display's COM (common cathode) |
| (the 74HC595's Q0 to Q7) | the display's segments A to G and the decimal point, each through a 220 ohm resistor |
| the USB-C port | the PC, for the console lines (UART0 through the CH340, **115200 baud**) |

D5 and D7 are the D1 Mini's usual SCK and MOSI (the board's page and the Arduino core say so), and D6, the usual MISO, is free as nothing is read back. None of the three is a strapping pin (D3, D4, D8) or the console's (TX, RX). The 74HC595 runs from 3.3 V, so its outputs and the ESP8266's pins agree; a common-anode display wants its COM on `3V3` and the table's bits turned over.

The example uses the portable API alone (`Spi`, `Pin`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniSpiShiftRegister.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniSpiShiftRegister.dll -t d1-mini
```

It takes **7.9 KB** of the flash, where the code runs (through the chip's flash cache), and **1.9 KB** of DRAM (`build` says `irom 7.9 KB of 960 KB (0.8%), dram 1.9 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniSpiShiftRegister.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000`. `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

On the board the digit counts 0, 1, 2, ... 9 and starts again, half a second each, and the console says each number as it shows. A digit with segments in the wrong places means a Q output on the wrong segment; nothing at all, the latch or the OE and MR wires.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniSpiShiftRegister.bin --ms 1100
```

chipsim's 74HC595 plugs into a chip's SPI controller, and the ESP8266's bus is software on three pins, so it cannot be put on it here ([the ESP8266 limits](../../docs/targets/esp8266.md#the-esp8266-limits)): the run shows the three pins themselves, eight clocks on GPIO14 for each digit with the bits on GPIO13 (0 is `00111111`: low for the first two clocks, then high), the latch's pulse on GPIO12, and the console's line:

```
[     0.180 ms] GPIO14 high
[     0.181 ms] GPIO14 low
[     0.184 ms] GPIO14 high
[     0.185 ms] GPIO14 low
[     0.186 ms] GPIO13 high
...
[     0.210 ms] GPIO14 low
[     0.211 ms] GPIO12 high
[     0.212 ms] GPIO12 low
[     0.996 ms] UART0: digit 0
...
[   501.060 ms] UART0: digit 1
[  1001.125 ms] UART0: digit 2
```

The digits on a 74HC595 run in chipsim on the other chips: `examples/esp32-spi-shift-register` shows them with the same C#.

Wokwi has no ESP8266, so there is no `diagram.json` here.
