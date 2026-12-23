# pico-displays

Three small displays on the Raspberry Pi Pico, on one SPI bus, each for what it is good at (`Pcd8544`, `Gc9a01` and `Ssd1680` of `ChipSharp.Components`):

- the **Nokia 5110's LCD** (84x48) says how many seconds the program has run and how warm the chip is, as text, with no picture in RAM;
- a **round colour TFT** (240x240, a GC9A01) shows the seconds as a clock's hand, drawn straight on the panel;
- a **2.13-inch e-paper panel** (250x122, an SSD1680) keeps the temperature of the last ten minutes, and goes on showing it without power.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

The e-paper's picture is drawn in bands of 8 rows, in a buffer of 250 bytes: the Pico has the RAM for the whole of it (4000 bytes), an Uno has not, and in bands the same drawing does for both. While the panel flashes for its two seconds the loop goes on; then it is put to sleep.

With only one or two of the displays, leave the others' lines out of `Program.cs`. The LCD and the TFT never answer, so the program does not notice when they are missing; the e-paper's BUSY pin tells.

## Wiring

All three share the clock and the data, at 4 MHz, the most the Nokia's LCD takes:

| Pico | Nokia 5110 LCD | Round TFT | E-paper |
|---|---|---|---|
| `3V3` (pin 36) | VCC | VCC, BL | VCC |
| `GND` | GND | GND | GND |
| `GP18` (pin 24), SPI0's SCK | CLK | SCL (CLK) | CLK |
| `GP19` (pin 25), SPI0's TX | DIN | SDA (DIN) | DIN |
| chip select | CE: `GP17` (pin 22) | CS: `GP13` (pin 17) | CS: `GP9` (pin 12) |
| data/command | DC: `GP20` (pin 26) | DC: `GP14` (pin 19) | DC: `GP10` (pin 14) |
| reset | RST: `GP21` (pin 27) | RST: `GP15` (pin 20) | RST: `GP11` (pin 15) |
| busy | | | BUSY: `GP12` (pin 16) |

The Nokia LCD's backlight is a pin of its own (LIGHT or BL): its seller's page says whether it goes to 3V3 or GND. An LCD that is black all over, or empty, needs another contrast: `new Pcd8544(..., contrast: 51)`, five at a time.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoDisplays.dll -t pico
chipsharp flash bin\Release\net10.0\PicoDisplays.dll -t pico
```

It takes 14.7 KB of the Pico's flash and 28 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with all three displays, each one's picture in a file at the end:

```
chipsim rp2040 chipsharp-output\pico\PicoDisplays.uf2 --ms 8500 --adc temp=27C --spi 0=pcd8544@17,20,21=lcd.png --spi 0=gc9a01@13,14,15=dial.png --spi 0=ssd1680-213@9,10,11,12=paper.png
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoDisplays.uf2 --ms 8500 --adc temp=27C --spi 0=pcd8544@17,20,21=lcd.png --spi 0=gc9a01@13,14,15=dial.png --spi 0=ssd1680-213@9,10,11,12=paper.png
```

More: [Nokia 5110 LCD](../../docs/components/displays.md#nokia-5110-lcd-pcd8544), [E-paper](../../docs/components/displays.md#e-paper-ssd1680), [Round colour TFT](../../docs/components/displays.md#round-colour-tft-gc9a01).
