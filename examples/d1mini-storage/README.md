# d1mini-storage

Counts the WEMOS D1 Mini's boots: each start reads a number kept in the module's flash, adds one, keeps it again and prints it. Press **RST** (or unplug the board and plug it in again) and it says one more:

```
boot 1
kept in the flash's storage area (4016 KB): press RST to count again
```

`Settings` (ChipSharp.Components) keeps numbered values (`Settings.GetInt`, `Settings.SetInt`) in the last two 4 KB sectors of the flash's storage area, `ChipSharp.Hardware.Storage`: the module's flash after the program's code, to the end of its 4 MB. Each `SetInt` adds a record after the last one, so the same sector is not erased at every boot, and a power cut in the middle loses nothing that was kept before ([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). The runtime writes the flash with the ROM's own functions, the interrupts held off meanwhile: a sector's erase takes about 45 ms ([the ESP8266's flash](../../docs/hardware/storage.md#the-esp8266s-flash)). A new board, or one whose storage area held something else, starts at `boot 1`. Nothing to wire.

The example uses the portable API alone (`Settings`, `Storage`, `Console`): for a Pico, build it with `-t pico` (Settings keeps its sectors at the end of the Pico's flash).

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniStorage.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniStorage.dll -t d1-mini
```

It takes **12.1 KB** of the flash, where the code runs (through the chip's flash cache), and **1.9 KB** of DRAM, and says where the storage area is (`build` says `irom 12.1 KB of 960 KB (1.3%), dram 1.9 KB of 96 KB (stack 8 KB reserved)`, then `storage 4016 KB: SPI flash 0x14000-0x3fffff, erased 4096 bytes at a time`); the reset handler, the vectors and the code around the ROM's flash functions take about a KB of IRAM besides. `build` writes one file, `D1MiniStorage.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000`. `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed. `flash` writes the image only: what `Settings` kept stays, and a program flashed again counts on from it.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal); the ROM writes a line of its own at 74880 baud as it starts, before the program's console at 115200: a terminal at 115200 shows it as a few odd characters.

On the board, the checklist:

1. Open the board's port in a terminal at **115200** baud, then press **RST**: `boot 1` (or a higher number, when this example ran on the board before) and the line about the storage area. The terminal may reset the board as it opens the port (the bridge's DTR and RTS lines are the auto-reset circuit's): that is one boot more, and so a number more.
2. Press **RST** again: `boot 2`. Again: `boot 3`.
3. Unplug the board, wait a few seconds, plug it in again and open the terminal (press **RST** if the first lines went by): the count goes on, so it was in the flash, not in RAM.
4. Flash the example again (`chipsharp flash ...` above), then open the terminal: the count still goes on, as `flash` writes the image only.

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), twice with the same flash file, which keeps the simulated flash from one run to the next as the board keeps its flash through a reset:

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniStorage.bin --ms 500 --flash-file boots.bin
chipsim esp8266 chipsharp-output\d1-mini\D1MiniStorage.bin --ms 500 --flash-file boots.bin
```

The first run, on a new flash (no `boots.bin` yet):

```
[    46.648 ms] UART0 baud 115299
[    47.342 ms] UART0: boot 1
[    53.415 ms] UART0: kept in the flash's storage area (4016 KB): press RST to count again
[    53.425 ms] stopped: the program has finished: ...
```

The second, on the flash the first left:

```
[     0.500 ms] UART0 baud 115299
[     1.194 ms] UART0: boot 2
[     7.266 ms] UART0: kept in the flash's storage area (4016 KB): press RST to count again
[     7.277 ms] stopped: the program has finished: ...
```

The 46 ms before the first run's first line are `Settings` setting up its first sector on a new flash, most of it one sector's erase (45 ms in chipsim, as a W25Q32-class part takes it); the second run finds the sector set up and adds a record after the last. chipsim runs the ROM's flash functions as the ROM's code does them, and `--flash-file` writes the module's whole 4 MB to the file at the end of each run; at the start of the next, the image's own bytes come from the image, as `flash` writes it over the flash, so a program built again counts on too. Delete `boots.bin` to start again from `boot 1`.

Wokwi has no ESP8266, so there is no `diagram.json` here.
