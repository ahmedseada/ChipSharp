# esp32s3-adc-pwm

A potentiometer sets an LED's brightness on the ESP32-S3-DevKitC-1: the program reads the knob's voltage on an analog input (`Adc.Read`, 0 to 4095) and drives the LED with PWM (`Pwm.Output(4, 1000)`, `Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console:

```
knob 1.649 V, LED 53%
knob 2.999 V, LED 96%
knob 0.499 V, LED 16%
```

It is `examples/pico-adc-pwm` with the S3's pins. The S3 reads its analog inputs in 12 bits at 12 dB, and 4095 is about 3.1 V there, so the LED is fully on a little before the knob's end (and 1.65 V is 53%, not half); the volts come from `Adc.Volts`, which takes the chip's own calibration (each chip's reference differs, so the program does not work them out from the reading itself). The chip's LEDC makes the PWM on its own, at 1 kHz. No heap: numbers, and text printed straight away. The console is on both Micro-USB ports at once: the chip's own USB Serial/JTAG port (the one marked **USB**; the baud rate does not matter) and UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge).

**Not yet tried on a real board**: built and run in ChipSharp's simulator (`chipsim esp32s3`) only.

## Wiring

| Board | To |
|---|---|
| `2` (GPIO 2) | the potentiometer's middle leg (the wiper) |
| `3V3` and `GND` | the potentiometer's two outer legs |
| `4` (GPIO 4) | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 2 is ADC1's channel 1: ADC1 (GPIO 1-10) is the converter a program that uses Wi-Fi can still read. GPIO 4 is the LED pin of the other ESP32-S3 examples, which the LEDC reaches through the GPIO matrix. A 10 kOhm potentiometer is right; the S3's pins take at most 3.3 V, so its outer legs go to `3V3`, never `5V`. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Adc`, `Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-devkitc
```

It takes **17.3 KB** of code and **19.2 KB** of the 389.8 KB of SRAM1 in all (`build` says `iram 17.3 KB of 389.8 KB (4.4%), dram 19.2 KB of 389.8 KB (stack 16 KB reserved)`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3AdcPwm.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3AdcPwm.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3AdcPwm.bin` at `0x10000` instead.

On the board: turn the knob from one end to the other. The LED goes from off to fully on (a little before the knob's end, at about 3.1 V), and the console prints a line each time the voltage has moved 0.1 V or more since the last line.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the knob at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3AdcPwm.rom.bin --ms 900 --adc GPIO2=1.65V --adc GPIO2=3V@300ms --adc GPIO2=0.5V@600ms
```

```
[     0.728 ms] USB: knob 1.649 V, LED 53%
[     2.142 ms] GPIO4 PWM 1000.00 Hz, duty 53.21% (532.12 us high)
[     2.291 ms] UART0: knob 1.649 V, LED 53%
[   300.000 ms] input: GPIO2 3.000 V (3962)
[   302.804 ms] USB: knob 2.999 V, LED 96%
[   304.142 ms] GPIO4 PWM 1000.00 Hz, duty 96.75% (967.50 us high)
[   304.368 ms] UART0: knob 2.999 V, LED 96%
[   600.000 ms] input: GPIO2 0.500 V (660)
[   604.879 ms] USB: knob 0.499 V, LED 16%
[   606.142 ms] GPIO4 PWM 1000.00 Hz, duty 16.11% (161.12 us high)
[   606.442 ms] UART0: knob 0.499 V, LED 16%
```

The PWM's duty follows the reading, and each new voltage is one console line, on both ports.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-potentiometer` on `2`, `3V3` and `GND`, an LED on `4`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:2`, `esp:3V3.1`, `knob:SIG`: wokwi-boards' `esp32-s3-devkitc-1/board.json` and Wokwi's part references) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3AdcPwm.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-n16r8
```

`build` says `iram 17.3 KB of 389.8 KB (4.4%), dram 19.2 KB of 389.8 KB (stack 16 KB reserved)`, as for the DevKitC-1: the program makes no objects, so the heap, which is in the PSRAM on this board, is not brought up. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone.
