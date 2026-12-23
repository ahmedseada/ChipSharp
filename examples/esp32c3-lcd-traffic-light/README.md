# esp32c3-lcd-traffic-light

The owner's two-lane traffic light with an LCD (`PicoTrafficLightLcd`, in the final M3 style) **as it is on the Pico but for its heartbeat LED: the pin numbers, the I2C bus and the header comment differ, and the board's own LED is the bus's SDA here, so the heartbeat (the timer event that blinks it) is left out.** One set of three lights shows the active lane's light, a 7-segment display counts the whole turn down, and a button cuts a green short; the console says `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2`.

```
+----------------+
|Road 1   turn 8s|      the lane, and the seconds left in its whole turn
|green         4s|      the step, and its seconds left
+----------------+
```

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low").

## Wiring

| Board | To | Why this pin |
|---|---|---|
| `0`, `1`, `3` | red, yellow and green LED anodes, each through 220 ohm | 0 and 1: the 32 kHz crystal's pins, free; none a strapping pin |
| `2` | one leg of a push button, the other to `3V3` (`Pull.Down`: no resistor) | a strapping pin, which a button to 3V3 leaves as the board holds it at reset unless it is pressed then (an LED to GND there could hold it low) |
| `8` (SDA), `9` (SCL) | the LCD backpack's SDA and SCL (address 39, I2C bus 0), VCC to `5V`, GND to `GND` | the board's SDA and SCL in Arduino's pin map; strapping pins the bus's pull-ups hold high at reset; 8 is the board's LED, 9 its BOOT button |
| `4`, `5`, `6`, `7`, `10`, `20`, `21` | 7-segment segments A to G (common cathode to `GND`), each through 220 ohm | 4 to 7: JTAG's pins, free while JTAG is on USB; 20 and 21: UART0's RX and TX, unused here |
| `GND` | every LED's cathode, the display's common cathode | |

13 pins: every GPIO the SuperMini brings out. Not wired: 18 and 19, the USB port.

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `I2c`, `[Interrupt]`, `Console`, `Lcd`, `SevenSegment`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3LcdTrafficLight.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3LcdTrafficLight.dll -t esp32c3-supermini
```

It takes **20.6 KB** of the 4 MB of flash (`build` says `iram 15.8 KB of 369.8 KB (4.3%), dram 21.9 KB + heap 266 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3LcdTrafficLight.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3LcdTrafficLight.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip):

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3LcdTrafficLight.rom.bin --ms 16000 --i2c 0:39=lcd1602 --input GPIO2=high@2500ms --input GPIO2=low@2700ms
```

It prints the console lines (`USB: road : 1`, ...) and the LCD (`LCD 0x27: |Road 1   turn 8s|`, ...) with the button pressed at 2.5 s, during lane 1's green: the same lines and the same LCD text as the Pico version prints in its simulator.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number (its `RX` is GPIO 20 and its `TX` GPIO 21), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3LcdTrafficLight.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
