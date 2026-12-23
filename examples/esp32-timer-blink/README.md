# esp32-timer-blink

Blinks an LED from the timer event while `Main` prints how long the program has run, once a second:

```
ChipSharp on an ESP32: the LED blinks from the timer event
uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles
uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles
```

`Timing.EveryMilliseconds(500)` starts the timer; the chip runs the `[Interrupt(Event.Timer)]` method every 500 ms whatever `Main` is doing (it counts its toggles in a `volatile` field, which `Main` prints). The uptime is read from a `Stopwatch` and from `DateTime.Now` (which starts on 1 January 2000 unless `Clock.Start` gives a date): both come from timer group 0's 64-bit timer 0, which counts 8 ticks a microsecond from start-up; the timer event is its timer 1. `Stopwatch` and the printed text make objects, so this example uses the heap.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23) | the LED's anode, through a 220 ohm resistor |
| `GND` (the one next to `23`) | the LED's cathode |
| the board's USB port | the PC, to read the uptime in a terminal (UART0 through the board's USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 23 is next to a `GND` pin, at the end of the header with `TX` and `RX`. A real LED needs a resistor (220 ohm) in series; Wokwi does not. The DevKitC has no LED a program can switch (its one LED is the power LED), so the LED is an external one.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin number and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32TimerBlink.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32TimerBlink.dll -t esp32-devkitc
```

It takes **19.9 KB** of IRAM, where the code runs, and **2.0 KB** of DRAM beside the 256 KB heap (`build` says `iram 19.9 KB of 128 KB (15.6%), dram 2.0 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers`); the image is 21.2 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32TimerBlink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32TimerBlink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the uptime.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32TimerBlink.rom.bin --ms 3500
```

It prints GPIO 23 changing every 500 ms and `UART0: uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles` each second.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:23`, `esp:GND.2`, `esp:TX`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32TimerBlink.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
