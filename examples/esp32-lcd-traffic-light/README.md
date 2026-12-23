# esp32-lcd-traffic-light

The owner's two-lane traffic light with an LCD (`PicoTrafficLightLcd`, in the final M3 style: a `List<Lane>`, `readonly record struct`s, a `Signal` class, a `Screen` for the LCD, a `Heartbeat` on the timer event, a `Button` on the pin event, a `Crossing` with an iterator over a `static readonly Step[]`, and a `SevenSegment` for the turn countdown) **as it is on the Pico: only the pin numbers, the I2C bus (0 here, 1 there) and the header comment differ** (it is `examples/esp32c5-lcd-traffic-light` with the ESP32's pins). It prints the same console lines and puts the same text on the LCD:

```
+----------------+
|Road 1   turn 8s|      the lane, and the seconds left in its whole turn
|green         4s|      the step, and its seconds left ("switching" in the pause before the next lane)
+----------------+
```

One set of three lights shows the active lane's light, one 7-segment display counts the whole turn down, a button cuts a green short, and an LED blinks once a second from the timer interrupt. The console (UART0) says `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2` when the button cuts a green.

## Wiring

| Board | To |
|---|---|
| `25`, `26`, `27` | red, yellow and green LED anodes, each through 220 ohm |
| `19` | one leg of a push button, the other to `3V3` (`Pull.Down`: no resistor) |
| `21` (SDA), `22` (SCL) | the LCD backpack's SDA and SCL (address 39, I2C bus 0), its VCC to `5V` (or `3V3` if the module works on it), its GND to `GND` |
| `23` | an LED's anode through 220 ohm: the heartbeat |
| `32`, `33`, `4`, `18`, `2`, `12`, `13` | 7-segment segments A, B, C, D, E, F, G (common cathode to `GND`), each through 220 ohm |
| `GND` | every LED's cathode, the display's common cathode |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. This program needs 14 pins, so three segments go on special pins, chosen so that nothing wired to them can change how the chip boots: GPIO 2 and 12 are strapping pins that are pulled down at reset (12 high would make the flash 1.8 V, 2 high would stop the download mode), and a segment from the pin to GND keeps them low, as they are at reset; GPIO 13 is JTAG's MTCK, free while no JTAG adapter is plugged in. Left alone: 0, 5 and 15 (strapping pins: 0 the Boot button, 15 pulled up), 1 and 3 (the console), 14 (JTAG's MTMS), 16 and 17 (a WROVER module's PSRAM) and the input-only 34-39. The button is to `3V3` with `Pull.Down`, as on the Pico, on a digital pad whose pull-down is the IO MUX's. A real LED or segment needs a resistor (220 ohm) in series; Wokwi does not. (A 5 V LCD module may need 5 V for good contrast; its I2C lines must then not be pulled up to 5 V, as the ESP32's pins take at most 3.3 V.)

The example uses the portable API alone (`Pin`, `Timing`, `I2c`, `[Interrupt]`, `Console`, `Lcd`, `SevenSegment`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32LcdTrafficLight.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32LcdTrafficLight.dll -t esp32-devkitc
```

It takes **27.4 KB** of IRAM, where the code runs, and **6.7 KB** of DRAM beside the 256 KB heap (`build` says `iram 27.4 KB of 128 KB (21.4%), dram 6.7 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers`); the image is 32.2 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32LcdTrafficLight.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32LcdTrafficLight.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s, during lane 1's green, for 15.5 s (the Pico's own simulation's run):

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32LcdTrafficLight.rom.bin --ms 15500 --i2c 0:39=lcd1602 --input GPIO19=high@2500ms --input GPIO19=low@2700ms
```

It prints the console lines (`UART0: road : 1`, ...) and the LCD (`LCD 0x27: |Road 1   turn 8s|`, ...): the same lines and the same LCD text as the Pico version prints in its simulator. GPIO 27 (green) goes low within 10 ms of the press and GPIO 26 (yellow) high; GPIO 23 changes every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the lights, the heartbeat, a common-cathode `wokwi-7segment`, a `wokwi-lcd1602` in I2C mode on `21` and `22`, and the button to `3V3`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:25`, `esp:3V3`, `turn:A`, `lcd:SDA`: wokwi-boards' `esp32-devkit-c-v4/board.json` and Wokwi's part references) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32LcdTrafficLight.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
