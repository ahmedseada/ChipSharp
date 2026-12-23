# esp32s3-servo

A servo sweeps on a PWM pin of the ESP32-S3-DevKitC-1: its arm turns from 0 to 180 degrees and back, two degrees every 20 ms. A hobby servo reads the length of a pulse that comes 50 times a second (`Pwm.Output(6, 50)`): `Pwm.PulseMicroseconds` gives 1000 us for 0 degrees, 1500 us for the middle and 2000 us for 180 degrees. The chip's LEDC makes the pulses on its own (a low-speed timer from the 40 MHz crystal at 13 bits: a step of 2.44 us). Every 30 degrees the console says where the servo is:

```
servo at 0 degrees: pulse 1000 us
servo at 30 degrees: pulse 1166 us
```

It is `examples/esp32c5-servo` as it is, the same C# and the same pin, but for the header comment. The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`). Open either in a terminal.

## Wiring

| Board | To |
|---|---|
| `6` (GPIO 6) | the servo's signal (orange) |
| `5V` | the servo's + (red) |
| `GND` | the servo's - (brown) |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 6 is the C5's servo pin, a plain pin here too, on the header that starts with `3V3`, `3V3`, `RST` (its `5V` and `GND` are its last two pins), which the LEDC reaches through the GPIO matrix. A real servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the board's `GND` too (its signal takes the S3's 3.3 V levels). A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-devkitc
```

It takes **9.0 KB** of code and **10.6 KB** of the 389.8 KB of SRAM1 in all (`build` says `iram 9.0 KB of 389.8 KB (2.3%), dram 10.6 KB of 389.8 KB (stack 16 KB reserved)`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 10.6 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3Servo.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3Servo.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3Servo.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), a whole sweep and back:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Servo.rom.bin --ms 3800
```

It prints the console lines (`USB: servo at 0 degrees: pulse 1000 us`, ..., 300 ms apart, and each on `UART0` too) and the pulses as measured on the pin, `GPIO6 PWM 50.00 Hz, duty 5.00% (1001.00 us high)` up to `(1999.50 us high)` and down again (13 bits: a step of 2.44 us), each time a period differs from the one before.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-servo` on `6`, `5V` and `GND`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:6`, `esp:5V`, `servo:PWM`: wokwi-boards' `esp32-s3-devkitc-1/board.json` and Wokwi's part references) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3Servo.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-n16r8
```

`build` says `iram 9.0 KB of 389.8 KB (2.3%), dram 10.6 KB of 389.8 KB (stack 16 KB reserved)`: as for the DevKitC-1: the program makes no objects, so the heap, which is in the PSRAM on this board, is not brought up, and chipsim runs this board's image as it runs the DevKitC-1's. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
