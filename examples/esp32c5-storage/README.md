# esp32c5-storage

Counts the board's boots in its own flash: each start reads the count `Settings` keeps, adds one, keeps it again and prints it on the console, every 2 seconds:

```
boot 1
boot 1
```

Press **RESET** and it says `boot 2`, then `boot 3`; the count stays when the power goes, and when the board is flashed again with this program. `Settings` (ChipSharp.Components) keeps its values in the last two 4 KB sectors of the flash the program leaves free (`ChipSharp.Hardware.Storage`: the SPI flash after the image, to the end of the DevKitC-1's 8 MB, or the Mini's 4 MB), so a bigger program never reaches them ([Storage](../../docs/hardware/storage.md)). Nothing needs wiring.

> **Not yet tried on a real board.** This example has not yet been tried on a real board: it has run in chipsim only (below).

## Wiring

| Board | To |
|---|---|
| the USB-C port marked **USB** | the PC, for the console lines: nothing else to wire |

The example uses the portable API alone (`Settings`, `Timing`, `Console`): for a Pico, build it with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-devkitc
chipsharp flash bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-devkitc
```

It takes **10.2 KB** of the 8 MB of flash (`build` says `SRAM 10.7 KB of 369.4 KB (2.9%) (stack 16 KB reserved)`), and then where Storage's area is: `storage 8172 KB: SPI flash 0x5000-0x7fffff, erased 4096 bytes at a time`. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c5Storage.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c5Storage.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x2000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through either USB-C port of the board, the one marked **USB** (the chip's own USB Serial/JTAG) or the one marked **UART** (the bridge); `--port COM6` says which when both are plugged in. If it cannot connect, hold **BOOT**, press and release **RESET**, release **BOOT**, and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c5-devkitc --with-fallback` installs it). Flashing writes only the image's own sectors, so the count stays.

On the board:

1. Open the **USB** port's serial port in a terminal (any speed: it is the chip's own USB port). It prints `boot 1` (or more, if the flash had a count from before) every 2 seconds.
2. Press **RESET**. The USB port goes away and comes back (some terminals reopen it by themselves); the line is now `boot 2`.
3. Unplug the board for a few seconds and plug it in again: `boot 3`.
4. Flash the example again: the count goes on (`boot 4`), as flashing leaves the last sectors alone.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), twice with the same flash file, which keeps the simulated flash from one run to the next:

```
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5Storage.rom.bin --ms 500 --flash-file boots.bin
chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5Storage.rom.bin --ms 500 --flash-file boots.bin
```

The first run prints `flash: erased 4096 bytes at 0x007fe000`, the two writes of Settings' first record, and `USB: boot 1`; the second `flash: wrote 12 bytes at 0x007fe014` and `USB: boot 2`. Delete `boots.bin` to start again from `boot 1`.

## Wokwi

Wokwi has a part for this board (`board-esp32-c5-devkitc-1`, marked beta), and `diagram.json` here is the board alone, its serial monitor on the USB port. It has **not been tried in Wokwi**. To run the program in Wokwi, upload `Esp32c5Storage.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it (the count starts again with each simulation).

## On the ESP32-C5 Mini

The same program runs on the ESP32-C5 Mini (`esp32c5-mini`, [its section](../../docs/targets/esp32c5.md#the-esp32-c5-mini-esp32c5-mini)), with nothing to wire either:

```
chipsharp build bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-mini
chipsharp flash bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-mini
```

`build` says the same (`SRAM 10.7 KB of 369.4 KB (2.9%) (stack 16 KB reserved)`), and the area ends at the Mini's 4 MB: `storage 4076 KB: SPI flash 0x5000-0x3fffff, erased 4096 bytes at a time`. Its one USB-C port is the chip's USB Serial/JTAG: the console and the way to flash. If `flash` cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. In chipsim, `chipsim esp32c5 chipsharp-output\esp32c5-mini\Esp32c5Storage.rom.bin --ms 500 --flash-file boots-mini.bin`, twice, prints `boot 1`, then `boot 2` (Settings' sectors at `0x003fe000`).
