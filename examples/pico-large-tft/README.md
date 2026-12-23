# pico-large-tft

A 3.5- or 4.0-inch colour TFT of 480x320 pixels on the Raspberry Pi Pico as a small instrument: the chip's own temperature as large digits, the lowest and the highest so far, and a graph of the last seven minutes, a column each second. Everything is drawn straight on the panel, with no picture in RAM (one would be 300 KB).

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

## Which display

Look at the label or the seller's page for the chip:

- **ST7796** (the 4.0-inch modules, some 3.5-inch ones): nothing to change.
- **ILI9488** (the red 3.5-inch modules): in `Program.cs` change `St7796` to `Ili9488` in the line `using Display = ...`. It draws at two thirds of the speed on the same bus, as this chip takes three bytes a pixel, not two.

If the colours are the wrong way round (a white screen where it should be black), the panel is an IPS one: `options: TftOptions.Inverted`. If red is blue, or text as in a mirror, see [What your module needs](../../docs/components/displays.md#colour-tfts-of-320x480-pixels-ili9488-st7796).

## Wiring

| Pico | Module |
|---|---|
| `GP18` (pin 24), SPI0's SCK | SCK |
| `GP19` (pin 25), SPI0's TX | SDI (MOSI) |
| `GP17` (pin 22) | CS |
| `GP20` (pin 26) | DC (RS) |
| `GP21` (pin 27) | RESET |
| `3V3` (pin 36), or `VBUS` (pin 40, 5 V) when the module says 5 V | VCC |
| `3V3` (pin 36) | LED |
| `GND` | GND |

SDO (MISO) and the touch screen's and the card's pins stay free.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLargeTft.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLargeTft.dll -t pico
```

It takes 12.0 KB of the Pico's flash and 28 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the chip warming up, and the picture in a file at the end:

```
chipsim rp2040 chipsharp-output\pico\PicoLargeTft.uf2 --ms 90000 --adc temp=20C --adc temp=24C@20000ms --adc temp=31C@50000ms --spi 0=st7796@17,20,21=screen.png
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoLargeTft.uf2 --ms 90000 --adc temp=20C --adc temp=24C@20000ms --adc temp=31C@50000ms --spi 0=st7796@17,20,21=screen.png
```

More: [Colour TFTs of 320x480 pixels](../../docs/components/displays.md#colour-tfts-of-320x480-pixels-ili9488-st7796).
