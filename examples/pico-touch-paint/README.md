# pico-touch-paint

Painting with a finger or a pen on a TFT module with a resistive touch screen, on the Raspberry Pi Pico: an ILI9341 display of 320x240 (`Tft` of `ChipSharp.Components`) and the XPT2046 behind its touch screen (`Xpt2046`), as the 2.4- to 3.2-inch modules have them. The harder the press, the bigger the dot. The bar at the top picks one of five colours, and its last field clears the picture.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

## The three marks

Every touch screen differs a little, so the program first asks for a press on each of three marks (`TouchCalibration.FromTaps`), and prints what it worked out:

```
map: left 285, right 3715, top 3932, bottom 78, swapped False
```

Write your own screen's numbers in `Program.cs`, in the line that is there for them, and it does not ask again.

## Wiring

The display and its touch controller have pins of their own on the module. The display takes 10 MHz and the touch controller 2 MHz at most, so each gets one of the Pico's two SPI buses:

| Pico | The module |
|---|---|
| `3V3` (pin 36) | VCC, and LED (the backlight) |
| `GND` | GND |
| `GP18` (pin 24), SPI0's SCK | SCK |
| `GP19` (pin 25), SPI0's TX | SDI (MOSI) |
| `GP17` (pin 22) | CS |
| `GP20` (pin 26) | DC |
| `GP21` (pin 27) | RESET |
| `GP10` (pin 14), SPI1's SCK | T_CLK |
| `GP11` (pin 15), SPI1's TX | T_DIN |
| `GP12` (pin 16), SPI1's RX | T_DO |
| `GP13` (pin 17) | T_CS |
| `GP14` (pin 19) | T_IRQ |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console line (**115200 baud**) |

The display's SDO (MISO) stays free: nothing reads it. The module's LED pin takes the backlight's whole current on some modules and has a transistor on others: its seller's page says which.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoTouchPaint.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTouchPaint.dll -t pico
```

It takes 10.9 KB of the Pico's flash and 24 bytes of its RAM, with no heap and no picture in RAM.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the three marks pressed one after another. The simulator has no ILI9341, so the picture is not shown, only what the touch controller measures:

```
chipsim rp2040 chipsharp-output\pico\PicoTouchPaint.uf2 --ms 2700 --spi 1=xpt2046@13,14=up,500/3600/400@650ms,up@850ms,3500/3610/400@1250ms,up@1450ms,3490/400/400@1850ms,up@2050ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTouchPaint.uf2 --ms 2700 --spi 1=xpt2046@13,14=up,500/3600/400@650ms,up@850ms,3500/3610/400@1250ms,up@1450ms,3490/400/400@1850ms,up@2050ms
```

It prints the map above.

More: [Touch screen](../../docs/components/i2c-spi-parts.md#touch-screen-xpt2046), [Colour TFT](../../docs/components/displays.md#colour-tft-st7735-st7789-ili9341).
