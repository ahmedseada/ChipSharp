# esp32s3-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on the ESP32-S3-DevKitC-1's SPI: three pins (GPIO 12, 11 and 10) for eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. Each number goes to the console too, with no heap:

```
digit 0
digit 1
```

It is `examples/pico-spi-shift-register` with the S3's pins. `Spi.Open(0, sck: 12, tx: 11, rx: -1, ...)` is GP-SPI2 (FSPI) on its own IO MUX pins; `Spi.WriteByte` sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n, and the latch (STCP, a plain pin) puts the byte on the outputs at once, so the digit never flickers through the bits on their way. The console is on both Micro-USB ports at once: the chip's own USB Serial/JTAG port (the one marked **USB**; the baud rate does not matter) and UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge).

**Not yet tried on a real board**: built and run in ChipSharp's simulator (`chipsim esp32s3`) only.

## Wiring

| Board | To |
|---|---|
| `11` (GPIO 11, SPI2's MOSI) | the 74HC595's DS (serial data, its pin 14) |
| `12` (GPIO 12, SPI2's SCK) | its SHCP (shift clock, pin 11) |
| `10` (GPIO 10) | its STCP (latch, pin 12) |
| `3V3` | its VCC (pin 16) and MR (pin 10) |
| `GND` | its GND (pin 8) and OE (pin 13), and the display's COM (common cathode) |
| (the 74HC595's Q0 to Q7) | the display's segments A to G and the decimal point, each through a 220 ohm resistor |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 11 and 12 are SPI2's own MOSI and SCK pins and 10 its first chip select's, three pins next to each other on the header that starts with `3V3`, `3V3`, `RST`. The 74HC595 runs from 3.3 V, so its outputs and the S3's pins agree; a common-anode display wants its COM on `3V3` and the table's bits turned over.

The example uses the portable API alone (`Spi`, `Pin`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3SpiShiftRegister.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3SpiShiftRegister.dll -t esp32s3-devkitc
```

It takes **7.6 KB** of code and **9.1 KB** of the 389.8 KB of SRAM1 in all (`build` says `iram 7.6 KB of 389.8 KB (1.9%), dram 9.1 KB of 389.8 KB (stack 16 KB reserved)`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3SpiShiftRegister.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3SpiShiftRegister.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3SpiShiftRegister.bin` at `0x10000` instead.

On the board the digit counts 0, 1, 2, ... 9 and starts again, half a second each, and the console says each number as it shows. A digit with segments in the wrong places means a Q output on the wrong segment; nothing at all, the latch or the OE and MR wires.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated 74HC595 on SPI2, its latch on GPIO 10:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3SpiShiftRegister.rom.bin --ms 2100 --spi 0=74hc595@GPIO10
```

It prints `SPI0 mode 0, 1000000 Hz`, then at each latch the 74HC595's outputs that changed, and the console's line on both ports:

```
[     0.135 ms] GPIO10 high
[     0.135 ms] SPI0 74HC595 Q0 high
...
[     0.135 ms] SPI0 74HC595 Q5 high
[     0.136 ms] GPIO10 low
[     0.259 ms] USB: digit 0
[     0.925 ms] UART0: digit 0
[   500.232 ms] GPIO10 high
[   500.232 ms] SPI0 74HC595 Q0 low
[   500.232 ms] SPI0 74HC595 Q3 low
[   500.232 ms] SPI0 74HC595 Q4 low
[   500.232 ms] SPI0 74HC595 Q5 low
[   500.233 ms] GPIO10 low
[   500.351 ms] USB: digit 1
```

(0 lights A to F, Q0 to Q5; 1 only B and C), up to `digit 4` at 2 s.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-74hc595` on `11`, `12` and `10`, a `wokwi-7segment` (common cathode) on its outputs, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:11`, `esp:3V3.1`, `sr:DS`, `digit:COM.1`: wokwi-boards' `esp32-s3-devkitc-1/board.json` and Wokwi's part references) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3SpiShiftRegister.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3SpiShiftRegister.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3SpiShiftRegister.dll -t esp32s3-n16r8
```

`build` says `iram 7.6 KB of 389.8 KB (1.9%), dram 9.1 KB of 389.8 KB (stack 16 KB reserved)`, as for the DevKitC-1: the program makes no objects, so the heap, which is in the PSRAM on this board, is not brought up. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone.
