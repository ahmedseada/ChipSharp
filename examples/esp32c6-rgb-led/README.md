# esp32c6-rgb-led

The ESP32-C6 SuperMini's own RGB LED cycles colours: red, yellow, green, cyan, blue and magenta, half a second each, at an eighth of its brightness. The LED is the board's WS2812 on GPIO 8 (the board file's `RGB_LED`; arduino-esp32's variant for the board says `PIN_RGB_LED 8`), which takes its colour as 24 timed pulses that a plain pin cannot make: `Ws2812Pin` (ChipSharp.Components) makes them with one of the ESP32-C6's two RMT TX channels (`Bitstream` in ChipSharp.Hardware), at the WS2812B-V5's times (300 and 625 ns of a 1250 ns bit: 12, 25 and 50 ticks of the RMT's 40 MHz).

> **Not yet tried on a real board.** This example has not yet been tried on a real board: it has run in chipsim only (below).

## Wiring

| Board | To |
|---|---|
| GPIO 8 | the board's own WS2812 RGB LED: nothing to wire |

If red and green come out the other way round (yellow and cyan look right, red shows green), the board's LED takes its colours as red, green, blue: give `Ws2812Order.Rgb` as the third argument of `new Ws2812Pin(...)`. GPIO 8 is a strapping pin too (the ROM's download mode needs it high at reset); `chipsharp check` does not warn of it as a bit stream, the use the board means it for.

### A 16-LED ring instead

The same program drives a chain of your own. For a 16-LED WS2812 ring (a "NeoPixel" ring):

| Ring | Board |
|---|---|
| DIN (data in) | GPIO 2, through a 330 ohm resistor |
| 5V (or VCC) | 5V |
| GND | GND |

and change two numbers in `Program.cs`: `LedPin` to 2 and `LedCount` to 16. The six colours then turn round the ring, each LED one colour on from the one before. At an eighth of the brightness and two channels at most an LED, the ring draws under 100 mA, which the board's 5V pin (the USB port's) gives. The ring powered at 5 V wants a high on DIN of 3.5 V (0.7 × VDD), and the C6 gives 3.3 V: it usually works, and a level shifter (a 74AHCT125, say) makes it sure. GPIO 2 is a plain pin (not a strapping pin, not USB); `chipsharp check` refuses the pins a chain cannot be on (12 and 13 are the USB port's). The RMT has two TX channels, so the board's LED and the ring can both run: a `Ws2812Pin` each.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c6RgbLed.dll -t esp32c6-supermini
chipsharp flash bin\Release\net10.0\Esp32c6RgbLed.dll -t esp32c6-supermini
```

It takes **5.0 KB** of the 4 MB of flash (`build` says `SRAM 5.3 KB of 508.5 KB`); the program makes no objects. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c6RgbLed.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c6RgbLed.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c6-supermini --with-fallback` installs it). [The ESP32-C6's page](../../docs/targets/esp32c6.md) has the rest, and [Bit streams](../../docs/hardware/bitstream.md) how the RMT makes the pulses.

## In the simulator

chipsim runs it with its RMT driving GPIO 8; the simulator's WS2812 (`--pin GPIO8=ws2812`) decodes the pin's pulses back into the LED's colour (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C6, like the board, has not been checked against a real chip):

```
chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6RgbLed.rom.bin --ms 3200 --pin GPIO8=ws2812
```

```
[     0.359 ms] WS2812 GPIO8 bits: 0 is 313/938 ns, 1 is 625/625 ns
[     0.359 ms] WS2812 GPIO8 200000
[   500.713 ms] WS2812 GPIO8 202000
[  1001.067 ms] WS2812 GPIO8 002000
[  1501.421 ms] WS2812 GPIO8 002020
[  2001.774 ms] WS2812 GPIO8 000020
[  2502.128 ms] WS2812 GPIO8 200020
[  3002.482 ms] WS2812 GPIO8 200000
```

Each frame is the LED's red, green and blue: `20` is 255 at an eighth. Each bit is within the WS2812B-V5's times and the SK6812's (the device says so when one is not). chipsim's time goes in steps of 62.5 ns, so the RMT's 300 ns high shows as 313. `Esp32c6ExampleTests` checks it.

For the ring, `--pin GPIO2=ws2812` after the change: each frame is then 16 colours, the first LED's first, one colour on each half second.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is its ESP32-C6 board, `board-esp32-c6-devkitc-1`, alone: that board's own LED is an RGB LED on GPIO 8 too, so the program needs no wiring there either. It has **not been tried in Wokwi**: it was written from the part's description alone. To run the program in Wokwi, upload `Esp32c6RgbLed.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it.
