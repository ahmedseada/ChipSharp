# esp32c6-lcd-traffic-light

The owner's two-lane traffic light with an LCD (`PicoTrafficLightLcd`, in the final M3 style) **as it is on the Pico: only the pin numbers, the I2C bus and the header comment differ.** One set of three lights shows the active lane's light, a 7-segment display counts the whole turn down, a button cuts a green short, and the board's LED blinks once a second from the timer interrupt; the console says `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2`.

```
+----------------+
|Road 1   turn 8s|      the lane, and the seconds left in its whole turn
|green         4s|      the step, and its seconds left
+----------------+
```

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's status LED on GPIO 15 is probably lit when the pin is high (medium confidence: the board's sources show it only by example).

## Wiring

| Board | To | Why this pin |
|---|---|---|
| `21`, `22`, `23` | red, yellow and green LED anodes, each through 220 ohm | plain pins |
| `18` | one leg of a push button, the other to `3V3` (`Pull.Down`: no resistor) | a plain pin: a button held at reset on a strapping pin could pick another boot mode |
| `20` (SDA), `19` (SCL) | the LCD backpack's SDA and SCL (address 39, I2C bus 0), VCC to `5V`, GND to `GND` | the board's SDA and SCL labels |
| GPIO 15 | the board's own LED: the heartbeat | nothing to wire |
| `0`, `1`, `2`, `3`, `6`, `7`, `16` | 7-segment segments A to G (common cathode to `GND`), each through 220 ohm | 0 and 1: the 32 kHz crystal's pins, free; 6 and 7: JTAG's MTCK and MTDO, free while JTAG is on USB; 16: UART0's TX, unused here |
| `GND` | every LED's cathode, the display's common cathode | |

Left alone: 4, 5, 8 and 9 (strapping pins: 9 is BOOT, 8 the RGB LED).

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-9 and 14-23 on the SuperMini (12 and 13 are the USB port; the package has no 10, 11 or 24-30); 4, 5, 8, 9 and 15 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `I2c`, `[Interrupt]`, `Console`, `Lcd`, `SevenSegment`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6LcdTrafficLight.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6LcdTrafficLight.dll -t esp32c6-supermini
```

It takes **20.9 KB** of the 4 MB of flash (`build` says `SRAM 22.3 KB + heap 331 KB of 508.5 KB`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c6LcdTrafficLight.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c6LcdTrafficLight.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c6-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C6, like the board, has not been checked against a real chip):

```
chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6LcdTrafficLight.rom.bin --ms 16000 --i2c 0:39=lcd1602 --input GPIO18=high@2500ms --input GPIO18=low@2700ms
```

It prints the console lines (`USB: road : 1`, ...) and the LCD (`LCD 0x27: |Road 1   turn 8s|`, ...) with the button pressed at 2.5 s, during lane 1's green: the same lines and the same LCD text as the Pico version prints in its simulator.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C6 board, `board-esp32-c6-devkitc-1`, by GPIO number (its `TX` is GPIO 16), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has an LED of its own on 15). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c6LcdTrafficLight.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
