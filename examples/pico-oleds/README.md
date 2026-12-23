# pico-oleds

Two OLEDs on the Raspberry Pi Pico's I2C0, each for what it is good at. No heap: the pictures are buffers on the stack.

- A **2.42-inch SSD1309** (128x64, monochrome, `Ssd1309`) shows the seconds since the start and the chip's temperature as text, and a bar that grows with the seconds, drawn with `Frame`.
- A **1.5-inch SSD1327** (128x128, 16 greys, `Ssd1327`) shows the 16 greys as bars across the top (filled on the panel itself, with no buffer), a picture drawn with `Frame` and `Picture.Row` in one grey, and three lines of text in three greys.

The console (UART0, GPIO 0, 115200 baud) says which panels answered.

**Not yet tried on real panels.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | SSD1309 module | SSD1327 module |
|---|---|---|
| `3V3` (pin 36) | VCC | VCC |
| `GND` | GND | GND |
| `GP4` (pin 6), I2C0's SDA | SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL | SCL |
| `GP6` (pin 9) | RES | |
| `GP7` (pin 10) | | RES (if it has one) |

- The SSD1309 answers at 60 (SA0 low), the SSD1327 at 61 (SA0 high, as Adafruit's board is set): give one of them the other address with the resistor or pad on its back, as its seller's page shows, if both came at the same one.
- Many SSD1309 modules come set for SPI: their back has resistors that move them to I2C, and CS then goes to GND.
- The modules have their own regulators and pull-ups; 3.3 V is fine.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoOleds.dll -t pico
chipsharp flash bin\Release\net10.0\PicoOleds.dll -t pico
```

It takes 15.9 KB of the Pico's flash and 48 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), each panel's picture in a file at the end:

```
chipsim rp2040 chipsharp-output\pico\PicoOleds.uf2 --ms 2500 --adc temp=27C --i2c 0:60=ssd1309=mono.png --i2c 0:61=ssd1327=grey.png
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoOleds.uf2 --ms 2500 --adc temp=27C --i2c 0:60=ssd1309=mono.png --i2c 0:61=ssd1327=grey.png
```

It prints `UART0: SSD1309: ready`, `UART0: SSD1327: ready`, each panel's state (`SSD1309 0x3c on, contrast 127`), the rows of text the panels show (`SSD1327 0x3d row 13 (grey 15): |brightest            |`, `SSD1309 0x3c row 2: |up 0                 |`, then `up 1` and `up 2`), and where the pictures went.

More: [2.42-inch OLED (SSD1309)](../../docs/components/displays.md#242-inch-oled-ssd1309), [Greyscale OLED (SSD1327)](../../docs/components/displays.md#greyscale-oled-ssd1327).
