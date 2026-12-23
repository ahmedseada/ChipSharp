# esp32s3-lcd-clock

A clock: the date and the time on a 16x2 character LCD, once a second, its time from a DS1307 real-time clock.

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

The program reads the DS1307 once, at start-up, and starts the chip's own clock from it (`Clock.Start`): from then on `DateTime.Now` is that time plus what SYSTIMER has counted since. A DS1307 that does not answer or does not run (a new one is halted) is set to a date to start from, and starts. The S3 has a heap, so `DateTime` and its format strings are used as on a PC; this is `examples/esp32c5-lcd-clock` as it is, the same C# and the same pins, but for its comments. The console says where the time came from. The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`). Open either in a terminal.

## Wiring

| Board | To |
|---|---|
| `4` | SDA of the LCD backpack (address 39) and of the DS1307 (104) |
| `5` | SCL of both |
| `5V` | VCC of both (the DS1307 needs 4.5 to 5.5 V), with the modules' I2C pull-ups not to 5 V: a level shifter, or pull-ups to `3V3` (see below) |
| `GND` | GND of both |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 4 and 5 are the C5's clock's pins, plain pins here too, the first two of the header that starts with `3V3`, `3V3`, `RST`, which I2C0 reaches through the GPIO matrix; `I2c.Open` turns their pull-ups on (weak: a module's own resistors are the bus's). The S3's pins take at most 3.3 V: a module whose I2C lines are pulled up to its 5 V supply needs a level shifter, or take one whose pull-ups go to `3V3`. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`I2c`, `Clock`, `Timing`, `Lcd`, `Ds1307`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-devkitc
```

It takes **31.1 KB** of code and **35.2 KB** of the 389.8 KB of SRAM1 in all, beside the 256 KB heap (`build` says `iram 31.1 KB of 389.8 KB (8.0%), dram 35.2 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 34.9 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3LcdClock.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3LcdClock.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3LcdClock.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD and DS1307:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3LcdClock.rom.bin --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:00:00
```

It prints `USB: The time from the DS1307: 2026-11-27 18:00:00` (and the same on `UART0`) and the LCD's two lines each second (`LCD 0x27: |Fri 27 Nov 2026 |`, `LCD 0x27: |18:00:01        |`, ...). Without `@...` the simulated DS1307 starts from the PC's time; `ds1307@halted` is a new one, which the program sets to its date; without the LCD (`--i2c 0:39=...` left out) it says `No LCD answers at address 39: check its wiring.`

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-lcd1602` in I2C mode (`"pins": "i2c"`) and a `wokwi-ds1307`, both on `4` and `5`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:4`, `esp:5V`, `lcd:SDA`, `rtc:5V`: wokwi-boards' `esp32-s3-devkitc-1/board.json` and Wokwi's part references) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3LcdClock.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-n16r8
```

`build` says `iram 30.8 KB of 389.8 KB (7.9%), dram 35.3 KB of 389.8 KB (stack 16 KB reserved), heap 8192 KB in psram (8192 KB)`: the heap is the board's 8 MB of PSRAM, which the program brings up as it starts (it stops with a fatal error that says so when the PSRAM does not answer), so SRAM1 keeps only the code, the constants, the variables and the stack, without the DevKitC-1's 256 KB heap. chipsim models a module without PSRAM, so it runs the DevKitC-1's image, not this one; the PSRAM's bring-up was checked in Espressif's QEMU with 8 MB of octal PSRAM. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
