# esp32-lcd-clock

A clock: the date and the time on a 16x2 character LCD, once a second, its time from a DS1307 real-time clock.

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

The program reads the DS1307 once, at start-up, and starts the chip's own clock from it (`Clock.Start`): from then on `DateTime.Now` is that time plus what timer group 0's timer has counted since. A DS1307 that does not answer or does not run (a new one is halted) is set to a date to start from, and starts. The ESP32 has a heap, so `DateTime` and its format strings are used as on a PC; this is `examples/esp32c5-lcd-clock` with the ESP32's I2C pins (and so `examples/uno-lcd-clock` without the Uno's span). The console (UART0) says where the time came from.

## Wiring

| Board | To |
|---|---|
| `21` | SDA of the LCD backpack (address 39) and of the DS1307 (104) |
| `22` | SCL of both |
| `5V` | VCC of both (the DS1307 needs 4.5 to 5.5 V), with the modules' I2C pull-ups not to 5 V: a level shifter, or pull-ups to `3V3` (see below) |
| `GND` | GND of both |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 21 and 22 are the DevKitC's usual I2C pins (arduino-esp32's SDA and SCL), plain digital pads that I2C0 reaches through the GPIO matrix; `I2c.Open` turns their pull-ups on (weak: a module's own resistors are the bus's). The ESP32's pins take at most 3.3 V: a module whose I2C lines are pulled up to its 5 V supply needs a level shifter, or take one whose pull-ups go to `3V3`.

The example uses the portable API alone (`I2c`, `Clock`, `Timing`, `Lcd`, `Ds1307`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32LcdClock.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32LcdClock.dll -t esp32-devkitc
```

It takes **32.5 KB** of IRAM, where the code runs, and **4.5 KB** of DRAM beside the 256 KB heap (`build` says `iram 32.5 KB of 128 KB (25.4%), dram 4.5 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers`); the image is 36.4 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32LcdClock.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32LcdClock.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the console lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD and DS1307:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32LcdClock.rom.bin --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:00:00
```

It prints `UART0: The time from the DS1307: 2026-11-27 18:00:00` and the LCD's two lines each second (`LCD 0x27: |Fri 27 Nov 2026 |`, `LCD 0x27: |18:00:01        |`, ...). Without `@...` the simulated DS1307 starts from the PC's time; `ds1307@halted` is a new one, which the program sets to its date; without the LCD (`--i2c 0:39=...` left out) it says `No LCD answers at address 39: check its wiring.`

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-lcd1602` in I2C mode (`"pins": "i2c"`) and a `wokwi-ds1307`, both on `21` and `22`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:21`, `esp:5V`, `lcd:SDA`, `rtc:5V`: wokwi-boards' `esp32-devkit-c-v4/board.json` and Wokwi's part references) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32LcdClock.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
