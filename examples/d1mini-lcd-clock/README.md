# d1mini-lcd-clock

A clock on the WEMOS D1 Mini: the date and the time on a 16x2 character LCD, once a second, its time from a DS1307 real-time clock.

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

The program reads the DS1307 once, at start-up, and starts the chip's own clock from it (`Clock.Start`): from then on `DateTime.Now` is that time plus what the CPU's cycle count has counted since. A DS1307 that does not answer or does not run (a new one is halted) is set to a date to start from, and starts. The console (UART0) says where the time came from. It is `examples/esp32-lcd-clock` with the D1 Mini's I2C pins. The ESP8266 has no I2C controller a program can use, so the runtime drives the bus in software on two pins (open drain, with the pads' pull-ups, 100 kHz here); it has a heap (56 KB), so `DateTime` and its format strings are used as on a PC.

## Wiring

| Board | To |
|---|---|
| `D2` (GPIO4) | SDA of the LCD backpack (address 39) and of the DS1307 (104) |
| `D1` (GPIO5) | SCL of both |
| `5V` | VCC of both (the DS1307 needs 4.5 to 5.5 V), with the modules' I2C pull-ups not to 5 V: a level shifter, or pull-ups to `3V3` (see below) |
| `G` | GND of both |
| the USB-C port | the PC, for the console lines (UART0 through the CH340, **115200 baud**) |

D2 and D1 are the D1 Mini's usual I2C pins (the board's page and the Arduino core say so), and neither is a strapping pin (D3, D4, D8) or the console's (TX, RX). `I2c.Open` turns their pull-ups on (weak: a module's own resistors are the bus's). The ESP8266's pins take at most 3.3 V: a module whose I2C lines are pulled up to its 5 V supply needs a level shifter, or take one whose pull-ups go to `3V3`.

The example uses the portable API alone (`I2c`, `Clock`, `Timing`, `Lcd`, `Ds1307`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniLcdClock.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniLcdClock.dll -t d1-mini
```

It takes **29.8 KB** of the flash, where the code runs (through the chip's flash cache), and **4.2 KB** of DRAM, and its 56 KB heap (`build` says `irom 29.8 KB of 960 KB (3.1%), dram 4.2 KB + heap 56 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. A `note:` about "a date or time written as text" comes first: ChipSharp writes dates as .NET's invariant culture does, which is what the LCD shows. `build` writes one file, `D1MiniLcdClock.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000`. `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

On the board: the console says `The time from the DS1307: 2026-...` (a DS1307 that keeps the time) or `No DS1307 running: the clock starts at 2026-11-27 18:00:00` (a new one, which the program sets and starts), and the LCD shows the date and a time that counts each second. Unplug the board and plug it in again: with the DS1307's battery in, the time goes on from where it was. Nothing on the LCD, with the console saying `No LCD answers at address 39: check its wiring.`, means SDA and SCL swapped, no pull-ups, or a backpack at another address (a PCF8574A's is 63: `Lcd.Open(Bus, LcdAddress.Pcf8574A)`). A blank LCD that answers wants its contrast turned on the backpack's potentiometer.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniLcdClock.bin --ms 500
```

chipsim's LCD and DS1307 plug into a chip's I2C controller, and the ESP8266's bus is software on two pins, so they cannot be put on it here ([the ESP8266 limits](../../docs/targets/esp8266.md#the-esp8266-limits)): the run shows the bus's two pins let go and pulled low as the program sends the LCD's address, nobody acknowledges, and the program says so and stops:

```
[     0.304 ms] GPIO4 low
[     0.310 ms] GPIO5 input pull-up
...
[     4.604 ms] UART0: No LCD answers at address 39: check its wiring.
[     4.614 ms] stopped: the program has finished: ...
```

The clock itself, the LCD's text and the DS1307's date, runs in chipsim on the other chips: `examples/esp32-lcd-clock` shows it with the same C#.

Wokwi has no ESP8266, so there is no `diagram.json` here.
