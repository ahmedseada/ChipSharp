# d1mini-blink

Blinks the WEMOS D1 Mini's own LED: half a second on, half a second off, with a delay loop.

The LED is the board's blue one, on GPIO2 (the pin marked `D4`), lit when the pin is low; `Pin.Toggle` flips it either way. Nothing to wire.

The example uses the portable API alone (`Pin`, `Timing`): for a Pico, change the pin number (to 25 for its own LED) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniBlink.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniBlink.dll -t d1-mini
```

It takes **4.1 KB** of the flash, where the code runs (through the chip's flash cache), and **672 bytes** of DRAM (`build` says `irom 4.1 KB of 960 KB (0.4%), dram 672 bytes of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniBlink.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000` (esptool's `elf2image --chip esp8266` writes the same bytes as two files, `-0x00000.bin` and `-0x10000.bin`). `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniBlink.bin --ms 1600
```

It prints `GPIO2 low` as the program starts, then `GPIO2 high` at once, and a change every 500 ms.

Wokwi has no ESP8266, so there is no `diagram.json` here.