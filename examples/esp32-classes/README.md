# esp32-classes

A two-lane traffic light that shows what the heap is for, in the M3 style of `examples/pico-traffic-light-m3` (without its displays; an LCD comes with I2C): a `readonly record struct Lane` for each lane's pins, a `Signal` class for each lane's lights, an iterator (`yield return`) for the steps of a turn, a `List<Lane>` and a `List<Signal>`, interpolated strings, and a button whose `[Interrupt(Event.Pin)]` method cuts a green short. It is `examples/esp32c5-classes` with the ESP32's pins.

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

## Wiring

| Board | To |
|---|---|
| `25`, `26`, `27` | lane 1's red, yellow and green LEDs' anodes, each through a 220 ohm resistor (side by side on the header with `EN` and `5V`) |
| `21`, `22`, `23` | lane 2's red, yellow and green LEDs' anodes, the same (on the header with `TX` and `RX`) |
| `19` | one leg of a push button, the other to `GND` (`Pull.Up`: no resistor) |
| `GND` | every LED's cathode |
| the board's USB port | the PC, for the status lines (UART0 through the board's USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. The button is on GPIO 19, a digital pad, whose pull-up is the IO MUX's (25-27 are RTC pads, whose pulls are RTCIO's: no matter for outputs). A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Classes.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Classes.dll -t esp32-devkitc
```

It takes **19.5 KB** of IRAM, where the code runs, and **5.0 KB** of DRAM beside the 256 KB heap (`build` says `iram 19.5 KB of 128 KB (15.3%), dram 5.0 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers`); the image is 22.9 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Classes.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32Classes.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the status lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s, during lane 1's green:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Classes.rom.bin --ms 16000 --input GPIO19=low@2500ms --input GPIO19=high@2700ms
```

It prints the lines above (`UART0: turn 1   signal: green 4`, ...), a second apart, with GPIO 27 going low and GPIO 26 high within 10 ms of the press.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:25`, `esp:GND.1`, `esp:TX`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32Classes.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
