# esp32s3-classes

A two-lane traffic light that shows what the heap is for, in the M3 style of `examples/pico-traffic-light-m3` (without its displays; an LCD comes with I2C): a `readonly record struct Lane` for each lane's pins, a `Signal` class for each lane's lights, an iterator (`yield return`) for the steps of a turn, a `List<Lane>` and a `List<Signal>`, interpolated strings, and a button whose `[Interrupt(Event.Pin)]` method cuts a green short. It is `examples/esp32c5-classes` with the S3's pins (lane 1 and the button on the C5's).

In each turn the lane goes green (4 s), yellow (1 s), red (2 s), and then the other lane's turn starts. The console says each second which turn it is and what the signal shows (turns 1, 3, ... are lane 1's, 2, 4, ... lane 2's); a press during a green ends it at once:

```
turn 1   signal: green 4
turn 1   signal: green 3
turn 1   signal: green 2
turn 1 : green cut short
turn 1   signal: yellow 1
turn 1   signal: red 2
turn 1   signal: red 1
turn 2   signal: green 4
```

The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`), and `Console.Read` takes the next byte of whichever has one. Open either in a terminal.

## Wiring

| Board | To |
|---|---|
| `4`, `5`, `6` | lane 1's red, yellow and green LEDs' anodes, each through a 220 ohm resistor |
| `10`, `11`, `12` | lane 2's red, yellow and green LEDs' anodes, the same |
| `9` | one leg of a push button, the other to `GND` (`Pull.Up`: no resistor) |
| `GND` | every LED's cathode |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the status lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). All seven are on the header that starts with `3V3`, `3V3`, `RST`, which ends with a `GND`; every pad of the S3 has a pull-up and a pull-down, so the button's pull is the pad's own. The board's own LED is an addressable RGB LED (a WS2812 on GPIO 38, or on GPIO 48 on v1.0 of the board), which wants timed 24-bit colors, not a high or low, so the LEDs are external ones. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Classes.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Classes.dll -t esp32s3-devkitc
```

It takes **17.9 KB** of code and **22.4 KB** of the 389.8 KB of SRAM1 in all, beside the 256 KB heap (`build` says `iram 17.9 KB of 389.8 KB (4.6%), dram 22.4 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 21.1 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3Classes.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3Classes.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3Classes.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s, during lane 1's green:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Classes.rom.bin --ms 16000 --input GPIO9=low@2500ms --input GPIO9=high@2700ms
```

It prints the lines above (`USB: turn 1   signal: green 4`, ..., and each on `UART0` too), a second apart, with GPIO 6 going low and GPIO 5 high within 10 ms of the press.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:4`, `esp:GND.1`, `esp:TX`: wokwi-boards' `esp32-s3-devkitc-1/board.json`) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3Classes.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3Classes.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Classes.dll -t esp32s3-n16r8
```

`build` says `iram 17.6 KB of 389.8 KB (4.5%), dram 22.5 KB of 389.8 KB (stack 16 KB reserved), heap 8192 KB in psram (8192 KB)`: the heap is the board's 8 MB of PSRAM, which the program brings up as it starts (it stops with a fatal error that says so when the PSRAM does not answer), so SRAM1 keeps only the code, the constants, the variables and the stack, without the DevKitC-1's 256 KB heap. chipsim models a module without PSRAM, so it runs the DevKitC-1's image, not this one; the PSRAM's bring-up was checked in Espressif's QEMU with 8 MB of octal PSRAM. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
