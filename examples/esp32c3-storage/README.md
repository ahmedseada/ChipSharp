# esp32c3-storage

Counts the board's boots in its own flash: each start reads the count `Settings` keeps, adds one, keeps it again and prints it on the console, every 2 seconds:

```
boot 1
boot 1
```

Press **RST** and it says `boot 2`, then `boot 3`; the count stays when the power goes, and when the board is flashed again with this program. `Settings` (ChipSharp.Components) keeps its values in the last two 4 KB sectors of the flash the program leaves free (`ChipSharp.Hardware.Storage`: the SPI flash after the image, to the end of the board's 4 MB), so a bigger program never reaches them ([Storage](../../docs/hardware/storage.md)). Nothing needs wiring.

> **Not yet tried on a real board.** This example has not yet been tried on a real board. The board's blue LED on GPIO 8 is lit when the pin is low (RandomNerdTutorials' guide to the board: "active low"); this example does not use it.

## Wiring

| Board | To |
|---|---|
| the USB-C port | the PC, for the console lines: nothing else to wire |

The example uses the portable API alone (`Settings`, `Timing`, `Console`): for a Pico, build it with `-t pico`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32c3Storage.dll -t esp32c3-supermini
chipsharp flash bin\Release\net10.0\Esp32c3Storage.dll -t esp32c3-supermini
```

It takes **10.4 KB** of the 4 MB of flash (`build` says `iram 8.9 KB of 369.8 KB (2.4%), dram 10.9 KB of 379.8 KB (stack 16 KB reserved)`: the code through SRAM's instruction bus, the rest through its data bus, after the code's bytes there), and then where Storage's area is: `storage 4084 KB: SPI flash 0x3000-0x3fffff, erased 4096 bytes at a time`. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32c3Storage.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32c3Storage.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own flasher, `esp-rom` (its own client of the chip's ROM loader: no esptool, no Python), through the board's one USB-C port (the chip's own USB Serial/JTAG; the board has no USB-to-UART bridge, and Windows needs no driver for it). If it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT** (or hold BOOT while plugging the board in), and flash again; the program starts at the next reset. `--flasher esptool` writes it with esptool instead, the fallback (`chipsharp setup -t esp32c3-supermini --with-fallback` installs it). Flashing writes only the image's own sectors, so the count stays.

## What to expect on the board

1. Open the board's serial port in a terminal (any speed: it is the chip's own USB port). It prints `boot 1` (or more, if the flash had a count from before) every 2 seconds.
2. Press **RST**. The USB port goes away and comes back (some terminals reopen it by themselves); the line is now `boot 2`.
3. Unplug the board for a few seconds and plug it in again: `boot 3`.
4. Flash the example again: the count goes on (`boot 4`), as flashing leaves the last sectors alone.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its ESP32-C3, like the board, has not been checked against a real chip), twice with the same flash file, which keeps the simulated flash from one run to the next:

```
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Storage.rom.bin --ms 500 --flash-file boots.bin
chipsim esp32c3 chipsharp-output\esp32c3-supermini\Esp32c3Storage.rom.bin --ms 500 --flash-file boots.bin
```

The first run prints `flash: erased 4096 bytes at 0x003fe000`, the two writes of Settings' first record, and `USB: boot 1`; the second `flash: wrote 12 bytes at 0x003fe014` and `USB: boot 2`. Delete `boots.bin` to start again from `boot 1`.

## Wokwi

Wokwi has no part for the SuperMini; `diagram.json` here is the board alone, `board-esp32-c3-devkitm-1`, its serial monitor on the USB port. It has **not been tried in Wokwi**. To run the program in Wokwi, upload `Esp32c3Storage.bin` (not the `.rom.bin`): Wokwi's board puts an uploaded `.bin` at `0x10000` behind ESP-IDF's own bootloader, which accepts it (the count starts again with each simulation).
