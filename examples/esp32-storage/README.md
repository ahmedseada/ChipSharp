# esp32-storage

Counts the ESP32-DevKitC's boots: each start reads a number kept in the module's flash, adds one, keeps it again and prints it. Press **EN** (or unplug the board and plug it in again) and it says one more:

```
boot 1
kept in the flash's storage area (4076 KB): press EN to count again
```

`Settings` (ChipSharp.Components) keeps numbered values (`Settings.GetInt`, `Settings.SetInt`) in the last two 4 KB sectors of the flash's storage area, `ChipSharp.Hardware.Storage`: the module's flash after the program's image, to the end of its 4 MB. Each `SetInt` adds a record after the last one, so the same sector is not erased at every boot, and a power cut in the middle loses nothing that was kept before ([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). The runtime writes the flash with the chip's ROM functions, as [the ESP32 family's flash](../../docs/hardware/storage.md#the-esp32-familys-flash) says. A new board, or one whose storage area held something else, starts at `boot 1`.

**Not yet tried on a real board**: built, and booted twice from one flash file in Espressif's QEMU (below).

## Wiring

| Board | To |
|---|---|
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

Nothing else: the flash is the module's.

The example uses the portable API alone (`Settings`, `Storage`, `Console`): for a Pico, build it with `-t pico` (Settings keeps its sectors at the end of the Pico's flash).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Storage.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Storage.dll -t esp32-devkitc
```

It takes **12.9 KB** of IRAM, where the code runs, and **1.8 KB** of DRAM, and says where the storage area is (`build` says `iram 12.9 KB of 128 KB (10.0%), dram 1.8 KB of 320 KB (stack 16 KB reserved)`, then `storage 4076 KB: SPI flash 0x5000-0x3fffff, erased 4096 bytes at a time`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Storage.bin`, the **ESP-IDF app** (flash it at `0x10000` behind an ESP-IDF bootloader, and the area starts after it), and `Esp32Storage.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. `flash` writes the image only: what `Settings` kept stays, and a program flashed again counts on from it.

## On the board: the checklist

1. Open the board's port in a terminal at **115200** baud (PuTTY, the Arduino IDE's Serial Monitor), then press **EN**. After the ROM's own lines (`rst:0x1 (POWERON_RESET)...`, `load:...`, `entry ...`) the program prints `boot 1` (or a higher number, when this example ran on the board before) and the line about the storage area.
2. Press **EN** again: `boot 2`. Again: `boot 3`.
3. Unplug the board, wait a few seconds, plug it in again and open the terminal (press **EN** if the first lines went by): the count goes on, so it was in the flash, not in RAM.
4. Flash the example again (`chipsharp flash ...` above), then open the terminal: the count still goes on, as `flash` writes the image only.

The terminal may reset the board as it opens the port (the bridge's DTR and RTS lines are wired to **EN** and **Boot**): that is one boot more, and so a number more.

## In QEMU

chipsim's ESP32 does not have the ROM's flash functions `Storage` calls, so the example runs in Espressif's QEMU, which `chipsharp setup -t esp32-devkitc --with-emulators` installs (`qemu-system-xtensa`, in ChipSharp's tools folder). QEMU's flash is a file of the module's 4 MB, which it writes back to, so two starts on the same file are two boots of one board. Make the file once, in this folder, in PowerShell: 4 MB of erased flash (255 in every byte) with the ROM-direct image at 4096, where the chip's ROM looks:

```
$flash = [byte[]]((,255) * 4MB)
[IO.File]::ReadAllBytes("$PWD\chipsharp-output\esp32-devkitc\Esp32Storage.rom.bin").CopyTo($flash, 4096)
[IO.File]::WriteAllBytes("$PWD\flash.bin", $flash)
```

Then boot it, and quit QEMU with Ctrl+A, then X:

```
qemu-system-xtensa -machine esp32 -nographic -drive file=flash.bin,if=mtd,format=raw
```

The chip's ROM loads the image and the program prints `boot 1`. Start the same command again: `boot 2`. A run of 2026-12-23, the ROM's lines left out:

```
boot 1
kept in the flash's storage area (4076 KB): press EN to count again
```

```
boot 2
kept in the flash's storage area (4076 KB): press EN to count again
```

Make the file again to start from `boot 1`.

There is no Wokwi circuit: there is nothing to wire, and what the example shows, the count kept from one start to the next, needs the flash kept between two starts, which QEMU's file does.
