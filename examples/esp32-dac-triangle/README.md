# esp32-dac-triangle

A triangle wave on the ESP32-DevKitC's DAC1, GPIO 25: the voltage climbs from 0 V to 3.3 V in 255 steps, 2 ms each, then falls back the same way, over and over. `Dac.Output(25)` makes the pin a DAC output at 0 V, and `Dac.Write(25, step)` sets each step, 0 to 255: the DAC holds it on its own, at 3.3 V * step / 255, so the program only says when to take the next. A cycle takes 1.03 s (510 steps of 2 ms and the loop's own time). The console counts the cycles:

```
a triangle on GPIO 25: 0 V to 3.3 V and back, 2 ms a step
cycle 1
cycle 2
```

GPIO 25 (DAC1) and GPIO 26 (DAC2) are the ESP32's only DAC pins; `chipsharp check` refuses any other for `Dac` (see [Analog outputs](../../docs/hardware/dac.md)). The ESP32-S3, C3, C5 and C6 have no DAC.

## Wiring

| Board | To |
|---|---|
| `25` (GPIO 25) | a voltmeter's or an oscilloscope's input (its ground to `GND`); or an LED's anode, its cathode through 330 ohm to `GND`, which lights in the upper part of each ramp |
| the board's USB port | the PC, for the console lines (UART0 through the USB-to-UART bridge, **115200 baud**) |

The board's pins are labelled by their GPIO number. GPIO 25 is free on the DevKitC: not a strapping pin, nor the module's flash, nor JTAG's. A multimeter on DC shows the voltage go up and down about once a second; a slow multimeter shows less than the whole swing.

The example uses the portable API alone (`Dac`, `Timing`, `Console`): it builds for the STM32H743 too, with pin 4 (PA4) and 4095 as the highest step (`-t weact-h743`).

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32DacTriangle.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32DacTriangle.dll -t esp32-devkitc
```

It takes **6.2 KB** of IRAM, where the code runs, and **1.2 KB** of DRAM (`build` says `iram 6.2 KB of 128 KB (4.9%), dram 1.2 KB of 320 KB (stack 16 KB reserved)`); the image is 7.4 KB of the module's 4 MB of flash. `build` writes two ESP images: `Esp32DacTriangle.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32DacTriangle.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`) through the board's USB-to-UART bridge, as [esp32-blink](../esp32-blink/README.md) says, with esptool as the fallback (`--flasher esptool`); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Then open the same port at 115200 baud to read the console lines.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), two cycles:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32DacTriangle.rom.bin --ms 2100
```

chipsim's model of the ESP32's DACs prints each step as the pin's voltage, `GPIO25 DAC 0.000 V (step 0)` up to `GPIO25 DAC 3.300 V (step 255)` and down again, 2 ms apart, with the console's lines between them (see [DAC outputs in the simulators](../../docs/hardware/simulator.md#dac-outputs-in-the-simulators)). Espressif's QEMU has no DAC.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a `wokwi-led` from `25` to `GND`, and UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), nor is it known whether Wokwi models the ESP32's DAC: it was written from the parts' pin names alone.

To run the program in Wokwi, upload `Esp32DacTriangle.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."): Wokwi puts it at `0x10000`, behind ESP-IDF's own bootloader.

Not yet tried on a real board.
