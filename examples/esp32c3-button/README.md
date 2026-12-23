# esp32c3-button

The SuperMini's **BOOT** button toggles its blue LED: each press turns it on or off, through a pin interrupt, while `Main` does nothing at all. Nothing needs wiring.

BOOT is on GPIO 9, to GND; `Pin.Input(9, Pull.Up)` turns the pad's pull-up on, so the pin is high until the button takes it low, and `Pin.WatchFalling` starts the pin event. GPIO 9 is a strapping pin: held down at reset, BOOT starts the ROM's download mode instead of the program, which is what it is for; once the program runs it is a plain input. A real button bounces, so one press may toggle the LED more than once. The LED (GPIO 8) is lit when the pin is low: it starts lit, as `Pin.Output` drives the pin low, and the first press puts it out.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low").

## Wiring

| Board | To |
|---|---|
| GPIO 9 | the board's own BOOT button: nothing to wire |
| GPIO 8 | the board's own blue LED: nothing to wire |

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `[Interrupt]`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Button.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3Button.dll -t esp32c3-supermini
```

It takes **2.2 KB** of the 4 MB of flash (`build` says `iram 1.7 KB of 369.8 KB (0.5%), dram 2.4 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3Button.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3Button.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip):

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Button.rom.bin --ms 1600 --input GPIO9=low@200ms --input GPIO9=high@400ms
```

It prints `GPIO9 input pull-up`, then `GPIO8 high` when GPIO 9 goes low at 200 ms (the LED out); the release does nothing, and the next press (`--input GPIO9=low@600ms`) lights it again.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number (its `RX` is GPIO 20 and its `TX` GPIO 21), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has a blue LED of its own between 3V3 and GPIO 8, lit when the pin is low as the SuperMini's is). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3Button.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
