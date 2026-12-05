# OLED, LED and TFT displays

## 5x7 font

`Font5x7` in `ChipSharp.Components` is the font the displays below write text in: ASCII `' '` to `'~'`, each a glyph
of 5 by 7 dots drawn from the HD44780's character ROM A00 (Hitachi ADE-207-272, table 4: the font `Lcd` shows), with
`'\'` and `'~'` drawn in its style where A00 has `¥` and `→`; any other char is `?`. A glyph is 5 column bytes, bit 0
the top dot: the layout of an SSD1306's memory.

```csharp
ReadOnlySpan<byte> h = Font5x7.Glyph('H');   // 0x7F, 0x08, 0x08, 0x08, 0x7F
byte bar = Font5x7.Column('H', 2);           // 0x08; 0 for columns 5 and up (the gap)
```

The table is 475 bytes of constant data (in flash, on an AVR too; in DRAM on the ESP32), and a program that writes no
text has none of it. Proven by the PC tests, which compare every glyph with a drawing of it and check that each lands in
the table as constant data, and by the OLED's runs in the simulators below, whose bus log has each glyph's columns as
the table has them; its 475 bytes are in the OLED's and the TFT's sizes below.

## OLED (SSD1306, SH1106)

A monochrome OLED of 128x64 or 128x32 pixels on I2C at 0x3C (0x3D): an SSD1306, or the SH1106 of most 1.3-inch modules
(`sh1106: true`): `Ssd1306` in `ChipSharp.Components`, a struct of 4 bytes, one for each panel. Text needs no buffer
(21 chars on each of 8 rows, glyphs straight from flash to the panel); a picture is drawn with `Frame` on a buffer of
the program's and sent with `Show`:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var oled = new Ssd1306(bus: 0);                      // 128x64 at 0x3C; new Ssd1306(0, height: 32, sh1106: true)
if (oled.Open())                                     // set up, cleared, on; false when nothing answers
{
    oled.Line(0, "Hello, OLED");                     // the whole row
    oled.Write(0, 2, 42);                            // a string, a span or an int from a column of a row
}

Span<byte> frame = stackalloc byte[1024];            // 128 bytes a page: 1024 for 128x64, 512 for 128x32
Frame.Line(frame, 128, 0, 0, 127, 63, on: true);
Frame.Text(frame, 128, 10, 28, "Hello");             // at any pixel
oled.Show(frame);
```

| Member | What it does |
|---|---|
| `new Ssd1306(bus, address = 0x3C, height = 64, sh1106 = false)` | The panel; sends nothing yet. Any height but 64 or 32 is no panel |
| `Open()` | Sends Adafruit's set-up (`Ssd1306.Init`), clears the panel, then turns it on: `true` when it answered |
| `Write(column, row, text)`, `Line(row, text)`, `Clear()` | Text as `Lcd` writes it: columns 0 to 20, rows 0 to 7 (0 to 3), cut off at the edge |
| `Show(frame)`, `Contrast(value)`, `Invert(on)`, `On(on)` | A whole picture; the brightness (0 to 255); inverse; the panel on or off |
| `Frame.Pixel`, `Get`, `Line`, `Rect`, `Text`, `Clear` | Drawing on a buffer, the page layout: bit y % 8 of byte (y / 8) × width + x; off-edge pixels are left alone |
| `Ssd1306.Init(height, commands)`, `Ssd1306.Window(x0, x1, page0, page1, sh1106, commands)` | The bytes it sends, for the tests and for drivers of their own |

Each I2C write is the address, 0x00 (commands) or 0x40 (data), then at most 32 bytes. The SH1106 has 132 columns
(shown from column 2) and no horizontal addressing, so it is written a page at a time after B0 + page, 02, 10; the
same set-up works on it, as U8g2's SH1106 driver relies on. On an Uno a 128x64 picture is half the RAM: use a 128x32
panel there (512 bytes), or text. The modules have a 3.3 V regulator, so they run on 3.3 V and 5 V boards. Chips: any
with I2C (not a goal on the STM8S103). Proven by the PC tests of its byte streams (both set-ups byte for byte, the
windows of both chips, the glyphs) and of `Frame`'s pixels; built for each chip below
(`tests/ChipSharp.Tests/Pico/DisplaySizeTests.cs`, held to these sizes); and end to end on the simulated Pico and Uno
(`DisplaySimulatorTests`, `UnoDisplayTests`) with the simulators' BMP280 model at 0x3C standing in for the panel (it takes
every byte written to it), so the bus log shows the drivers' writes byte for byte: the set-up in one write, the clear
(one window, 32 writes of 32 zeros), the panel turned on, each text's window from its column, a write of 6 bytes for
each glyph, a row cut off at its end; and on the Pico the SH1106 at 0x3D, 128x32, a page at a time, with the picture
`Frame` drew. No simulator shows the pixels: a board will be its first real run. What it adds to a program's flash, in
bytes, over the same program's own `I2c` calls, the font's 475 bytes in it:

| `Ssd1306` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| text (`Open`, `Line`, `Write` of a string and a number, `Contrast`, `Invert`, `On`, `Clear`) | 1652 | 3272 | 1840 | 1820 | 1796 | 1796 |
| a picture (`Open`, `Frame`'s `Line`, `Rect`, `Pixel` and `Text` on a 128x32 buffer, `Show`) | 2300 | 4218 | 2292 | 2244 | 2016 | 2016 |

No RAM of its own (the picture's 512 bytes are the program's); on the Uno a program with text has `string`'s type
information in RAM (46 bytes), and on the ESP32 the font and the set-up are in DRAM (660 bytes).

## LED matrix and 8-digit display (MAX7219)

A MAX7219 (or MAX7221) on SPI, or a chain of up to 8: the 8x8 matrix modules (the blue 4-in-1 "FC-16" boards; Parola
ones, as Wokwi's `wokwi-max7219-matrix` is by default) and the 8-digit 7-segment modules: `Max7219` in
`ChipSharp.Components`, a struct of 4 bytes:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 1_000_000, mode: 0);
var matrix = new Max7219(bus: 0, cs: 17, count: 4);  // LOAD on GPIO 17; layout: Max7219Layout.Fc16 (or Parola)
matrix.Open();                                       // test off, all digits, no decoding, brightness 7, blank, on
matrix.Text("Hi!");                                  // a char on each 8x8, from the left
var digits = new Max7219(bus: 0, cs: 16);
digits.Open();
digits.Number(-1234);                                // right-aligned on the 8 digits
```

