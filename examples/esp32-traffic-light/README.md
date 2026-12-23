# esp32-traffic-light

The CH32V003's and the STM8S103's traffic light on the ESP32-DevKitC, with LEDs only (no 7-segment display, no LCD): red, yellow and green lights, a pedestrian button that ends a green at once (the pin event), a heartbeat LED blinking once a second (the timer event), and on the console exactly what the Pico's, the Uno's, the STM8's, the CH32V003's and the ESP32-C5's LCD traffic lights print, line for line:

```
road : 1
    green 4
    green 3
    green 2
lane : 1 interrupted, move to lane 2
    yellow 1
    red 2
    red 1
road : 2
    green 4
    ...
```

Two lanes take turns on one set of lights: green 4 s, yellow 1 s, red 2 s while the pedestrians cross, then 1 s more before the other lane's green; a press during green goes to yellow, and the turn goes on with what is left of it. No heap: an enum and static classes, the steps a method's parameters, as in the Pico's heap-free traffic light (`examples/pico-traffic-light`) and the CH32V003's.

## Wiring

| Board | To |
|---|---|
| `25` | the red LED's anode, through a 220 ohm resistor |
| `26` | the yellow LED's anode, the same |
| `27` | the green LED's anode, the same |
| `23` | the heartbeat LED's anode, the same |
| `19` | a push button, to `GND` (`Pull.Up`: no resistor) |
| `GND` | every LED's cathode |
| the board's USB port | the PC, for the console lines (UART0 through the board's USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. The lights are side by side on the header with `EN` and `5V` (a `GND` is three pins further on), the heartbeat and the button on the other, each next to a `GND`; the button's GPIO 19 is a digital pad, whose pull-up is the IO MUX's. The DevKitC has no LED a program can switch (its one LED is the power LED), so the heartbeat is an LED of its own. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32TrafficLight.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32TrafficLight.dll -t esp32-devkitc
```

It takes **7.4 KB** of IRAM, where the code runs, and **816 bytes** of DRAM, with no heap (`build` says `iram 7.4 KB of 128 KB (5.8%), dram 816 bytes of 320 KB (stack 16 KB reserved)`); the image is 8.2 KB of the module's 4 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32TrafficLight.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32TrafficLight.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. Then open the same port in a terminal, at 115200 baud, to read the lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s, during lane 1's green, for 15.5 s (the Pico's own simulation's run):

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32TrafficLight.rom.bin --ms 15500 --input GPIO19=low@2500ms --input GPIO19=high@2700ms
```

GPIO 27 (green) goes low within 10 ms of the press and GPIO 26 (yellow) high; UART0's lines are the ones above, up to lane 1's next `    green 4`; GPIO 23 changes every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:25`, `esp:GND.1`, `esp:TX`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32TrafficLight.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
