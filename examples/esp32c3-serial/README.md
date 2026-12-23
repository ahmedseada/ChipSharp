# esp32c3-serial

A command prompt on the board's USB console, M3 style: type a command and press Enter.

| Command | What it does |
|---|---|
| `on` | switches the LED on (GPIO 8 low: the LED is lit when the pin is low) |
| `off` | switches it off (GPIO 8 high) |
| `blink 200` | blinks it, 200 ms on and 200 ms off, from the timer event, while the prompt waits for the next line |
| `status` | says what the LED does, and how many commands have come: `LED blinking, 3 commands` |
| anything else | is answered with what was typed: `you said: hello` |

The commands are a `Dictionary<string, Action<string>>` and the lines are strings: it uses the heap, which the C3 has 256 KB of. `Console.ReadLine` waits for a line ended by Enter and does not echo what is typed, so turn on the terminal's local echo to see it.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low").

## Wiring

| Board | To |
|---|---|
| GPIO 8 | the board's own blue LED: nothing to wire |
| the USB-C port | the PC: the console is the chip's USB Serial/JTAG port, which shows up as a serial port (COM6, `/dev/ttyACM0`); open it in any terminal (the baud rate does not matter) |

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-10, 20 and 21 on the SuperMini (18 and 19 are the USB port; 11-17 are the flash's and not on the board); 2, 8 and 9 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Serial.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3Serial.dll -t esp32c3-supermini
```

It takes **21.8 KB** of the 4 MB of flash (`build` says `iram 16.5 KB of 369.8 KB (4.5%), dram 23.1 KB + heap 266 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3Serial.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3Serial.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip):

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Serial.rom.bin --ms 700 --send USB="on\n@100ms" --send USB="blink 200\n@200ms" --send USB="status\n@500ms" --send USB="off\n@600ms"
```

It prints each line the console sends (`USB: > LED on`, `USB: > LED blinking every 200 ms`, ...) and GPIO 8 going low with `on`, toggling every 200 ms after `blink 200`, and settling high with `off`.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C3 board, `board-esp32-c3-devkitm-1`, by GPIO number (its `RX` is GPIO 20 and its `TX` GPIO 21), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has a blue LED of its own between 3V3 and GPIO 8, lit when the pin is low as the SuperMini's is). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c3Serial.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