| Member | What it does |
|---|---|
| `Open()`, `Clear()`, `Brightness(level)`, `On(on)` | Set up and on; every LED off; 0 to 15; shut down or on |
| `Row(device, row, bits)`, `Char(device, c)`, `Text(text)`, `Show(rows)` | Matrices: a row (bit 7 on the left), a char, a char a device, a picture of 8 bytes a device from the left |
| `Digit(position, value, point)`, `Write(position, segments)`, `Number(value)` | 7-segment (device 0, position 0 the rightmost): 0 to 15, raw `SevenSegment` bits, a number |
| `Max7219.Frame`, `Bits`, `Dots`, `Segments` | The bytes it sends: a chain's transfer, a row for the layout, a char's row, the 7-segment bits |

Each transfer is a 16-bit word for each chip, the first for the far end of the chain, no-ops (0x0000) for the chips
not written, LOAD high after it (datasheet 19-4452). Device 0 is the first of the chain: the rightmost on a 4-in-1
board, whose input is on its right. Digits use no decoding, so they show what `SevenSegment.Pattern` draws, hex letters
too. The MAX7219 is a 5 V part: at 5 V its inputs want 3.5 V, so a 3.3 V board is out of its specification (it mostly
works). Chips: any with SPI. Flash (see [above](i2c-spi-parts.md#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| A 4-in-1 matrix: `Open`, `Text("Hi!")` | 2,162 | 1,400 | 2,403 |
| An 8-digit module: `Open`, `Number(value)` | 1,742 | 864 | 1,563 |
| Both: `Open`, `Text`, `Number` | 3,138 | 1,972 | 3,477 |

`Text` has the font's 475 bytes in it, and the code of `string` (some 290 bytes of the Uno's flash and 42 of its RAM,
which `Text(ReadOnlySpan<char>)` alone does not bring). A chain's words go one at a time while LOAD is low, so no
buffer of 16 bytes is filled and checked. Proven by the PC tests of its byte streams (transfers with their
no-ops, the 7-segment bits of the datasheet's table 6, a char's rows on both layouts, a module made with `default`
touching no pin); and end to
end on the simulated Pico and Uno with the simulators' 74HC595 model's latch on LOAD, so that its outputs show the last
byte of each transfer, the data of the word for device 0, the chip nearest the board: `Open`'s set-up, a row of device 0
and of device 1 (whose transfer ends in a no-op), text, a number on the digits, the brightness, each as `Max7219.Frame`
works it out; and the pins' log shows LOAD low and high around each transfer. A board will be its first real run.

## 4-digit display (TM1637)

The TM1637 4-digit clock module, on two pins of its own, CLK and DIO (its own two-wire protocol, not I2C): `Tm1637` in
`ChipSharp.Components`, a struct of 3 bytes (the pins and the brightness):

```csharp
var display = new Tm1637(clk: 2, dio: 3);
display.Number(42);                                  // "  42"; Number(7, leadingZeros: true) is "0007"
display.Time(12, 34);                                // "12:34", the colon on (colon: false to blink it)
display.Brightness(2);                               // 0 to 7, or on: false
```

| Member | What it does |
|---|---|
| `Show(segments)`, `Number(value, leadingZeros)`, `Time(hours, minutes, colon)`, `Clear()` | Raw segments (bit 0 A to bit 6 G, bit 7 the colon on digit 1), a number, a time, blank: `true` when the chip answered |
| `Brightness(level, on = true)` | Sent now and with each update after |
| `Tm1637.Commands`, `Control`, `Digits` | The bytes it sends and the digits it works out |

An update is three frames, 0x40, then 0xC0 and the digits, then 0x88 + brightness (TM1637Display's), each byte least
significant bit first with an ACK clock. The lines are open drain: pulled low with `Pin.Low`, let go with
`Pin.Release`, never driven high. With 50 us waits an update takes about 10 ms, so an interrupt handler cannot
call it. With no chip answering, each method says `false` and the frames go out all the same. A 6-digit module wires
its digits 2, 1, 0, 5, 4, 3: give `Show` six bytes in that order. 3.3 V and 5 V both work. Chips: any with two free
pins, the STM8S103 too. Flash (see [above](i2c-spi-parts.md#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Number(value)` | 1,122 | 1,004 | 1,773 |
| `Number`, `Time`, `Brightness` | 1,592 | 1,260 | 2,177 |
| Every member | 1,924 | 1,496 | 2,790 |

`Number` and `Time` pack their 4 digits in a `uint` and work a number out in 16 bits (one that fits 4 digits does),
with no span and no 32-bit division. Proven by the PC tests of its bytes (the commands, brightness, numbers
with blanks, zeros, minus and dashes, times with the colon, the packed digits against `Digits`); and end to end on the simulated Pico and
Uno, where its frames are decoded from the pins' log (a start where DIO falls while CLK is high, a stop where it rises,
a bit at each rise of CLK, least significant first, the ACK clock after each byte): a number, a time with its colon, the
brightness alone and a negative number are the frames `Tm1637.Commands` gives, every ACK unanswered (no chip there, so
each method says false), and neither line is ever driven high. A board will be its first real run.

## Colour TFT (ST7735, ST7789, ILI9341)

A colour TFT on SPI with chip select, DC and maybe reset: an ILI9341 (240x320), an ST7789 (240x320, 240x240, 135x240)
or an ST7735 (128x160 red, black and green tabs, 128x128, 80x160): `Tft` in `ChipSharp.Components`, a struct of 12
bytes that draws straight on the panel, with no picture in RAM:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
var tft = new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.Ili9341, rotation: 1);   // 320x240
tft.Open();                                          // reset, Adafruit's set-up table, the rotation
tft.Fill(Tft.Black);
tft.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
tft.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);   // 6x8 cells times the scale (1 to 8)
```

| Member | What it does |
|---|---|
| `Open()`, `Width`, `Height` | Reset, set-up and rotation; the screen's size as the rotation turns it |
| `Fill(color)`, `Rect(x, y, w, h, color)`, `Pixel(x, y, color)`, `Line(x0, y0, x1, y1, color)` | RGB565 colours; what is off the screen is not drawn |
| `Write(x, y, text, color, background, scale = 1)` | A string, a span or an int, each char a cell of 6x8 pixels times the scale |
| `Tft.Rgb565`, `InitTable`, `Window`, `MemoryAccessFor`, `TextRow`, `WidthOf`, `HeightOf` | The colour and the bytes it sends |

`TftPanel` names the panels and carries their size, their offsets in the chip's memory (which change with the
rotation), BGR and inversion, as Adafruit's drivers have them. Each command goes with DC low and its parameters with
DC high; a drawing sets a window (CASET, RASET, RAMWR) and streams its pixels, 32 at a time from the stack. `Open`
waits 0.2 to 0.8 s (the tables' waits). Filling 240x320 is 153,600 bytes: 0.15 s at 10 MHz, more than 0.2 s at an
Uno's 8 MHz, where text and small rectangles suit. Most modules are 3.3 V logic with no level shifter: on an Uno put one
in, or series resistors. A module with no CS pin (some 240x240 ST7789s) takes `cs: -1` and SPI mode 3. Chips: any with
SPI and two or three free pins (not the STM8S103). Proven by the PC tests of its byte streams (each chip's table parsed
back to Adafruit's commands and waits, the windows with each panel's offsets in each rotation, MADCTL, RGB565, a text
row's pixels); built for each chip below (`DisplaySizeTests`); and end to end on the simulated Pico and Uno with an
ST7789: the pins' log shows the reset pulse, then chip select low around each command of the set-up table and MADCTL,
and around each drawing, with DC low for each command byte only (one for a command, three for a drawing's window), and
the simulators' 74HC595 model's latch on chip select shows the last byte of each transfer: each command's last
parameter (or the command), MADCTL's value, a rectangle's and a pixel's colour, a char's background; a drawing off the
screen sends nothing. No simulator shows the pixels: a board will be its first real run. What it adds to a program's
flash, in bytes, over the same program's own calls of `Spi`, `Pin` and `Timing` (an ILI9341 opened, filled, a
rectangle, a line, text at two scales, a number; the font's 475 bytes and the three set-up tables in it):

| `Tft` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| flash | 2400 | 6860 | 2808 | 2644 | 1980 | 1984 |

No RAM of its own; on the Uno a program with text has `string`'s type information in RAM (46 bytes) and the compiler's
table of the rotations' MADCTL is there too (4 bytes), and on the ESP32 the font and the tables are in DRAM (872
bytes).
