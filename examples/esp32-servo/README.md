# esp32-servo

A servo sweeps on a PWM pin of the ESP32-DevKitC: its arm turns from 0 to 180 degrees and back, two degrees a step. A hobby servo reads the length of a pulse that comes 50 times a second (`Pwm.Output(18, 50)`): `Pwm.PulseMicroseconds` gives 1000 us for 0 degrees, 1500 us for the middle and 2000 us for 180 degrees. The chip's LEDC makes the pulses on its own (a high-speed timer at 16 bits: a step of 0.305 us, 1500 us is 1499.94). Every 30 degrees the console says where the servo is:

```
servo at 0 degrees: pulse 1000 us
servo at 30 degrees: pulse 1166 us
```

It is `examples/esp32c5-servo` with the pin changed, the same C#. On the ESP32 a step takes two of the PWM's periods, 40 ms, not the C5's 20: a new duty may only be set once the one before is taken, which the LEDC says by clearing DUTY_START a period or two after it is set (ESP-IDF's rule for the ESP32, the docs' [ESP32 peripherals](../../docs/targets/esp32.md#the-esp32s-peripherals)), so `Pwm.PulseMicroseconds` waits for it, and the program's own 20 ms delay comes on top. A sweep from 0 to 180 and back takes 7.2 s.

## Wiring

| Board | To |
|---|---|
| `18` (GPIO 18) | the servo's signal (orange) |
| `5V` | the servo's + (red) |
| `GND` | the servo's - (brown) |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 18 is a plain digital pad, which the LEDC reaches through the GPIO matrix. A real servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the board's `GND` too (its signal takes the ESP32's 3.3 V levels).

The example uses the portable API alone (`Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Servo.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Servo.dll -t esp32-devkitc
```

It takes **9.6 KB** of IRAM, where the code runs, and **1.9 KB** of DRAM (`build` says `iram 9.6 KB of 128 KB (7.5%), dram 1.9 KB of 320 KB (stack 16 KB reserved)`); the image is 11.4 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Servo.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32Servo.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), a whole sweep and back:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Servo.rom.bin --ms 7600
```

It prints the console lines, 600 ms apart, and the pulses as measured on the pin, `GPIO18 PWM 50.00 Hz, duty 5.00% (1000.06 us high)` up to `(2000.12 us high)` and down again, each time a period differs from the one before.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-servo` on `18`, `5V` and `GND`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:18`, `esp:5V`, `servo:PWM`: wokwi-boards' `esp32-devkit-c-v4/board.json` and Wokwi's part references) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32Servo.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
