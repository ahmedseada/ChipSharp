# esp32-adc-pwm

A potentiometer sets an LED's brightness on the ESP32-DevKitC: the program reads the knob's voltage on an analog input (`Adc.Read`, 0 to 4095) and drives the LED with PWM (`Pwm.Output(23, 1000)`, `Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console:

```
knob 1.649 V, LED 50%
knob 2.999 V, LED 90%
knob 0.499 V, LED 15%
```

It is `examples/pico-adc-pwm` with the ESP32's pins. The ESP32 reads its analog inputs in 12 bits at 12 dB (about 3.3 V at the top); the volts come from `Adc.Volts`, which takes the chip's own calibration from its eFuses (each chip's reference differs, so the program does not work them out from the reading itself). The chip's LEDC makes the PWM on its own, at 1 kHz with 14 bits. No heap: numbers, and text printed straight away.

**Not yet tried on a real board**: built and run in ChipSharp's simulator (`chipsim esp32`) only.

## Wiring

| Board | To |
|---|---|
| `32` (GPIO 32) | the potentiometer's middle leg (the wiper) |
| `3V3` and `GND` | the potentiometer's two outer legs |
| `23` (GPIO 23) | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 32 is ADC1's channel 4: ADC1 is the converter a program that uses Wi-Fi can still read (ADC2, GPIO 4 and 25-27 here, is the radio's then). GPIO 23 is the LED pin of the other ESP32 examples, a plain digital pad that the LEDC reaches through the GPIO matrix. A 10 kOhm potentiometer is right; the ESP32's pins take at most 3.3 V, so its outer legs go to `3V3`, never `5V`. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Adc`, `Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32AdcPwm.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32AdcPwm.dll -t esp32-devkitc
```

It takes **17.0 KB** of IRAM, where the code runs, and **2.2 KB** of DRAM (`build` says `iram 17.0 KB of 128 KB (13.3%), dram 2.2 KB of 320 KB (stack 16 KB reserved)`: the calibration's and the duty's floating point are most of the code). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32AdcPwm.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32AdcPwm.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

On the board: turn the knob from one end to the other. The LED goes from off to fully on, and the console prints a line each time the voltage has moved 0.1 V or more since the last line, from `knob 0.0... V, LED 0%` near the `GND` end to about `knob 3.1... V, LED 100%` near the `3V3` end (the ESP32's ADC reads little difference in the last tenth of a volt).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the knob at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32AdcPwm.rom.bin --ms 900 --adc GPIO32=1.65V --adc GPIO32=3V@300ms --adc GPIO32=0.5V@600ms
```

```
[     4.209 ms] GPIO23 PWM 1000.00 Hz, duty 50.01% (500.12 us high)
[     4.274 ms] UART0: knob 1.649 V, LED 50%
[   300.000 ms] input: GPIO32 3.000 V (3723)
[   305.209 ms] GPIO23 PWM 1000.00 Hz, duty 90.92% (909.19 us high)
[   306.236 ms] UART0: knob 2.999 V, LED 90%
[   600.000 ms] input: GPIO32 0.500 V (620)
[   607.209 ms] GPIO23 PWM 1000.00 Hz, duty 15.14% (151.44 us high)
[   608.198 ms] UART0: knob 0.499 V, LED 15%
```

The PWM's duty follows the reading, and each new voltage is one console line.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-potentiometer` on `32`, `3V3` and `GND`, an LED on `23`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:32`, `esp:3V3`, `knob:SIG`: wokwi-boards' `esp32-devkit-c-v4/board.json` and Wokwi's part references) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32AdcPwm.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
