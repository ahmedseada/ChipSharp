# esp32-button

A push button toggles an LED on the ESP32-DevKitC: each press turns it on or off, through a pin interrupt, while `Main` does nothing at all.

`Pin.Input(19, Pull.Up)` turns the pad's pull-up on, so the pin is high until the button takes it to GND and the button needs no resistor; `Pin.WatchFalling(19)` starts the pin event, which runs the `[Interrupt(Event.Pin)]` method on each press. A real button bounces, so one press may toggle the LED more than once. The DevKitC has no LED a program can switch (its one LED is the power LED), so the LED is an external one.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23) | the LED's anode, through a 220 ohm resistor |
| `GND` | the LED's cathode |
| `19` (GPIO 19) | one leg of a push button |
| `GND` | the button's other leg |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. Both pins are on the header with `TX` and `RX`, each next to a `GND` pin. GPIO 19 is a digital pad, whose pull-up is the IO MUX's; the RTC pads (0, 2, 4, 12-15, 25-27, 32-39) take theirs in RTCIO instead (the IO MUX's do nothing there: ESP32 errata GPIO-3.6), which the runtime does too, and a button on 34, 35, 36 or 39 would need a resistor of its own. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `[Interrupt]`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Button.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Button.dll -t esp32-devkitc
```

It takes **4.1 KB** of IRAM, where the code runs, and **588 bytes** of DRAM (`build` says `iram 4.1 KB of 128 KB (3.2%), dram 588 bytes of 320 KB (stack 16 KB reserved)`); the image is 4.7 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Button.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32Button.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 200 ms and at 600 ms:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Button.rom.bin --ms 1600 --input GPIO19=low@200ms --input GPIO19=high@400ms --input GPIO19=low@600ms --input GPIO19=high@800ms
```

It prints `GPIO19 input pull-up`, then `GPIO23 high` when GPIO 19 goes low at 200 ms; the release at 400 ms does nothing, and the next press, at 600 ms, turns the LED off (`GPIO23 low`).

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:23`, `esp:19`, `esp:GND.2`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32Button.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
