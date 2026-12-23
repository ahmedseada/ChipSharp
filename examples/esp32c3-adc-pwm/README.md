# esp32c3-adc-pwm

A potentiometer sets an LED's brightness: the chip reads the knob's voltage on GPIO 3 (ADC1's channel 3) and drives an LED on GPIO 10 with PWM at 1 kHz (`Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console:

```
knob 0.000 V, LED 0%
knob 1.649 V, LED 50%
knob 3.299 V, LED 100%
```

The C3's ADC reads 0 to 4095 on its nominal scale, 4.4 V at 4095 (12 dB, uncalibrated: [the ESP32-C3's page](../../docs/targets/esp32c3.md)), so the knob's 3.3 V reads about 3071: the program works out millivolts on that scale and lights the LED fully at 3.3 V. An uncalibrated chip can read some percent off; the program caps the LED at 100%. It is [pico-adc-pwm](../pico-adc-pwm) with this chip's pins and scale.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low"); this example uses an LED of its own.

## Wiring

| Board | To |
|---|---|
| `3` | the potentiometer's wiper (its middle leg) |
| `3V3` | one end of the potentiometer |
| `GND` | its other end |
| `10` | an LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the USB-C port | the PC, for the console lines |

GPIO 3 and GPIO 10 are plain pins, with nothing of the boot or the USB on them. GPIO 2, another analog input, is a strapping pin: a knob turned down would hold it low at reset, so the knob is on GPIO 3.

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board), and GPIO 0-4 for `Adc`; 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Adc`, `Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers and the scale and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3AdcPwm.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3AdcPwm.dll -t esp32c3-supermini
```

It takes **13.4 KB** of the 4 MB of flash (`build` says `iram 11.6 KB of 369.8 KB (3.1%), dram 13.7 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there; the `double` of `Pwm.Duty` brings the software floating point). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3AdcPwm.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3AdcPwm.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

## What to expect on the board

Open the board's serial port in a terminal (any speed: it is the chip's own USB port). Turn the knob: the LED goes from dark to fully lit, and a line comes for each 0.1 V it moves. With the knob all the way down the LED is off; all the way up, `LED 100%`.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip), the knob at 0 V, then 1.65 V at 100 ms, then 3.3 V at 300 ms:

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3AdcPwm.rom.bin --ms 400 --adc GPIO3=0V --adc GPIO3=1.65V@100ms --adc GPIO3=3.3V@300ms
```

It prints the three console lines above (`USB: knob 1.649 V, LED 50%`, ...) and, after each, the LED's PWM as measured on the pin: `GPIO10 PWM steady low`, then `GPIO10 PWM 1000.00 Hz, duty 49.98% (499.75 us high)`, then `duty 99.97%`.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number, with a potentiometer and an LED, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi**: it was written from the parts' pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3AdcPwm.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
