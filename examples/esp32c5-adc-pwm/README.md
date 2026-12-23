# esp32c5-adc-pwm

A potentiometer sets an LED's brightness on the ESP32-C5-DevKitC-1: the chip reads the knob's voltage on GPIO 1 (ADC1's channel 0) and drives an LED on GPIO 4 with PWM at 1 kHz (`Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console:

```
knob 0.000 V, LED 0%
knob 1.649 V, LED 50%
knob 3.299 V, LED 100%
```

The C5's ADC reads 0 to 4095 on its nominal scale, 4.4 V at 4095 (12 dB, uncalibrated: [the ESP32-C5's page](../../docs/targets/esp32c5.md)), so the knob's 3.3 V reads about 3071: the program works out millivolts on that scale and lights the LED fully at 3.3 V. An uncalibrated chip can read some percent off; the program caps the LED at 100%. It is [pico-adc-pwm](../pico-adc-pwm) with this chip's pins and scale.

> **Not yet tried on a real board.** This example has not yet been tried on a real board: it has run in chipsim only (below).

## Wiring

| Board | To |
|---|---|
| `1` (GPIO 1) | the potentiometer's wiper (its middle leg) |
| `3V3` | one end of the potentiometer |
| `GND` (any) | its other end |
| `4` (GPIO 4) | an LED's anode (long leg), through a 220 ohm resistor |
| `GND` (any) | the LED's cathode |
| the USB-C port marked **USB** | the PC, for the console lines |

The board's pins are labelled by their GPIO number. GPIO 1 and GPIO 4 are plain pins the board leaves a program; GPIO 2 and 3, two more analog inputs, are strapping pins. Both are on the ESP32-C5 Mini's header too ([below](#on-the-esp32-c5-mini)). `chipsharp check` holds `Adc` to GPIO 1-6. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Adc`, `Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers and the scale and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-devkitc
chipsharp flash bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-devkitc
```

It takes **13.6 KB** of the 8 MB of flash (`build` says `SRAM 13.9 KB of 369.4 KB (3.8%) (stack 16 KB reserved)`; the `double` of `Pwm.Duty` brings the software floating point). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c5AdcPwm.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c5AdcPwm.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x2000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through either USB-C port of the board, the one marked **USB** (the chip's own USB Serial/JTAG) or the one marked **UART** (the bridge); `--port COM6` says which when both are plugged in. If it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**, and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c5-devkitc --with-fallback` installs it). Open the **USB** port's serial port in a terminal to read the console lines.

On the board: turn the knob, and the LED goes from dark to fully lit, with a line for each 0.1 V it moves. With the knob all the way down the LED is off; all the way up, `LED 100%`.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the knob at 0 V, then 1.65 V at 100 ms, then 3.3 V at 300 ms:

```
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5AdcPwm.rom.bin --ms 400 --adc GPIO1=0V --adc GPIO1=1.65V@100ms --adc GPIO1=3.3V@300ms
```

It prints the three console lines above (`USB: knob 1.649 V, LED 50%`, ...) and, after each, the LED's PWM as measured on the pin: `GPIO4 PWM steady low`, then `GPIO4 PWM 1000.00 Hz, duty 49.97% (499.69 us high)`, then `duty 99.97%`.

## Wokwi

Wokwi has a part for this board (`board-esp32-c5-devkitc-1`, marked beta), and `diagram.json` here is the circuit, with a potentiometer and an LED, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi**: it was written from the parts' pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c5AdcPwm.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.

## On the ESP32-C5 Mini

The same program runs on the ESP32-C5 Mini (`esp32c5-mini`, [its section](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini)): the knob's wiper on `IO1`, the LED on `IO4`, the potentiometer's ends on `3v3` and `GND`, all on the header with the USB-C port.

```
chipsharp build bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-mini
```

`build` says the same (`SRAM 13.9 KB of 369.4 KB (3.8%) (stack 16 KB reserved)`) and writes the images to `chipsharp-output\esp32c5-mini`; the image is 13.6 KB of the Mini's 4 MB. Its one USB-C port is the chip's USB Serial/JTAG: the console and the way to flash. If `flash` cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. In chipsim, `chipsim esp32c5 chipsharp-output\esp32c5-mini\Esp32c5AdcPwm.rom.bin` with the options above prints the same lines.
