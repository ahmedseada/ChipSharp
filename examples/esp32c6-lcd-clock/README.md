# esp32c6-lcd-clock

A clock: the date and the time on a 16x2 character LCD, once a second, its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program reads the DS1307 once, at start-up, and starts the chip's own clock from it (`Clock.Start`); a DS1307 that does not answer or does not run is set to a date to start from. The console says where the time came from.

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's status LED on GPIO 15 is probably lit when the pin is high (medium confidence: the board's sources show it only by example).

## Wiring

| Board | To |
|---|---|
| `20` (SDA) | the LCD backpack's and the DS1307 module's SDA (I2C bus 0; the LCD at address 39, the DS1307 at 104) |
| `19` (SCL) | their SCL |
| `5V` | their VCC |
| `GND` | their GND |

19 and 20 are the board's SDA and SCL labels; the GPIO matrix takes I2C to any pin, and `I2c.Open` turns the pins' pull-ups on. A module's I2C lines are pulled up to its supply, which must not be 5 V for the C6's 3.3 V pins: put a level shifter between them, or take modules whose pull-ups go to 3V3.

The board's pins are labelled by their GPIO number. `chipsharp check` leaves a program GPIO 0-9 and 14-23 on the SuperMini (12 and 13 are the USB port; the package has no 10, 11 or 24-30); 4, 5, 8, 9 and 15 are strapping pins, read at reset. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`I2c`, `Timing`, `Clock`, `Console`, `Lcd`, `Ds1307`): for a Pico, change the pin numbers and build with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6LcdClock.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6LcdClock.dll -t esp32c6-supermini
```

It takes **25.2 KB** of the 4 MB of flash (`build` says `SRAM 25.7 KB + heap 331 KB of 508.5 KB`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c6LcdClock.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c6LcdClock.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c6-supermini --with-fallback` installs it).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C6, like the board, has not been checked against a real chip):

```
chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6LcdClock.rom.bin --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:00:00 --ms 3500
```

It prints `USB: The time from the DS1307: 2026-11-27 18:00:00` and the LCD's two lines each second (`LCD 0x27: |Fri 27 Nov 2026 |`, `LCD 0x27: |18:00:01        |`, ...). Without `@...` the simulated DS1307 starts from the PC's time.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the circuit on its ESP32-C6 board, `board-esp32-c6-devkitc-1`, by GPIO number (its `TX` is GPIO 16), wired directly (Wokwi needs no resistors; that board's own LED is an RGB LED on GPIO 8, so the circuit has an LED of its own on 15). It has **not been tried in Wokwi**: it was written from the part's pin names alone, so a wire may need nudging. To run the program in Wokwi, upload `Esp32c6LcdClock.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
