# esp32c5mini-blink

Blinks the ESP32-C5 Mini's own red LED on GPIO 23: half a second on, half a second off, with a delay loop. Nothing needs wiring.

The LED is wired from 3V3 through 1K to GPIO 23 (the board's schematic), so it is lit when the pin is low; a toggle does not mind. GPIO 23 is not on the Mini's headers, and nothing else is on it. The ESP32-C5-DevKitC-1 has no such LED (its one LED is a WS2812 on GPIO 27): [esp32c5-blink](../esp32c5-blink) blinks an LED of your own on GPIO 4 there, and on the Mini too. [The ESP32-C5's page](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini) has the Mini's section.

> **Not yet tried on a real board.** This example has not yet been tried on a real board: it has run in chipsim only (below).

## Wiring

| Board | To |
|---|---|
| GPIO 23 | the board's own red LED: nothing to wire |

The Mini brings out GPIO 0-12 and 15 on its two headers; `chipsharp check -t esp32c5-mini` leaves a program those, the LED's GPIO 23 and BOOT's GPIO 28. GPIO 2, 3 and 7 are strapping pins, read at reset.

The example uses the portable API alone (`Pin`, `Timing`): for a Pico, change the pin number and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini
```

It takes **2.1 KB** of the Mini's 4 MB of flash (`build` says `SRAM 2.3 KB of 369.4 KB (0.6%) (stack 16 KB reserved)`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c5MiniBlink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c5MiniBlink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x2000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c5-mini --with-fallback` installs it).

## What to expect on the board

The red LED blinks: half a second lit, half a second dark. The power LED stays lit. If the red LED stays dark, the program has not started: press **RST** once.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C5, like the board, has not been checked against a real chip):

```
chipsim esp32c5 chipsharp-output\esp32c5-mini\Esp32c5MiniBlink.rom.bin --ms 1600
```

It prints `GPIO23 low`, `GPIO23 high` at once, then a change every 500 ms (low is the LED lit).

## Wokwi

Wokwi has no part for the Mini; `diagram.json` here is the circuit on its ESP32-C5 board, `board-esp32-c5-devkitc-1`, with a red LED of its own between 3V3 and GPIO 23, lit when the pin is low as the Mini's is (Wokwi needs no resistors). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c5MiniBlink.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
