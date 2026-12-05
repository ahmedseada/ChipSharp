# d1mini-timer-blink

Blinks the WEMOS D1 Mini's LED from a timer interrupt, while Main prints how long the program has run.

`Timing.EveryMilliseconds(500)` starts the timer event: the chip runs the `[Interrupt(Event.Timer)]` method every 500 ms whatever Main does. Main prints once a second the uptime from a `Stopwatch`, from `DateTime.Now` and the toggles counted. The clock is the core's own count of its cycles (CCOUNT, 52 a microsecond), made 64 bits by the runtime. Nothing to wire: the LED is the board's own, and the text goes to the console on the USB port (115200 baud).

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniTimerBlink.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniTimerBlink.dll -t d1-mini
```

It takes **17.4 KB** of the flash, where the code runs (through the chip's flash cache), and **1.6 KB** of DRAM, and its 56 KB heap (the text of the numbers) (`build` says `irom 17.4 KB of 960 KB (1.8%), dram 1.6 KB + heap 56 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniTimerBlink.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000` (esptool's `elf2image --chip esp8266` writes the same bytes as two files, `-0x00000.bin` and `-0x10000.bin`). `flash` writes it with esptool, `esptool --chip esp8266 -b 460800 write-flash 0x0 D1MiniTimerBlink.bin`, through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. esptool puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), and resets it when it is done: the program starts then (or press **RST**). esptool is found through `CHIPSHARP_ESPTOOL`, the PATH, `D:\Tools\esptool\Scripts` (a Python venv) or `D:\Tools\esptool\esptool-windows-amd64` (Espressif's standalone release).

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

**Not yet tried on a real board**: the D1 Mini has not arrived. The program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniTimerBlink.bin --ms 3500
```

The LED changes every 500 ms, and the console says `uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles`, then 2 s and 4 toggles, then 3 s and 6.

Wokwi has no ESP8266, so there is no `diagram.json` here.