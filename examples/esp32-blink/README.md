# esp32-blink

Blinks an external LED on GPIO 23 of the ESP32-DevKitC: half a second on, half a second off, with a delay loop.

The ESP32-DevKitC has no LED a program can switch: its one LED is the red power LED, lit while the board has power. So this example uses an LED of its own.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23) | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` (the one next to `23`) | the LED's cathode |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 23 is next to a `GND` pin, at the end of the header with `TX` and `RX`, and is a plain digital pad (not one of the RTC pads). A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`): for a Pico, change the pin number (to 25 for its own LED) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc
```

It takes **3.7 KB** of IRAM, where the code runs, and **568 bytes** of DRAM (`build` says `iram 3.7 KB of 128 KB (2.9%), dram 568 bytes of 320 KB (stack 16 KB reserved)`); the image is 4.3 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Blink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32Blink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Blink.rom.bin --ms 1600
```

It prints `GPIO23 low` as the program starts, then `GPIO23 high` at once, and a change every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:23`, `esp:GND.2`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32Blink.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
