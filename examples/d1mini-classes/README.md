# d1mini-classes

A two-lane traffic light on the WEMOS D1 Mini that shows what its heap is for: a record struct for each lane, a class for each signal, an iterator for the steps of a turn, a `List` of lanes, strings, and a button whose interrupt cuts a green short. It is the ESP32's `examples\esp32-classes` with the D1 Mini's pins.

## Wiring

| Board | To |
|---|---|
| `D1` (GPIO5), `D2` (GPIO4), `D5` (GPIO14) | lane 1's red, yellow and green LEDs' anodes, each through 220 ohm |
| `D6` (GPIO12), `D7` (GPIO13), `D0` (GPIO16) | lane 2's red, yellow and green |
| `D3` (GPIO0) | one leg of a push button |
| `G` (GND) | the LEDs' cathodes, the button's other leg |

`D3` is a strapping pin (low as the chip starts picks the download mode): do not hold the button while the board starts. The board pulls it up itself, and `Pull.Up` adds the pad's own. The board's LED (`D4`) is left alone; `D8` is a strapping pin the board pulls down; `TX` and `RX` are the console's.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniClasses.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniClasses.dll -t d1-mini
```

It takes **16.6 KB** of the flash, where the code runs (through the chip's flash cache), and **4.8 KB** of DRAM, and its 56 KB heap (`build` says `irom 16.6 KB of 960 KB (1.7%), dram 4.8 KB + heap 56 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniClasses.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000` (esptool's `elf2image --chip esp8266` writes the same bytes as two files, `-0x00000.bin` and `-0x10000.bin`). `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniClasses.bin --ms 16000 --input GPIO0=low@2500ms --input GPIO0=high@2700ms
```

The console says each second what the turn is and what the signal shows, and `turn 1 : green cut short` when the button is pressed at 2.5 s.

Wokwi has no ESP8266, so there is no `diagram.json` here.