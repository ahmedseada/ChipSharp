# esp32s3-storage

Counts the ESP32-S3-DevKitC-1's boots: each start reads a number kept in the module's flash, adds one, keeps it again and prints it. Press **RST** (or unplug the board and plug it in again) and it says one more:

```
boot 1
kept in the flash's storage area (8176 KB): press RST to count again
```

`Settings` (ChipSharp.Components) keeps numbered values (`Settings.GetInt`, `Settings.SetInt`) in the last two 4 KB sectors of the flash's storage area, `ChipSharp.Hardware.Storage`: the module's flash after the program's image, to the end of its 8 MB (16 MB on the N16R8 board, below). Each `SetInt` adds a record after the last one, so the same sector is not erased at every boot, and a power cut in the middle loses nothing that was kept before ([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). The runtime writes the flash with the chip's ROM functions, as [the ESP32 family's flash](../../docs/hardware/storage.md#the-esp32-familys-flash) says. A new board, or one whose storage area held something else, starts at `boot 1`. The console is on both Micro-USB ports at once: the chip's own USB Serial/JTAG port (the one marked **USB**; the baud rate does not matter) and UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge).

**Not yet tried on a real board**: built, and booted twice from one flash file in Espressif's QEMU (below).

## Wiring

| Board | To |
|---|---|
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

Nothing else: the flash is the module's.

The example uses the portable API alone (`Settings`, `Storage`, `Console`): for a Pico, build it with `-t pico` (Settings keeps its sectors at the end of the Pico's flash).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-devkitc
```

It takes **13.6 KB** of code and **15.4 KB** of the 389.8 KB of SRAM1 in all, and says where the storage area is (`build` says `iram 13.6 KB of 389.8 KB (3.5%), dram 15.4 KB of 389.8 KB (stack 16 KB reserved)`, then `storage 8176 KB: SPI flash 0x4000-0x7fffff, erased 4096 bytes at a time`). `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3Storage.bin`, the **ESP-IDF app** (flash it at `0x10000` behind an ESP-IDF bootloader, and the area starts after it), and `Esp32s3Storage.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. `flash` writes the image only: what `Settings` kept stays, and a program flashed again counts on from it.

## On the board: the checklist

1. Open either port in a terminal (the one marked **UART** at **115200** baud), then press **RST**. The program prints `boot 1` (or a higher number, when this example ran on the board before) and the line about the storage area. On the **USB** port a terminal opened after the reset misses the lines before it: press **RST** with the terminal open.
2. Press **RST** again: `boot 2`. Again: `boot 3`.
3. Unplug the board, wait a few seconds, plug it in again and open the terminal (press **RST** if the first lines went by): the count goes on, so it was in the flash, not in RAM.
4. Flash the example again (`chipsharp flash ...` above), then open the terminal: the count still goes on, as `flash` writes the image only.

## In QEMU

chipsim's ESP32-S3 does not have the ROM's flash functions `Storage` calls, so the example runs in Espressif's QEMU, which `chipsharp setup -t esp32s3-devkitc --with-emulators` installs (`qemu-system-xtensa`, in ChipSharp's tools folder). QEMU's flash is a file of the module's 8 MB, which it writes back to, so two starts on the same file are two boots of one board. Make the file once, in this folder, in PowerShell: 8 MB of erased flash (255 in every byte) with the ROM-direct image at its start, where the chip's ROM looks:

```
$flash = [byte[]]((,255) * 8MB)
[IO.File]::ReadAllBytes("$PWD\chipsharp-output\esp32s3-devkitc\Esp32s3Storage.rom.bin").CopyTo($flash, 0)
[IO.File]::WriteAllBytes("$PWD\flash.bin", $flash)
```

Then boot it, and quit QEMU with Ctrl+A, then X:

```
qemu-system-xtensa -machine esp32s3 -nographic -drive file=flash.bin,if=mtd,format=raw
```

The chip's ROM loads the image and the program prints `boot 1` on UART0. Start the same command again: `boot 2`. A run of 2026-12-23, the ROM's lines left out:

```
boot 1
kept in the flash's storage area (8176 KB): press RST to count again
```

```
boot 2
kept in the flash's storage area (8176 KB): press RST to count again
```

Make the file again to start from `boot 1`.

There is no Wokwi circuit: there is nothing to wire, and what the example shows, the count kept from one start to the next, needs the flash kept between two starts, which QEMU's file does.

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have 16 MB of flash: build and flash with the board's own target, so that the storage area reaches the end of it.

```
chipsharp build bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-n16r8
```

`build` says `iram 13.6 KB of 389.8 KB (3.5%), dram 15.4 KB of 389.8 KB (stack 16 KB reserved)`, then `storage 16368 KB: SPI flash 0x4000-0xffffff, erased 4096 bytes at a time`: the program makes no objects, so the heap, which is in the PSRAM on this board, is not brought up. A program built for `esp32s3-devkitc` runs there too, but keeps its settings at the end of the first 8 MB, where an `esp32s3-n16r8` build does not look. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. In QEMU the same steps work with a 16 MB file (`16MB` in the first line, `chipsharp-output\esp32s3-n16r8` in the second): `boot 1`, then `boot 2`, `storage area (16368 KB)`.
