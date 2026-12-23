# esp32c3-timer-blink

Blinks the board's LED from the timer event, every 500 ms, while `Main` prints once a second how long the program has run: from a `Stopwatch`, from `DateTime.Now` (SYSTIMER's count) and from the timer event's own count of its ticks:

```
ChipSharp on an ESP32-C3: the LED blinks from the timer event
uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles
uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles
```

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low").

## Wiring

| Board | To |
|---|---|
| GPIO 8 | the board's own blue LED: nothing to wire |
| the USB-C port | the PC, for the uptime lines |

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`, `Stopwatch`, `DateTime`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3TimerBlink.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3TimerBlink.dll -t esp32c3-supermini
```

It takes **13.4 KB** of the 4 MB of flash (`build` says `iram 12.3 KB of 369.8 KB (3.3%), dram 13.9 KB + heap 266 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3TimerBlink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3TimerBlink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip):

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3TimerBlink.rom.bin --ms 2100
```

It prints the banner and `USB: uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles` each second, and GPIO 8 changing every 500 ms.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number (its `RX` is GPIO 20 and its `TX` GPIO 21), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has a blue LED of its own between 3V3 and GPIO 8, lit when the pin is low as the SuperMini's is). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3TimerBlink.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
