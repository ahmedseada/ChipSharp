# d1mini-serial

A command prompt on the WEMOS D1 Mini's console: type a command and press Enter. `on` and `off` set the LED's pin high and low (the D1 Mini's LED is lit when its pin is low, so `on` darkens it), `blink 200` blinks it from the timer event, `status` says what it does; anything else is answered with what was typed.

The console is UART0 (GPIO1 TX, GPIO3 RX), which the board's CH340 bridge puts on its USB port: open the serial port it shows in a terminal at 115200 baud, 8N1. What is typed is not echoed back: turn on the terminal's local echo to see it. The lines are strings and the commands a `Dictionary` of methods, so the program uses the heap (56 KB on the ESP8266). Nothing to wire: the LED is the board's own.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniSerial.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniSerial.dll -t d1-mini
```

It takes **23.5 KB** of the flash, where the code runs (through the chip's flash cache), and **6.6 KB** of DRAM, and its 56 KB heap (`build` says `irom 23.5 KB of 960 KB (2.4%), dram 6.6 KB + heap 56 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniSerial.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000` (esptool's `elf2image --chip esp8266` writes the same bytes as two files, `-0x00000.bin` and `-0x10000.bin`). `flash` writes it with esptool, `esptool --chip esp8266 -b 460800 write-flash 0x0 D1MiniSerial.bin`, through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. esptool puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), and resets it when it is done: the program starts then (or press **RST**). esptool is found through `CHIPSHARP_ESPTOOL`, the PATH, `D:\Tools\esptool\Scripts` (a Python venv) or `D:\Tools\esptool\esptool-windows-amd64` (Espressif's standalone release).

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

**Not yet tried on a real board**: the D1 Mini has not arrived. The program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniSerial.bin --ms 1000 --send "on\n@100ms" --send "blink 200\n@200ms" --send "status\n@500ms" --send "off\n@600ms" --send "hello world\n@700ms" --send "status\n@800ms"
```

It answers each line sent on the console, and the LED blinks every 200 ms between the `blink` and the `off`.

Wokwi has no ESP8266, so there is no `diagram.json` here.