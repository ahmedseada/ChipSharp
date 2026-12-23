# esp32s3-lcd-traffic-light

The owner's two-lane traffic light with an LCD (`PicoTrafficLightLcd`, in the final M3 style: a `List<Lane>`, `readonly record struct`s, a `Signal` class, a `Screen` for the LCD, a `Heartbeat` on the timer event, a `Button` on the pin event, a `Crossing` with an iterator over a `static readonly Step[]`, and a `SevenSegment` for the turn countdown) **as it is on the Pico: only the pin numbers, the I2C bus (0 here, 1 there) and the header comment differ** (it is `examples/esp32c5-lcd-traffic-light` with the S3's pins: the lights, the button and the LCD on the C5's own pins, the heartbeat and three segments moved). It prints the same console lines and puts the same text on the LCD:

```
+----------------+
|Road 1   turn 8s|      the lane, and the seconds left in its whole turn
|green         4s|      the step, and its seconds left ("switching" in the pause before the next lane)
+----------------+
```

One set of three lights shows the active lane's light, one 7-segment display counts the whole turn down, a button cuts a green short, and an LED blinks once a second from the timer interrupt. The console says `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2` when the button cuts a green. The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`). Open either in a terminal.

## Wiring

| Board | To |
|---|---|
| `6`, `8`, `9` | red, yellow and green LED anodes, each through 220 ohm |
| `10` | one leg of a push button, the other to `3V3` (`Pull.Down`: no resistor) |
| `4` (SDA), `5` (SCL) | the LCD backpack's SDA and SCL (address 39, I2C bus 0), its VCC to `5V` (or `3V3` if the module works on it), its GND to `GND` |
| `7` | an LED's anode through 220 ohm: the heartbeat |
| `15`, `16`, `17`, `18`, `11`, `12`, `13` | 7-segment segments A, B, C, D, E, F, G (common cathode to `GND`), each through 220 ohm |
| `GND` | every LED's cathode, the display's common cathode |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, for the console lines |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). The program needs 14 pins, and the safe ones are 20, so every one is a plain pin: no strapping pin, no JTAG pin, all on the header that starts with `3V3`, `3V3`, `RST` (which ends with `5V` and `GND`). The lights (6, 8, 9), the button (10) and the LCD (4, 5) keep the C5's pins; the heartbeat moves from the C5's 23 (which the S3 does not have) to 7, and the segments to 15-18 and 11-13 (the C5's 0, 1, 2, 3 and 24 are strapping pins, USB or missing here). The button is to `3V3` with `Pull.Down`, as on the Pico (every pad of the S3 has a pull-down). The board's own LED is an RGB LED on GPIO 38, not a pin to toggle, so the heartbeat is an LED of its own. (A 5 V LCD module may need 5 V for good contrast; its I2C lines must then not be pulled up to 5 V, as the S3's pins take at most 3.3 V.) A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `I2c`, `[Interrupt]`, `Console`, `Lcd`, `SevenSegment`): for a Pico, change the pin numbers (and the bus) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3LcdTrafficLight.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3LcdTrafficLight.dll -t esp32s3-devkitc
```

It takes **25.1 KB** of code and **31.3 KB** of the 389.8 KB of SRAM1 in all, beside the 256 KB heap (`build` says `iram 25.1 KB of 389.8 KB (6.5%), dram 31.3 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 29.9 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3LcdTrafficLight.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3LcdTrafficLight.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3LcdTrafficLight.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s, during lane 1's green, for 15.5 s (the Pico's own simulation's run):

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3LcdTrafficLight.rom.bin --ms 15500 --i2c 0:39=lcd1602 --input GPIO10=high@2500ms --input GPIO10=low@2700ms
```

It prints the console lines (`USB: road : 1`, ..., and each on `UART0` too) and the LCD (`LCD 0x27: |Road 1   turn 8s|`, ...): the same lines and the same LCD text as the Pico version prints in its simulator. GPIO 9 (green) goes low within 10 ms of the press and GPIO 8 (yellow) high; GPIO 7 changes every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the lights, the heartbeat, a common-cathode `wokwi-7segment`, a `wokwi-lcd1602` in I2C mode on `4` and `5`, and the button to `3V3`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`esp:6`, `esp:3V3.1`, `turn:A`, `lcd:SDA`: wokwi-boards' `esp32-s3-devkitc-1/board.json` and Wokwi's part references) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3LcdTrafficLight.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3LcdTrafficLight.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3LcdTrafficLight.dll -t esp32s3-n16r8
```

`build` says `iram 24.8 KB of 389.8 KB (6.4%), dram 31.4 KB of 389.8 KB (stack 16 KB reserved), heap 8192 KB in psram (8192 KB)`: the heap is the board's 8 MB of PSRAM, which the program brings up as it starts (it stops with a fatal error that says so when the PSRAM does not answer), so SRAM1 keeps only the code, the constants, the variables and the stack, without the DevKitC-1's 256 KB heap. chipsim models a module without PSRAM, so it runs the DevKitC-1's image, not this one; the PSRAM's bring-up was checked in Espressif's QEMU with 8 MB of octal PSRAM. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
