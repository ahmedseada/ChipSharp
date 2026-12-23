# pico-tft-3wire

A colour TFT on three wires (chip select, clock and data, no DC pin) with a Raspberry Pi Pico: a knob's position as a bar and a number, with `Tft3Wire`. Everything is drawn straight on the panel, with no picture in RAM.

**Not yet tried on a real panel.** It is built, and run in the simulator, on the PC only.

## Which display

An ILI9341 of 240x320 pixels whose board can be set to the chip's 3-wire interface. Most modules may be fixed to four wires, and then `Tft` with a DC pin is the driver to use. Look for pins or jumpers named IM0 to IM3: they want IM0, IM2 and IM3 at 3.3 V and IM1 at GND. [Colour TFT on three wires](../../docs/components/displays.md#colour-tft-on-three-wires-st7735-st7789-ili9341) says more, and names a board that brings them out.

For an ST7789 or an ST7735 change `TftPanel.Ili9341` in `Program.cs`.

## Wiring

| Pico | Display, knob |
|---|---|
| `GP18` (pin 24), SPI0's SCK | SCK (CLK) |
| `GP19` (pin 25), SPI0's TX | SDI (MOSI) |
| `GP17` (pin 22) | CS |
| `GP21` (pin 27) | RST |
| `3V3` (pin 36) | the display's power as its board says, and one end of the knob (a potentiometer of 10 kOhm) |
| `GP26` (pin 31), ADC0 | the knob's middle pin |
| `GND` | GND, and the knob's other end |

The display's D/C and SDO (MISO) pins stay free: nothing is read from it, so one that is not there, or is set to four wires, goes unnoticed.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoTft3Wire.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTft3Wire.dll -t pico
```

It takes 9.3 KB of the Pico's flash and 32 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knob turned twice, and the picture in a file at the end:

```
chipsim rp2040 chipsharp-output\pico\PicoTft3Wire.uf2 --ms 4000 --adc 26=0.4V --adc 26=2.4V@2000ms --adc 26=1.6V@3000ms --spi 0=ili9341-3wire@17,21=screen.png
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTft3Wire.uf2 --ms 4000 --adc 26=0.4V --adc 26=2.4V@2000ms --adc 26=1.6V@3000ms --spi 0=ili9341-3wire@17,21=screen.png
```
