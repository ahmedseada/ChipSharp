# esp32-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on the ESP32-DevKitC's SPI3: three pins (GPIO 18, 23 and 19) for eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. Each number goes to the console too, with no heap:

```
digit 0
digit 1
```

It is `examples/pico-spi-shift-register` with the ESP32's pins and bus. `Spi.Open(1, sck: 18, tx: 23, rx: -1, ...)` is SPI3 (VSPI) on its own IO MUX pins (bus 0 is SPI2, whose pins are JTAG's on the DevKitC); `Spi.WriteByte` sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n, and the latch (STCP, a plain pin) puts the byte on the outputs at once, so the digit never flickers through the bits on their way.

**Not yet tried on a real board**: built and run in ChipSharp's simulator (`chipsim esp32`) only.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23, SPI3's MOSI) | the 74HC595's DS (serial data, its pin 14) |
| `18` (GPIO 18, SPI3's SCK) | its SHCP (shift clock, pin 11) |
| `19` (GPIO 19) | its STCP (latch, pin 12) |
| `3V3` | its VCC (pin 16) and MR (pin 10) |
| `GND` | its GND (pin 8) and OE (pin 13), and the display's COM (common cathode) |
| (the 74HC595's Q0 to Q7) | the display's segments A to G and the decimal point, each through a 220 ohm resistor |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 18 and 23 are SPI3's own SCK and MOSI pins, and 19, SPI3's MISO pin, is free as nothing is read back. The 74HC595 runs from 3.3 V, so its outputs and the ESP32's pins agree; a common-anode display wants its COM on `3V3` and the table's bits turned over.

The example uses the portable API alone (`Spi`, `Pin`, `Timing`, `Console`): for a Pico, change the pin numbers and the bus and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32SpiShiftRegister.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32SpiShiftRegister.dll -t esp32-devkitc
```

It takes **7.5 KB** of IRAM, where the code runs, and **1.8 KB** of DRAM (`build` says `iram 7.5 KB of 128 KB (5.9%), dram 1.8 KB of 320 KB (stack 16 KB reserved)`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32SpiShiftRegister.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32SpiShiftRegister.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

On the board the digit counts 0, 1, 2, ... 9 and starts again, half a second each, and the console says each number as it shows. A digit with segments in the wrong places means a Q output on the wrong segment; nothing at all, the latch or the OE and MR wires.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated 74HC595 on SPI3, its latch on GPIO 19:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32SpiShiftRegister.rom.bin --ms 2100 --spi 1=74hc595@GPIO19
```

It prints `SPI1 mode 0, 1000000 Hz` (chipsim's bus 1, the program's), then at each latch the 74HC595's outputs that changed, and the console's line:

```
[     0.147 ms] GPIO19 high
[     0.147 ms] SPI1 74HC595 Q0 high
...
[     0.147 ms] SPI1 74HC595 Q5 high
[     0.148 ms] GPIO19 low
[     0.933 ms] UART0: digit 0
[   500.182 ms] GPIO19 high
[   500.182 ms] SPI1 74HC595 Q0 low
[   500.182 ms] SPI1 74HC595 Q3 low
[   500.182 ms] SPI1 74HC595 Q4 low
[   500.182 ms] SPI1 74HC595 Q5 low
[   500.183 ms] GPIO19 low
[   500.968 ms] UART0: digit 1
```

(0 lights A to F, Q0 to Q5; 1 only B and C), up to `digit 4` at 2 s.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-74hc595` on `23`, `18` and `19`, a `wokwi-7segment` (common cathode) on its outputs, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:23`, `esp:3V3`, `sr:DS`, `digit:COM.1`: wokwi-boards' `esp32-devkit-c-v4/board.json` and Wokwi's part references) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32SpiShiftRegister.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
