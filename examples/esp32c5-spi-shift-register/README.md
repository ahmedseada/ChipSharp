# esp32c5-spi-shift-register

Counts from 0 to 9 on a 7-segment digit on the ESP32-C5-DevKitC-1, one number every half second, through a 74HC595 shift register on SPI: three pins (GPIO 8, 9 and 10) drive the eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. Each number goes to the console too:

```
digit 0
digit 1
```

It is [pico-spi-shift-register](../pico-spi-shift-register) with this board's pins, with no heap.

> **Not yet tried on a real board.** This example has not yet been tried on a real board: it has run in chipsim only (below).

## Wiring

| Board | To |
|---|---|
| `9` (GPIO 9) | the 74HC595's DS (serial data): SPI's TX |
| `8` (GPIO 8) | its SHCP (shift clock): SPI's SCK |
| `10` (GPIO 10) | its STCP (latch): a plain pin |
| `GND` (any) | its OE and GND, and the display's COM (common cathode) |
| `3V3` | its MR and VCC |
| the USB-C port marked **USB** | the PC, for the console lines |

The 74HC595's outputs Q0 to Q6 go to the segments A to G and Q7 to the decimal point, each through a 220 ohm resistor. GPIO 8, 9 and 10 are plain pins the board leaves a program, side by side on the ESP32-C5 Mini's header too ([below](#on-the-esp32-c5-mini)).

SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the program's table of segments has bit 0 for A. The latch is the shift register's own chip select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way. No pin reads anything back, so `Spi.Open` gets no RX pin (`rx: -1`).

The example uses the portable API alone (`Spi`, `Pin`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-devkitc
chipsharp flash bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-devkitc
```

It takes **5.7 KB** of the 8 MB of flash (`build` says `SRAM 6.0 KB of 369.4 KB (1.6%) (stack 16 KB reserved)`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c5SpiShiftRegister.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c5SpiShiftRegister.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x2000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through either USB-C port of the board, the one marked **USB** (the chip's own USB Serial/JTAG) or the one marked **UART** (the bridge); `--port COM6` says which when both are plugged in. If it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**, and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c5-devkitc --with-fallback` installs it). Open the **USB** port's serial port in a terminal to read the console lines.

On the board: the digit counts 0, 1, 2, ... 9 and starts again, a number every half second, and the console prints `digit 0`, `digit 1`, ... with it. A segment that never lights is a wire or a resistor; a digit that shows the wrong segments is Q0-Q6 wired in another order than A-G.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated 74HC595, its latch on GPIO 10:

```
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5SpiShiftRegister.rom.bin --spi 0=74hc595@GPIO10 --ms 2000
```

It prints `SPI0 mode 0, 1000000 Hz`, then at each latch the 74HC595's outputs that change (`SPI0 74HC595 Q0 high`, ...: Q0-Q5 high for the 0, then Q0, Q3, Q4 and Q5 low for the 1) and `USB: digit 0`, `USB: digit 1`, ... every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-c5-devkitc-1`, marked beta), and `diagram.json` here is the circuit, with a 74HC595 and a common-cathode digit, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi**: it was written from the parts' pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c5SpiShiftRegister.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.

## On the ESP32-C5 Mini

The same program runs on the ESP32-C5 Mini (`esp32c5-mini`, [its section](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini)): DS on `IO9`, SHCP on `IO8`, STCP on `IO10`, side by side on the header with `IO5`-`IO10`; `3v3` and `GND` on the other header.

```
chipsharp build bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-mini
```

`build` says the same (`SRAM 6.0 KB of 369.4 KB (1.6%) (stack 16 KB reserved)`) and writes the images to `chipsharp-output\esp32c5-mini`; the image is 5.7 KB of the Mini's 4 MB. Its one USB-C port is the chip's USB Serial/JTAG: the console and the way to flash. If `flash` cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. In chipsim, `chipsim esp32c5 chipsharp-output\esp32c5-mini\Esp32c5SpiShiftRegister.rom.bin --spi 0=74hc595@GPIO10 --ms 2000` prints the same lines.
