# esp32s3-blink

Blinks an external LED on GPIO 4 of the ESP32-S3-DevKitC-1: half a second on, half a second off, with a delay loop.

The board's own LED is an addressable RGB LED (a WS2812 on GPIO 38, or on GPIO 48 on v1.0 of the board), which wants timed 24-bit colors, not a high or low, so this example uses an LED of its own.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4) | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` (any) | the LED's cathode |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 4 is the first of them on the header that starts with `3V3`, `3V3`, `RST`, the ESP32-C5's examples' LED pin too. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`): for a Pico, change the pin number (to 25 for its own LED) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Blink.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Blink.dll -t esp32s3-devkitc
```

It takes **3.9 KB** of code and **4.3 KB** of the 389.8 KB of SRAM1 in all, the code's bytes included (`build` says `iram 3.9 KB of 389.8 KB (1.0%), dram 4.3 KB of 389.8 KB (stack 16 KB reserved)`: the code and the data share SRAM1, seen through two buses); the image is 4.3 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3Blink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3Blink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader (`esptool --chip esp32s3 -b 460800 write-flash 0x0 Esp32s3Blink.rom.bin`). It goes through either Micro-USB port: `flash` takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. esptool puts the chip into the ROM's download mode itself; if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. The program starts at the next reset (esptool resets the chip when it is done; or press **RST**). Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3Blink.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Blink.rom.bin --ms 1600
```

It prints `GPIO4 low` as the program starts, then `GPIO4 high` at once, and a change every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:4`, `esp:GND.1`: wokwi-boards' `esp32-s3-devkitc-1/board.json`) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3Blink.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).
