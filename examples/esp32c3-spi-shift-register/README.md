# esp32c3-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on SPI: three pins (GPIO 4, 6 and 7) drive the eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. Each number goes to the console too:

```
digit 0
digit 1
```

It is [pico-spi-shift-register](../pico-spi-shift-register) with this board's pins (the SuperMini's SCK, MOSI and SS labels), with no heap.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low"); this example does not use it.

## Wiring

| Board | To |
|---|---|
| `6` | the 74HC595's DS (serial data): SPI's TX, the board's MOSI label |
| `4` | its SHCP (shift clock): SPI's SCK |
| `7` | its STCP (latch): a plain pin, the board's SS label |
| `GND` | its OE and GND, and the display's COM (common cathode) |
| `3V3` | its MR and VCC |
| the USB-C port | the PC, for the console lines |

The 74HC595's outputs Q0 to Q6 go to the segments A to G and Q7 to the decimal point, each through a 220 ohm resistor. GPIO 4, 6 and 7 have nothing of the boot or the USB on them.

SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the program's table of segments has bit 0 for A. The latch is the shift register's own chip select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way. No pin reads anything back, so `Spi.Open` gets no RX pin (`rx: -1`).

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset.

The example uses the portable API alone (`Spi`, `Pin`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3SpiShiftRegister.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3SpiShiftRegister.dll -t esp32c3-supermini
```

It takes **5.8 KB** of the 4 MB of flash (`build` says `iram 4.4 KB of 369.8 KB (1.2%), dram 6.1 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3SpiShiftRegister.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3SpiShiftRegister.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

## What to expect on the board

The digit counts 0, 1, 2, ... 9 and starts again, a number every half second, and the console (the board's serial port, any speed) prints `digit 0`, `digit 1`, ... with it. A segment that never lights is a wire or a resistor; a digit that shows the wrong segments is Q0-Q6 wired in another order than A-G.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip), with a simulated 74HC595, its latch on GPIO 7:

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3SpiShiftRegister.rom.bin --spi 0=74hc595@GPIO7 --ms 2000
```

It prints `SPI0 mode 0, 1000000 Hz`, then at each latch the 74HC595's outputs that change (`SPI0 74HC595 Q0 high`, ...: Q0-Q5 high for the 0, then Q0, Q3, Q4 and Q5 low for the 1) and `USB: digit 0`, `USB: digit 1`, ... every 500 ms.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number, with a 74HC595 and a common-cathode digit, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi**: it was written from the parts' pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3SpiShiftRegister.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
