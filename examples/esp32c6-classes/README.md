# esp32c6-classes

A two-lane traffic light that shows what the heap is for, in the M3 style of `examples/pico-traffic-light-m3` (without its displays): a `readonly record struct Lane` for each lane's pins, a `Signal` class for each lane's lights, an iterator (`yield return`) for the steps of a turn, a `List<Lane>` and a `List<Signal>`, interpolated strings, and the board's BOOT button, whose `[Interrupt(Event.Pin)]` method cuts a green short.

In each turn the lane goes green (4 s), yellow (1 s), red (2 s), and then the other lane's turn starts. The console (the USB Serial/JTAG port) says each second which turn it is and what the signal shows; a press during a green ends it at once:

```
turn 1   signal: green 4
turn 1   signal: green 3
turn 1 : green cut short
turn 1   signal: yellow 1
turn 1   signal: red 2
turn 1   signal: red 1
turn 2   signal: green 4
```

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's status LED on GPIO 15 is probably lit when the pin is high (medium confidence: the board's sources show it only by example).

## Wiring

| Board | To |
|---|---|
| `0`, `1`, `2` | lane 1's red, yellow and green LEDs' anodes, each through a 220 ohm resistor |
| `3`, `18`, `19` | lane 2's red, yellow and green LEDs' anodes, the same |
| GPIO 9 | the board's own BOOT button: nothing to wire |
| `GND` | every LED's cathode |
| the USB-C port | the PC, for the status lines |

0 and 1 are the 32 kHz crystal's pins, free as the board has none; none of the six is a strapping pin.

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-9 and 14-23 on the SuperMini (12 and 13 are the USB port; the package has no 10, 11 or 24-30); 4, 5, 8, 9 and 15 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6Classes.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6Classes.dll -t esp32c6-supermini
```

It takes **14.1 KB** of the 4 MB of flash (`build` says `SRAM 15.5 KB + heap 331 KB of 508.5 KB`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c6Classes.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c6Classes.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c6-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C6, like the board, has not been checked against a real chip):

```
chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6Classes.rom.bin --ms 16000 --input GPIO9=low@2500ms --input GPIO9=high@2700ms
```

It prints the lines above (`USB: turn 1   signal: green 4`, ...) with BOOT pressed at 2.5 s, during lane 1's green, and the lights' pins (`GPIO2 high`, ...).

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C6 board, `board-esp32-c6-devkitc-1`, by GPIO number (its `TX` is GPIO 16), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has an LED of its own on 15). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c6Classes.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
