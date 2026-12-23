# d1mini-button

A button toggles the WEMOS D1 Mini's LED: each press turns it on or off, through a pin interrupt, while Main does nothing at all.

## Wiring

| Board | To |
|---|---|
| `D5` (GPIO14) | one leg of a push button |
| `G` (GND) | the button's other leg |

The button needs no resistor: `Pin.Input` with `Pull.Up` turns the pad's pull-up on, and `Pin.WatchFalling` runs the `[Interrupt(Event.Pin)]` method each time the pin goes low. The LED is the board's own on `D4` (GPIO2), lit when low. `D5` is no strapping pin (`D3`, `D4` and `D8` are: read as the chip starts) and not the console's (`TX`, `RX`); `D0` (GPIO16) cannot be watched, as the ESP8266 has no interrupt on it (`chipsharp check` says so). A real button bounces, so one press may toggle the LED more than once.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniButton.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniButton.dll -t d1-mini
```

It takes **4.9 KB** of the flash, where the code runs (through the chip's flash cache), and **916 bytes** of DRAM (`build` says `irom 4.9 KB of 960 KB (0.5%), dram 916 bytes of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniButton.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000` (esptool's `elf2image --chip esp8266` writes the same bytes as two files, `-0x00000.bin` and `-0x10000.bin`). `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniButton.bin --ms 1000 --input GPIO14=low@200ms --input GPIO14=high@400ms --input GPIO14=low@600ms --input GPIO14=high@800ms
```

The button is pressed at 200 ms and 600 ms: the LED (GPIO2) changes at each press, and not at the releases.

Wokwi has no ESP8266, so there is no `diagram.json` here.