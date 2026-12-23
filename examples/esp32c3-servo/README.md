# esp32c3-servo

A servo sweeps: its arm turns from 0 to 180 degrees and back, two degrees every 20 ms. A hobby servo reads the length of a pulse that comes 50 times a second (1 ms one end, 2 ms the other); `Pwm.Output(10, 50)` makes the pulses on the chip's LEDC and `Pwm.PulseMicroseconds` sets their length. Each 30 degrees go to the console with the pulse's length.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low").

## Wiring

| Board | To |
|---|---|
| `10` | the servo's signal (orange) |
| `5V` | its + (red) |
| `GND` | its - (brown) |

GPIO 10 is a plain pin, with nothing of the boot or the USB on it. A real servo may draw more current than a USB port gives while it moves: power it from its own 5 V then, its - to the board's GND too.

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pwm`, `Timing`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Servo.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3Servo.dll -t esp32c3-supermini
```

It takes **7.2 KB** of the 4 MB of flash (`build` says `iram 5.7 KB of 369.8 KB (1.5%), dram 7.5 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3Servo.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3Servo.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip):

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Servo.rom.bin --ms 4000
```

It prints the console lines and, for each pulse, `GPIO10 PWM 50.00 Hz, duty 5.00% (1001.00 us high)`, ... as measured on the pin.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number (its `RX` is GPIO 20 and its `TX` GPIO 21), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3Servo.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
