# OLED, LED and TFT displays

## 5x7 font

`Font5x7` in `ChipSharp.Components` is the font the displays below write text in: ASCII `' '` to `'~'`, each a glyph
of 5 by 7 dots drawn from the HD44780's character ROM A00 (Hitachi ADE-207-272, table 4: the font `Lcd` shows), with
`'\'` and `'~'` drawn in its style where A00 has `¥` and `→`; any other char is `?`. A glyph is 5 column bytes, bit 0
the top dot: the layout of an SSD1306's memory.

```csharp
ReadOnlySpan<byte> h = Font5x7.Glyph('H');   // 127, 8, 8, 8, 127: the columns' dots, bit 0 the top
byte bar = Font5x7.Column('H', 2);           // 8 (bit 3); 0 for columns 5 and up (the gap)
```

The table is 475 bytes of constant data (in flash, on an AVR too; in DRAM on the ESP32), and a program that writes no
text has none of it. Proven by the PC tests, which compare every glyph with a drawing of it and check that each lands in
the table as constant data, and by the OLED's runs in the simulators below, whose bus log has each glyph's columns as
the table has them; its 475 bytes are in the OLED's and the TFT's sizes below.

## OLED (SSD1306, SH1106)

A monochrome OLED of 128x64 or 128x32 pixels on I2C at 60 (61 with SA0 high: `Ssd1306Address`): an SSD1306, or the SH1106 of most 1.3-inch modules
(`sh1106: true`): `Ssd1306` in `ChipSharp.Components`, a struct of 4 bytes, one for each panel. Text needs no buffer
(21 chars on each of 8 rows, glyphs straight from flash to the panel); a picture is drawn with `Frame` on a buffer of
the program's and sent with `Show`:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var oled = new Ssd1306(bus: 0);                      // 128x64, SA0 low; new Ssd1306(0, height: 32, sh1106: true)
if (oled.Open())                                     // set up, cleared, on; false when nothing answers
{
    oled.Line(0, "Hello, OLED");                     // the whole row
    oled.Write(0, 2, 42);                            // a string, a span or an int from a column of a row
}

Span<byte> frame = stackalloc byte[1024];            // 128 bytes a page: 1024 for 128x64, 512 for 128x32
Frame.Line(frame, 128, 0, 0, 127, 63, on: true);
Frame.Text(frame, 128, 10, 28, "Hello");             // at any pixel
Frame.Picture(frame, 128, 100, 28,                   // a picture drawn as text, 8 pixels a row
    Picture.Row("..####.."),
    Picture.Row(".#....#."),
    Picture.Row("#.#..#.#"),
    Picture.Row("#......#"),
    Picture.Row("#.#..#.#"),
    Picture.Row("#..##..#"),
    Picture.Row(".#....#."),
    Picture.Row("..####.."));
oled.Show(frame);
```

| Member | What it does |
|---|---|
| `new Ssd1306(bus, address = 60, height = 64, sh1106 = false)` | The panel; sends nothing yet. Any height but 64 or 32 is no panel |
| `new Ssd1306(bus, Ssd1306Address.Sa0High, height = 64, sh1106 = false)` | The same, the address by its SA0 pin's level (`Sa0Low`, `Sa0High`; [Names, not numbers](../hardware/names.md#i2c-parts-by-name)) |
| `Open()` | Sends Adafruit's set-up (`Ssd1306.Init`: Adafruit_SSD1306's values, BSD-3-Clause, in `Ssd1306Settings.cs` and THIRD-PARTY-NOTICES.txt), clears the panel, then turns it on: `true` when it answered |
| `Write(column, row, text)`, `Line(row, text)`, `Clear()` | Text as `Lcd` writes it: columns 0 to 20, rows 0 to 7 (0 to 3), cut off at the edge |
| `Show(frame)`, `Contrast(value)`, `Invert(on)`, `On(on)` | A whole picture; the brightness (0 to 255); inverse; the panel on or off |
| `Frame.Pixel`, `Get`, `Line`, `Rect`, `Text`, `Clear` | Drawing on a buffer, the page layout: bit y % 8 of byte (y / 8) × width + x; off-edge pixels are left alone |
| `Frame.Picture(frame, width, x, y, rows)` | A picture with its top left at x, y: rows of 8 pixels, bit 7 the leftmost, each drawn as text with `Picture.Row` ([Pictures drawn as text](../hardware/names.md#pictures-drawn-as-text)); its pixels set on or off as drawn |
| `Ssd1306.Init(height, commands)`, `Ssd1306.Window(x0, x1, page0, page1, sh1106, commands)` | The bytes it sends, for the tests and for drivers of their own |

Each I2C write is the address, a control byte (0 before commands, 64 before data), then at most 32 bytes. The SH1106 has 132 columns
(shown from column 2) and no horizontal addressing, so it is written a page at a time after B0 + page, 02, 10; the
same set-up works on it, as U8g2's SH1106 driver relies on. On an Uno a 128x64 picture is half the RAM: use a 128x32
panel there (512 bytes), or text. The modules have a 3.3 V regulator, so they run on 3.3 V and 5 V boards. Chips: any
with I2C (not a goal on the STM8S103). Proven by the PC tests of its byte streams (both set-ups byte for byte, the
windows of both chips, the glyphs) and of `Frame`'s pixels; built for each chip below
(`tests/ChipSharp.Tests/Pico/DisplaySizeTests.cs`, held to these sizes); and end to end on the simulated Pico and Uno
(`DisplaySimulatorTests`, `UnoDisplayTests`) with the simulators' BMP280 model at 60 standing in for the panel (it takes
every byte written to it), so the bus log shows the drivers' writes byte for byte: the set-up in one write, the clear
(one window, 32 writes of 32 zeros), the panel turned on, each text's window from its column, a write of 6 bytes for
each glyph, a row cut off at its end; and on the Pico the SH1106 at 61 (SA0 high), 128x32, a page at a time, with the picture
`Frame` drew. No simulator shows the pixels: a board will be its first real run. What it adds to a program's flash, in
bytes, over the same program's own `I2c` calls, the font's 475 bytes in it (this page's sizes are measured with the
programs in [tools/size-tables](../../tools/size-tables/measure.cs); those of the SSD1309, the SSD1327, the MAX7219, the
TM1637, the TM1638, the HT16K33, the bare 8x8 matrix and the APA102 were written again, as the first ones were not kept,
and their numbers moved for that reason too):

| `Ssd1306` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| text (`Open`, `Line`, `Write` of a string and a number, `Contrast`, `Invert`, `On`, `Clear`) | 1652 | 3272 | 1844 | 1824 | 1796 | 1796 |
| a picture (`Open`, `Frame`'s `Line`, `Rect`, `Pixel` and `Text` on a 128x32 buffer, `Show`) | 2308 | 4286 | 2300 | 2256 | 2028 | 2028 |

No RAM of its own (the picture's 512 bytes are the program's); on the Uno a program with text has `string`'s type
information in RAM (46 bytes), and on the ESP32 the font and the set-up are in DRAM (660 bytes).

## 2.42-inch OLED (SSD1309)

A monochrome OLED of 128x64 behind an SSD1309, the SSD1306's sibling for panels with a supply of their own (the 2.42-inch
and 1.54-inch modules), on I2C at 60 (61 with SA0 high: `Ssd1306Address`, the SSD1306's rule): `Ssd1309` in
`ChipSharp.Components`. It draws as `Ssd1306` does, with the same text, pictures and `Frame` (an `Ssd1306` inside does
the drawing); only its set-up differs, and it can pulse the module's RES pin, which these modules bring out with no reset
circuit of their own:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var oled = new Ssd1309(bus: 0, reset: 6);            // SA0 low; RES on GPIO 6 (-1: not wired)
if (oled.Open())                                     // RES pulsed, set up, cleared, on; false when nothing answers
{
    oled.Line(0, "Hello, SSD1309");
    oled.Write(0, 2, 42);
}
```

| Member | What it does |
|---|---|
| `new Ssd1309(bus, address = 60, reset = -1)`, `new Ssd1309(bus, Ssd1306Address.Sa0High, reset = -1)` | The panel and its RES pin; sends nothing yet |
| `Open()` | Pulses RES (1 ms low, then 1 ms), sends `Ssd1309.Init`, clears the panel, turns it on: `true` when it answered |
| `Write`, `Line`, `Clear`, `Show(frame)`, `Contrast`, `Invert`, `On` | As `Ssd1306`'s: 21 chars on each of 8 rows, a picture of 1024 bytes in `Frame`'s layout |
| `Ssd1309.Init(commands)` | The set-up it sends, for the tests |

The set-up is the SSD1309 datasheet's (Solomon Systech, rev. 1.1, tables 9-1 to 9-5): AE, D5 70, A8 3F, D3 00, 40, 20 00
(horizontal addressing, which the drawing uses), A1 and C8 (the picture the right way up, as on the SSD1306's modules),
DA 12, 81 7F, D9 22, DB 34, A4, A6, 2E; the reset values where the datasheet has them. Unlike the SSD1306's it has no 8D
(the charge pump): the SSD1309 has no such command, and its datasheet forbids any byte not in its table (note 1 of table
9-6). Many of these modules ship set for SPI: resistors on the back move them to I2C, as the seller's page shows, and CS
then goes to GND. They take 3.3 V to 5 V. Flash, what each adds to a program's flash, in bytes, over the same program's
own `I2c` calls (llvm-size of the .elf, text and data), with no RAM of its own; the font's 475 bytes in it:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Open`, `Line`, `Write` of a number, `Contrast` | 3,432 | 1,656 | 2,580 | 2,000 |

Proven so far: `Ssd1309.Init` runs on .NET; the simulated Pico runs the driver against a model of the chip written from the
datasheet (`--i2c 0:0x3c=ssd1309=screen.png`, tools/rp2040-sim/devices/oleds.mjs), which refuses any command outside the
SSD1309's table, prints each row of text it can read back with ChipSharp's font, and draws the panel into the file;
`examples/pico-oleds` runs there. A real panel will be its first real run.

## Greyscale OLED (SSD1327)

A 128x128 OLED in 16 greys behind an SSD1327 (the 1.5-inch modules, Adafruit's among them), on I2C at 60 or 61 (SA0:
`Ssd1306Address`; Adafruit's board is at 61): `Ssd1327` in `ChipSharp.Components`, a struct of 3 bytes. Text needs no
buffer (21 chars on each of 16 rows, each in any grey); rectangles in one grey are filled on the panel itself; a whole
picture comes from a buffer of the program's, in 16 greys (8192 bytes) or monochrome in one grey (2048 bytes, drawn with
`Frame`):

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var oled = new Ssd1327(bus: 0, Ssd1306Address.Sa0High);   // Adafruit's address
if (oled.Open())
{
    oled.Line(0, "Hello, grey");                     // grey 15, the brightest
    oled.Write(0, 2, "dim", level: 4);               // 0 (off) to 15
    oled.Rect(0, 100, 128, 12, 8);                   // a bar in grey 8, with no buffer
}

Span<byte> picture = stackalloc byte[Ssd1327.MonoFrameSize];   // 2048 bytes: 128x128, Frame's layout
Frame.Text(picture, Ssd1327.Width, 30, 60, "ChipSharp");
oled.ShowFrame(picture, level: 6);                   // its lit pixels in grey 6
```

| Member | What it does |
|---|---|
| `new Ssd1327(bus, address = 60, reset = -1)`, `new Ssd1327(bus, Ssd1306Address.Sa0High, reset = -1)` | The panel and its RES pin; sends nothing yet |
| `Open()` | Pulses RES when wired, sends `Ssd1327.Init` (Adafruit_SSD1327's set-up, BSD-3-Clause, in `Ssd1327Settings.cs` and THIRD-PARTY-NOTICES.txt), clears the panel, turns it on |
| `Write(column, row, text, level = 15)`, `Line(row, text, level = 15)`, `Clear()` | Text: columns 0 to 20, rows 0 to 15, its dots in a grey, the rest 0 |
| `Rect(x, y, width, height, level)` | A rectangle in one grey, on the panel itself; the columns go in pairs (two pixels a byte) |
| `Show(grey)`, `ShowFrame(frame, level = 15)` | A picture of 16 greys (`Ssd1327.Pixel`'s layout), or a monochrome `Frame` picture in one grey |
| `Contrast(value)`, `Invert(on)`, `On(on)` | The brightness of every grey (0 to 255), the greys turned round, the panel on or off |
| `Ssd1327.Pixel(grey, x, y, level)`, `Init`, `Window` | Drawing on a picture of 16 greys (byte y × 64 + x / 2, the even x in the high 4 bits); the bytes it sends |

Each I2C write is the address, the control byte (0 for commands, whose values are commands too; 64 for data), then at
most 32 bytes. The memory is 128 rows of 64 bytes, two pixels a byte (SSD1327 datasheet rev. 1.1, section 8.7); with
Adafruit's A0 51 a byte at y × 64 + x / 2 holds the pixel at x, y in its high 4 bits when x is even, as
Adafruit_GrayOLED draws. Whether another maker's module mounts its panel as Adafruit's does (else the picture is
mirrored) only a real panel shows. A picture of 16 greys is too big for an Uno's RAM; text, rectangles and `ShowFrame`
of a few pages are not. Flash, what each adds to a program's flash, in bytes, over the same program's own `I2c` calls
(llvm-size of the .elf, text and data), with no RAM of its own; the font's 475 bytes in it:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Open`, `Line` and `Write` in greys, `Rect` | 4,644 | 2,316 | 3,056 | 2,520 |

Proven so far: `Init`, `Window` and `Pixel` run on .NET; the simulated Pico runs the driver against a model of the chip
written from the datasheet (`--i2c 0:0x3d=ssd1327=screen.png`), which prints each row of text with its grey and draws the
greys into the file; `examples/pico-oleds` runs there.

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
var heart = new Max7219(bus: 0, cs: 15);
heart.Open();
heart.Show(                                          // a picture drawn as text, the rows from the top
    Picture.Row("........"),
    Picture.Row(".##..##."),
    Picture.Row("########"),
    Picture.Row("########"),
    Picture.Row(".######."),
    Picture.Row("..####.."),
    Picture.Row("...##..."),
    Picture.Row("........"));
```

| Member | What it does |
|---|---|
| `Open()`, `Clear()`, `Brightness(level)`, `On(on)` | Set up and on; every LED off; 0 to 15; shut down or on |
| `Row(device, row, bits)`, `Char(device, c)`, `Text(text)`, `Show(rows)` | Matrices: a row (bit 7 on the left), a char, a char a device, a picture of 8 bytes a device from the left: a span, or the rows one by one, each drawn as text with `Picture.Row` |
| `Digit(position, value, point)`, `Write(position, segments)`, `Number(value)` | 7-segment (device 0, position 0 the rightmost): 0 to 15, raw `SevenSegment` bits, a number |
| `Max7219.Frame`, `Bits`, `Dots`, `Segments` | The bytes it sends: a chain's transfer, a row for the layout, a char's row, the 7-segment bits |

Each transfer is a 16-bit word for each chip, the first for the far end of the chain, no-ops (a word of 0) for the chips
not written, LOAD high after it (datasheet 19-4452). Device 0 is the first of the chain: the rightmost on a 4-in-1
board, whose input is on its right. Digits use no decoding, so they show what `SevenSegment.Pattern` draws, hex letters
too. The MAX7219 is a 5 V part: at 5 V its inputs want 3.5 V, so a 3.3 V board is out of its specification (it mostly
works). Chips: any with SPI. Flash (see [above](i2c-spi-parts.md#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| A 4-in-1 matrix: `Open`, `Text("Hi!")` | 2,156 | 1,408 | 2,375 |
| An 8-digit module: `Open`, `Number(value)` | 1,744 | 868 | 1,565 |
| Both: `Open`, `Text`, `Number` | 3,266 | 1,872 | 3,501 |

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

An update is three frames, 64 (data, the address going up), then 192 (digit 0's address) and the digits, then 136 +
brightness (the display on; TM1637Display's), each byte least significant bit first with an ACK clock. The lines are
open drain: pulled low with `Pin.Low`, let go with `Pin.Release`, never driven high. With 50 us waits an update takes
about 10 ms, so an interrupt handler cannot call it. With no chip answering, each method says `false` and the frames go
out all the same. A 6-digit module wires its digits 2, 1, 0, 5, 4, 3: give `Show` six bytes in that order. 3.3 V and 5 V
both work. Chips: any with two free pins, the STM8S103 too. Flash (see
[above](i2c-spi-parts.md#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Number(value)` | 1,432 | 1,084 | 1,822 |
| `Number`, `Time`, `Brightness` | 1,804 | 1,316 | 2,268 |
| Every member | 2,114 | 2,736 | 2,831 |

`Number` and `Time` pack their 4 digits in a `uint` and work a number out in 16 bits (one that fits 4 digits does),
with no span and no 32-bit division. Proven by the PC tests of its bytes (the commands, brightness, numbers
with blanks, zeros, minus and dashes, times with the colon, the packed digits against `Digits`); and end to end on the simulated Pico and
Uno, where its frames are decoded from the pins' log (a start where DIO falls while CLK is high, a stop where it rises,
a bit at each rise of CLK, least significant first, the ACK clock after each byte): a number, a time with its colon, the
brightness alone and a negative number are the frames `Tm1637.Commands` gives, every ACK unanswered (no chip there, so
each method says false), and neither line is ever driven high. A board will be its first real run.

## LED and key board (TM1638)

A TM1638 on three pins of its own, STB, CLK and DIO (its own serial bus, not SPI or I2C): the "LED&KEY" board with 8
digits, 8 LEDs and 8 buttons, or any board of the chip's: `Tm1638` in `ChipSharp.Components`, a struct of 4 bytes (the
pins and the brightness):

```csharp
var board = new Tm1638(stb: 10, clk: 11, dio: 12);
board.Clear();                                       // every digit and LED off
board.Number(-1250);                                 // "   -1250"
board.Text("C0FFEE.5");                              // the chars SevenSegment.Pattern draws, '.' the point
board.Led(0, true);                                  // the leftmost LED
var buttons = board.Buttons();                       // bit 0 S1 to bit 7 S8, 1 while pressed
board.Brightness(2);                                 // 0 to 7, or on: false
```

| Member | What it does |
|---|---|
| `Show(segments)`, `Number(value, leadingZeros)`, `Text(text)`, `Clear()` | The 8 digits: raw segments (bit 0 A to bit 6 G, bit 7 the point), a number, text, blank |
| `Led(index, on)`, `Leds(bits)` | One LED (0 the leftmost), or all 8 |
| `Buttons()`, `Keys(scan)` | The board's 8 buttons as a byte; the 4 bytes of the chip's key scan (24 keys: K1 to K3 by KS1 to KS8) for other boards |
| `Write(address, values)`, `Brightness(level, on = true)` | Raw bytes into the display memory (16 bytes), for boards wired otherwise; the brightness, sent now and with each update |
| `Tm1638.Buttons(scan)`, `Control`, `Digits`, `Segments` | What it works out, for the tests |

The protocol (Titan Micro's TM1638 datasheet, sections 7 and 8): STB low starts a command, its first byte the
instruction (64: write, the address going up; 68: write, the address fixed; 66: read the keys; 192 + address; 136 +
brightness), each byte least significant bit first, read as CLK rises; STB high ends it. On the LED&KEY board (Handson
Technology's user guide, MDU1093) the even addresses are the digits and bit 0 of the odd ones the LEDs; the driver
writes single addresses, so digits and LEDs are written apart. The keys: 4 bytes after 66, sent from each fall of CLK,
at least 1 us after the instruction; the board's buttons are bits 0 and 4 of each byte, which `Buttons` gathers as the
board's guide does. DIO is open drain both ways (`Pin.Low` and `Pin.Release`, never driven high), as the datasheet asks
for the keys; STB and CLK are driven. Each half clock waits 2 us, so the 8 digits take about 1 ms. The chip never
answers what it is sent, so nothing tells a missing board, and with none there `Buttons` reads 255 (the pull-up). The
TM1638 is a 5 V part; from a 3.3 V board power the board from 3.3 V, so that its pull-ups do not put 5 V on DIO. Flash,
what each adds to a program's flash, in bytes, over the same program's own `Pin` and `Timing` calls (llvm-size of the
.elf, text and data), with no RAM of its own:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Clear`, `Number`, `Leds(Buttons())` | 4,009 | 2,108 | 3,028 | 1,756 |
| Those, `Text`, `Led` and `Brightness` | 5,210 | 3,264 | 5,024 | 2,864 |

Proven so far: the static members run on .NET; the simulated Pico runs the driver against a model of the chip on its three
pins (`--tm1638 10,11,12=0,1@500ms`, tools/rp2040-sim/devices/tm1638.mjs), which decodes the edges, answers the key reads
with the buttons the option presses, prints the digits, LEDs and brightness, and holds CLK's widths and the wait before
the keys to the datasheet; `examples/pico-led-keys` runs there, and `examples/uno-led-keys` on the simulated Uno
(tools/avr-sim, `--tm1638 D2,D3,D4`), and in chipsim, which prints the same with the model in
`src/ChipSharp.Simulators/Devices/Tm1638.cs` (`chipsim atmega328p UnoLedKeys.hex --ms 1300 --tm1638
D2,D3,D4=0,1@500ms,0@600ms,128@900ms,0@1000ms --i2c 0:112=ht16k33@digits`). A board will be its first real run.

## LED backpacks with key scan (HT16K33)

A Holtek HT16K33 on I2C at 112 to 119 (`AddressPins.A0` to `A2`, the backpacks' pads): the chip of the 8x8 LED matrix
backpacks and the 4-digit 7-segment backpacks, and of bare boards for a matrix of your own (16 rows by 8 COM lines, and 39
keys): `Ht16k33` in `ChipSharp.Components`, a struct of 2 bytes:

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var digits = new Ht16k33(bus: 0);                    // a 4-digit backpack, A0 to A2 open
digits.Open();                                       // false when nothing answers
digits.Time(12, 34);                                 // "12:34"; Time(h, m, colon: false) to blink the colon
var matrix = new Ht16k33(bus: 0, AddressPins.A0);    // an 8x8 backpack, A0 bridged
matrix.Open();
matrix.Show(Picture.Row("..####.."), Picture.Row(".#....#."), Picture.Row("..####.."));
```

| Member | What it does |
|---|---|
| `new Ht16k33(bus, address = 112)`, `new Ht16k33(bus, AddressPins.A0)` | The chip; sends nothing yet ([Names, not numbers](../hardware/names.md#i2c-parts-by-name)) |
| `Open()`, `Clear()`, `Brightness(level)`, `On(on, blink)`, `Sleep(standby)` | Set up and on; every LED off; 0 to 15; on, off or blinking (`Ht16k33Blink`); standby |
| `Show(rows)` | An 8x8 picture on a matrix backpack: up to 8 rows, bit 7 the leftmost pixel, each drawn as text with `Picture.Row` |
| `Segments(digits, colon)`, `Number(value, leadingZeros)`, `Time(hours, minutes, colon)` | A 4-digit backpack: raw segments, a number, a time |
| `Row(com, rows)` | One COM line's 16 rows, as the datasheet lays out the memory: for boards of your own |
| `Keys(keys)`, `KeysWaiting()`, `Ht16k33.Pressed(keys, line, key)` | The 6 bytes of the key memory (reading clears them), the interrupt flag, one key of them |
| `Ht16k33.MatrixRow(row)` | A picture's row as the matrix backpack is wired |

The chip (Holtek's datasheet, rev. 1.10): every command is one byte; the display memory is two bytes for each COM line
from address 0, the key memory 6 bytes from 64, read in one go and cleared by it, and the interrupt flag at 96. `Open`
turns the oscillator on (33), makes the shared pin a row (160), sets 16/16 (239), clears the memory, then turns the
display on (129). The backpacks' wiring is Adafruit's (Adafruit_LEDBackpack): the matrix's row y on COM y with the pixel
at x on ROW (x + 7) % 8, the digits on COM0, COM1, COM3 and COM4 with the colon in bit 1 of COM2. Every method says
`false` when nothing answered. 3.3 V and 5 V boards both work. Flash, what each adds to a program's flash, in bytes,
over the same program's own `I2c` calls (llvm-size of the .elf, text and data), with no RAM of its own:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| A 4-digit backpack: `Open`, `Number`, `Time`, `Brightness` | 1,997 | 432 | 580 | 524 |
| An 8x8 backpack: `Open`, `Show`, `Keys`, `Pressed`, `On` (over `I2c.Write` and `ReadRegisters`) | 594 | 252 | 328 | 708 |

Proven so far: `MatrixRow` and `Pressed` run on .NET; the simulated Pico runs the driver against a model of the chip
(`--i2c 0:0x70=ht16k33@digits`, `@matrix`, keys held with `-k0:1`; tools/rp2040-sim/devices/ht16k33.mjs), which prints its
memory as the backpack would show it; `examples/pico-led-keys` runs there with a 4-digit backpack and an 8x8 one, and
`examples/uno-led-keys` on the simulated Uno with the 4-digit one.

## 8x8 LED matrix without a driver chip (1088AS, 1088BS)

The bare 8x8 matrices of the starter kits have 16 pins, 8 for the rows and 8 for the columns, and no chip of their own:
`LedMatrix` lights them a row at a time, so fast that the eye sees every row at once (a scan, as
[`SevenSegmentDigits`](seven-segment.md#several-digits-lit-one-at-a-time-sevensegmentdigits) scans its digits), on 16
pins of the chip or through two 74HC595s. It draws as `Max7219` does, rows of 8 bits with bit 7 the leftmost pixel, so
code moves between a bare matrix and a MAX7219 module:

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);   // rows 1 to 8 on D2 to D9, columns 1 to 8 on D10 to A3
matrix.Show(                                               // a heart, drawn as text ('#' on, '.' off)
    Picture.Row("........"),
    Picture.Row(".##..##."),
    Picture.Row("########"),
    Picture.Row("########"),
    Picture.Row(".######."),
    Picture.Row("..####.."),
    Picture.Row("...##..."),
    Picture.Row("........"));
while (true)
{
    matrix.Refresh();                                       // the next row on
    Timing.DelayMicroseconds(1000);                         // every 1 ms: each row 125 times a second
}
```

| Member | What it does |
|---|---|
| `new LedMatrix(firstRow, firstColumn, commonAnode = false, transistors = false)` | Rows 1 to 8 (top to bottom) on `firstRow` to `firstRow + 7`, columns 1 to 8 (left to right) on `firstColumn` to `firstColumn + 7`. Touches no pin |
| `new LedMatrix(rows, columns, commonAnode = false, transistors = false)` | The same on any pins: `rows: [2, 3, 4, 5, 6, 7, 8, 9], columns: [10, 11, 12, 13, 14, 15, 16, 17]` (-1 for one not wired) |
| `LedMatrix.Shifted(commonAnode = false, transistors = false)` | A matrix through two 74HC595s, three pins in all (below) |
| `Refresh()`, `Refresh(ref chain)` | The next row on: the lit row off, the next row's bits on the columns, that row on; the first call drives every pin to its off level and only then makes it an output |
| `Row(row, bits)`, `Row(row)` | Row `row` (0 the top): its 8 bits, bit 7 the leftmost pixel, as `Max7219.Row` takes them |
| `Show(rows)` | A picture, 8 rows top to bottom (blank below when shorter), as `Max7219.Show` takes one 8x8: a span, or the rows one by one, each drawn as text with `Picture.Row` |
| `Char(character)` | A char of `Font5x7` in columns 1 to 5, as `Max7219.Char` draws it |
| `Pixel(x, y, on)`, `Pixel(x, y)` | One pixel: column `x` (0 the leftmost), row `y` (0 the top) |
| `Clear()` | Every pixel off |

As on a `Max7219`, without its device number: `matrix.Row(3, Picture.Row("#......#"))` here is
`max.Row(0, 3, Picture.Row("#......#"))` there. Call
`Refresh` every 1 to 2 ms, or more often: each row has to come round some 60 to 100 times a second not to flicker, and a
long wait in the loop leaves one row lit (count the refreshes instead, or refresh from the timer as the 7-segment page
shows). A row is lit an eighth of the time.

### The two kinds, and their pins

They differ in which way their LEDs point, not in their pins. The 1088AS is "Row Cathode Column Anode" (OASIS's 1088AS
sheet): a row is on while its pin is low and a column lights its LED when high, the default. The 1088BS is the other way
round, its rows the LEDs' anodes: say `commonAnode: true` (a Chinese vendor's sheet of both, Electronica Embajadores'
SMDL8X8M32, names them "total yang 1088BS, total yin 1088AS" and draws the BS's LEDs reversed; SunFounder's page for
the 788BS of the same family says "ROW represents the anode of the LED, and COL is cathode"). Both sheets number the
pins alike: rows 1 to 8 on pins 9, 14, 8, 12, 1, 7, 2, 5 and columns 1 to 8 on pins 13, 3, 4, 10, 6, 11, 15, 16; seen
from the front, pins 1 to 8 run along the bottom edge from the left and 9 to 16 along the top edge from the right. If
the picture shows upside down or as a negative, the matrix is turned round or is the other kind.

On the Uno, for `new LedMatrix(firstRow: 2, firstColumn: 10)`:

| Row | Matrix pin | Uno | | Column | Matrix pin | Uno |
|---|---|---|---|---|---|---|
| 1 (top) | 9 | D2 | | 1 (left) | 13 | D10, through 1 kOhm |
| 2 | 14 | D3 | | 2 | 3 | D11, through 1 kOhm |
| 3 | 8 | D4 | | 3 | 4 | D12, through 1 kOhm |
| 4 | 12 | D5 | | 4 | 10 | D13, through 1 kOhm |
| 5 | 1 | D6 | | 5 | 6 | A0 (14), through 1 kOhm |
| 6 | 7 | D7 | | 6 | 11 | A1 (15), through 1 kOhm |
| 7 | 2 | D8 | | 7 | 15 | A2 (16), through 1 kOhm |
| 8 | 5 | D9 | | 8 | 16 | A3 (17), through 1 kOhm |

A resistor on each column pin (each lights one LED at a time), none on the row pins: a row pin carries up to 8 LEDs at
once, at 5 V through 1 kOhm some 3 mA an LED and 24 mA a row, within the ATmega328P's 40 mA a pin. For brighter rows put
a transistor on each row pin (an NPN under the 1088AS's cathode rows, a PNP over the 1088BS's anode rows) and say
`transistors: true`. The Uno's LED "L" on D13 flickers along with column 4.

### Through two 74HC595s

With `Hc595` the matrix takes three pins: the first chip (its SER on the board's data pin) drives the columns, each
through its resistor, its output Qn showing bit n of a row, so Q7 drives column 1 (the leftmost) and Q0 column 8; its
QH' goes to the second chip's SER, whose Q0 to Q7 drive rows 1 to 8. Both chips share SRCLK and RCLK; OE to GND, SRCLR
to 5V. A row on one output of the second chip is 24 mA at 1 kOhm a column, within the 74HC595's 35 mA an output.

```csharp
var chain = Hc595.Pins(data: 2, clock: 3, latch: 4, count: 2);
var matrix = LedMatrix.Shifted();
matrix.Char('A');
while (true)
{
    matrix.Refresh(ref chain);
    Timing.DelayMicroseconds(1000);
}
```

Proven on the PC with fake pins: the order of every pin change of a full scan, column 1 the leftmost pixel, the levels of
both kinds with and without transistors, the bytes a 74HC595 chain is sent, rows, pictures, chars and pixels against
`Max7219`'s; `chipsharp check` passes it with no heap for the Uno and the CH32V003. **Not yet tried on a real board or in
a simulator.** Plain C# over `Pin` (`src/ChipSharp.Components/LedMatrix.cs`, the scan in `LedScan.cs`); a struct of 27
bytes on a chip. A program that shows a picture and refreshes it adds some 1.0 KB to the Uno's flash over its own pin
and timing calls.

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
| The same with an `Rgb` colour | `Fill(Color.Navy)`, `Rect(x, y, w, h, new Rgb(255, 128, 0))`, `Write(x, y, "Hi", Color.White, Color.Black)`: a `Color` name, an `Rgb` or an `Hsv` ([Colours](../hardware/names.md#colours)) |
| `Tft.Rgb565`, `InitTable`, `Window`, `MemoryAccessFor`, `TextRow`, `WidthOf`, `HeightOf` | The colour and the bytes it sends |

`TftPanel` names the panels and carries their size, their offsets in the chip's memory (which change with the
rotation), BGR and inversion, as Adafruit's drivers have them: the set-up tables and the offsets are the values of
Adafruit_ILI9341 and of Adafruit's ST7735 and ST7789 library (`TftSettings.cs`, with their notices, and
THIRD-PARTY-NOTICES.txt). Each command goes with DC low and its parameters with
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
screen sends nothing. The Pico's and the Uno's simulators also show the pixels (`--spi 0=ili9341@17,20,21=screen.png`): every panel in
every rotation. A board will be its first real run. What it adds to a program's
flash, in bytes, over the same program's own calls of `Spi`, `Pin` and `Timing` (an ILI9341 opened, filled, a
rectangle, a line, text at two scales, a number; the font's 475 bytes and the three set-up tables in it):

| `Tft` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` |
|---|---|---|---|---|---|---|
| flash | 2400 | 6694 | 2808 | 2648 | 1980 | 1984 |

No RAM of its own; on the Uno a program with text has `string`'s type information in RAM (46 bytes) and the compiler's
table of the rotations' MADCTL is there too (4 bytes), and on the ESP32 the font and the tables are in DRAM (872
bytes).

## Colour TFT on three wires (ST7735, ST7789, ILI9341)

The same three chips have a second serial interface with no DC pin, "3-wire" or "3-line": chip select, clock and data. Each
byte goes with a ninth bit before it that says command or data. `Tft3Wire` in `ChipSharp.Components`, a readonly struct of 10
bytes, draws by it: one pin less, `Tft`'s members and the same picture:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
var tft = new Tft3Wire(bus: 0, cs: 17, reset: 21, panel: TftPanel.Ili9341, rotation: 1);      // 320x240, and no dc
tft.Open();
tft.Fill(Color.Black);
tft.Write(10, 80, "Hello", Color.White, Color.Black, scale: 2);
```

`Open`, `Width`, `Height`, `Fill`, `Rect`, `Pixel`, `Line` and `Write` are [`Tft`](#colour-tft-st7735-st7789-ili9341)'s, and
`TftPanel` names the panels. The chip select must be wired: its rise tells the chip where the next frame begins.

**Can your board do it?** The chip's interface pins choose the mode, and most boards decide them for you. We believe that most
cheap ILI9341, ST7789 and ST7735 modules are fixed to 4 wires, with no way to change it but their own board or flex: look for
pins or jumpers named IM0 to IM3, and if there are none, use `Tft`.

| Chip | 3-wire mode | From |
|---|---|---|
| ILI9341 | IM3 to IM0 = 1 1 0 1 (data in on SDI), or 0 1 0 1 (SDA) | datasheet V1.11, 7.1.1 |
| ST7789VW | IM3 to IM0 = 1 1 0 1 or 0 1 0 1 | V1.0, 8.1, table 10 |
| ST7735S | SPI4W = 0, with IM2 = 0 | V1.1, 13.3.9 |

One board that brings its IM pins out is Adafruit's 2.8" and 3.2" ILI9341 breakout v2
([its pins](https://learn.adafruit.com/adafruit-2-8-and-3-2-color-tft-touchscreen-breakout-v2/pinouts)). Adafruit describes
4-wire SPI, with the jumpers IM1, IM2 and IM3 closed and IM0 open
([its SPI page](https://learn.adafruit.com/adafruit-2-8-and-3-2-color-tft-touchscreen-breakout-v2/spi-wiring-and-test)), and the
8-bit bus, not this mode. By the chip's datasheet it wants IM0, IM2 and IM3 at 3.3 V and IM1 at GND: the jumper IM1 open,
IM2 and IM3 closed, and wires from the pin IM0 to 3.3 V and from IM1 to GND. We have not tried it.

| Display | Pico (3.3 V) | Uno (5 V, through a level shifter unless the board has one) |
|---|---|---|
| VCC, GND | 3V3 or 5V as the board says, GND | 5V, GND |
| SCK (CLK) | GPIO 18 (SCK) | D13 |
| SDI (MOSI, SDA) | GPIO 19 (TX) | D11 |
| CS | GPIO 17 (`cs`) | D10 |
| RST | GPIO 21 (`reset`) | D8 |
| D/C, SDO (MISO) | not wired | not wired |

Nothing is read back, so a missing display, or one set to 4 wires, goes unnoticed. In the mode with one SDA the display would
answer on the wire the chip sends on, which `Spi` cannot turn round.

It sends an eighth more bits than `Tft`, and puts them together first. In the simulators:

| | `Tft` | `Tft3Wire` |
|---|---|---|
| The whole 320x240 screen on an Uno, 8 MHz | 0.48 s | 0.54 s |
| 9 chars at scale 2 there | 21 ms | 46 ms |
| Flash of a program that fills, draws a rectangle, a line, text at two scales and a number: `uno` | 10.9 KB | 12.3 KB |
| `pico` | 7.1 KB | 7.6 KB |
| `nrf52840-supermini` | 8.7 KB | 9.2 KB |
| `esp32s3-devkitc`, of its RAM | 11.5 KB | 12.2 KB |

Chips: any with SPI and two or three free pins. The clock: 10 MHz at most for the ILI9341 on three lines (18.3.3: 100 ns), 15
for the ST7735S (8.3: 66 ns), 62 for the ST7789VW (7.4.2: 16 ns). Proven so far: built for the Uno, the Pico, the ESP32-S3 and
the nRF52840; run on the simulated Pico and Uno beside `Tft`, each of the ten panels in its four rotations, against a model of
the chips' commands and memory: the same picture from both, to the pixel (`--spi 0=ili9341-3wire@17,21=screen.png`). The model
was written by the same hand as the driver. **Not yet tried on a real panel.** Every program that uses `Tft` is built as before,
byte for byte. The frames are [`SpiFrames`](../hardware/spi.md#frames-that-are-not-bytes)'s, which suit other 9-bit displays too.

[pico-tft-3wire](../../examples/pico-tft-3wire/README.md) shows a knob's position with one.

## Nokia 5110 LCD (PCD8544)

The LCD of the Nokia 5110 on a small red or blue board: 84x48 pixels, black on the glass, on SPI with chip select, D/C
and reset: `Pcd8544` in `ChipSharp.Components`, a readonly struct of 5 bytes. It works as `Ssd1306` does: text needs no
buffer (14 chars on each of 6 rows), and a picture is drawn with `Frame` on a buffer of the program's, 504 bytes, and
sent with `Show`:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 4_000_000, mode: 0);     // 4 MHz at most
var lcd = new Pcd8544(bus: 0, cs: 17, dc: 20, reset: 21);                // (bus, cs, dc, reset, contrast = 56)
lcd.Open();
lcd.Line(0, "Hello, 5110");
lcd.Write(0, 2, 42);

Span<byte> frame = stackalloc byte[Pcd8544.FrameLength];                 // 84 bytes for each 8 rows
Frame.Rect(frame, Pcd8544.Width, 0, 0, 84, 48, fill: false, on: true);
Frame.Text(frame, Pcd8544.Width, 10, 20, "Hello");
lcd.Show(frame);
```

| Member | What it does |
|---|---|
| `Open()` | Resets the display, sets it up (`Pcd8544.Init`), clears it and turns it on |
| `Write(column, row, text)`, `Line(row, text)`, `Clear()` | Text: columns 0 to 13, rows 0 to 5, cut off at the edge; a string, a span or an int |
| `Show(frame)`, `Invert(on)`, `On(on)` | A whole picture; white on black; the picture or an empty glass |
| `Contrast(value)` | The voltage across the glass, 0 to 127: 3.06 V + 0.06 V times it |
| `Pcd8544.Init(contrast, commands)`, `Pcd8544.Address(x, row, commands)` | The bytes it sends |

**All black, or nothing to see?** That is the contrast. The right voltage depends on the glass, no seller documents it,
and modules differ: 56 (6.42 V) is this driver's choice. Try five less when the screen is dark all over, five more when
it is pale.

**The reset pin must be wired**, to a pin or to the board's own reset (`reset: -1`): the chip may be damaged when it is
not reset after power-up (Philips' datasheet, PCD8544, 1999 Apr 12, section 8.1). The rest is from there too: the
commands (table 1), the bias of 1/8 for 48 rows (table 4), the memory's layout, which is `Frame`'s (figure 6).

| Module | Pico (3.3 V) | Uno (5 V, through a level shifter) |
|---|---|---|
| RST | GPIO 21 (`reset`) | D8 |
| CE (SCE) | GPIO 17 (`cs`) | D10 |
| DC | GPIO 20 (`dc`) | D9 |
| DIN | GPIO 19 (TX) | D11 |
| CLK | GPIO 18 (SCK) | D13 |
| VCC | 3V3 | 3.3V |
| LIGHT (BL) | 3V3 or GND: the seller's page says which, and whether it needs a resistor | the same |
| GND | GND | GND |

It is a 3.3 V part. On an Uno a picture is a quarter of the RAM and more than the 512 bytes the build keeps for the stack
(`chipsharp build` says so): use text, which needs none, or a static buffer. Chips: any with SPI and three free pins.
Proven so far: built for the Uno, the Pico, the ESP32-S3 and the nRF52840; run on the simulated Uno and Pico against a
model of the datasheet's commands and memory, which writes the picture it holds to a file (`--spi
0=pcd8544@17,20,21=screen.png`): the same picture on both, text cut at both edges, numbers, a line and a frame, the
contrast and the inverse. The model was written from the same datasheet by the same hand as the driver. Not yet tried on a
real board.

## E-paper (SSD1680)

A black and white e-paper panel on SPI: the 2.13-inch one of 122x250 pixels and the 2.9-inch one of 128x296, behind an
SSD1680: `Ssd1680` in `ChipSharp.Components`, a readonly struct of 7 bytes. The picture stays without power; a new one
takes about two seconds, with the panel flashing. It is drawn with `Frame`, black where a pixel is on:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 4_000_000, mode: 0);
var paper = new Ssd1680(bus: 0, cs: 17, dc: 20, reset: 21, busy: 22, Ssd1680Panel.Size122x250, rotation: 1);
if (paper.Open())                                    // false when BUSY never goes low: no panel
{
    Span<byte> frame = stackalloc byte[4000];        // 250 wide, 16 rows of 8 pixels
    Frame.Clear(frame);
    Frame.Text(frame, paper.Width, 10, 20, "Hello, paper");
    paper.Show(frame);                               // sends it and refreshes the panel
    paper.Sleep();
}
```

| Member | What it does |
|---|---|
| `Open()` | Resets the panel (which wakes it) and sets it up: `true` when BUSY went low |
| `Width`, `Height` | The screen as the rotation (0 to 3) turns it: 250 and 122 for the 2.13-inch one in rotation 1 or 3 |
| `Show(frame)`, `Clear()` | A whole picture, or white, sent and refreshed: `true` when the panel finished |
| `FirstBand`, `Write(top, band)` | A picture sent in bands, for a chip with little RAM (below); shows nothing yet |
| `Refresh()` | Shows what was sent, and waits for it: about 2 s, 30 s at most |
| `Start()`, `IsBusy` | The same without waiting, for a program with other things to do |
| `Sleep()` | The chip's deepest sleep; the picture stays, and only `Open` wakes it |
| `Ssd1680.Init(panel, commands)`, `Ssd1680.PixelOf(...)` | The bytes it sends to set up, and which pixel of the screen each one of the panel is |

**Which boards have the RAM.** A whole picture is 4000 bytes for the 2.13-inch panel (3904 upright) and 4736 for the
2.9-inch one:

| Board | A whole picture |
|---|---|
| Pico, RP2350-Zero, ESP32 boards, nRF52840, Black Pill, STM32H743, D1 mini | On the stack, as above (8 or 16 KB are the stack's) |
| Blue Pill (20 KB, 4 KB of them the stack's) | In a static field: `static Picture frame;` of `[InlineArray(4000)] struct Picture { byte _first; }` |
| Uno, Nano, Pro Micro, CH32V003 (2 to 2.5 KB in all) | Does not fit: in bands |

**In bands**, the program draws the same picture again for every 8 rows, in a buffer of one row of bytes (250 or 296),
moved up by the band's place; `Frame` leaves out what is not in it:

```csharp
Span<byte> band = stackalloc byte[250];
for (var top = paper.FirstBand; top < paper.Height; top += 8)
{
    Frame.Clear(band);
    Frame.Rect(band, paper.Width, 5, 5 - top, 240, 112, fill: false, on: true);
    Frame.Text(band, paper.Width, 10, 20 - top, "Hello, paper");
    paper.Write(top, band);
}

paper.Refresh();
```

`FirstBand` is 0, but -6 for the 2.13-inch panel in rotation 1: the chip takes whole bytes, and that panel's 122 rows then
end where a byte does rather than start there. `Write` refuses a band that starts anywhere else. More RAM, fewer bands: a
buffer of three rows of bytes goes on by 24. The Uno draws and sends such a picture in about 2 s, next to the 2 s of the
refresh.

**Which panels.** Waveshare's 2.13inch e-Paper V3 and Good Display's GDEY0213B74 (`Size122x250`), Waveshare's 2.9inch
e-Paper V2 (`Size128x296`), by their specifications. Waveshare's 2.13inch V4 should be the same: its published example
sends the same commands. Panels of the same sizes with another chip (SSD1675, IL3820, UC8151) need another
driver: the maker's page says which. One with red on it too shows black and white here, and takes longer. There is no
partial refresh: every new picture flashes.

**Care**, from Waveshare's specifications: refresh a panel at least once a day, store it white, and send it to sleep
between pictures.

What it sends is from Solomon Systech's datasheet (SSD1680, Rev 0.14, Jun 2019, figure 9-1 and table 7-1): the reset, the
software reset, 5 commands, then a window and its bytes, 1 for white, and the refresh by the waveform the panel's maker
put in the chip. Two things neither that sheet nor the panels' specifications say, and come from the makers' published
examples: bit 7 of a byte is its leftmost pixel, and the panel's first column is the memory's first once the sources S8
to S167 are chosen. Should your panel show a picture that is shifted by 8 pixels or mirrored in groups of 8, it is one of
these.

| Module | Pico (3.3 V) | Uno (5 V, through a level shifter or a module that has one) |
|---|---|---|
| VCC, GND | 3V3, GND | 3.3V or 5V as the module says, GND |
| DIN | GPIO 19 (TX) | D11 |
| CLK | GPIO 18 (SCK) | D13 |
| CS | GPIO 17 (`cs`) | D10 |
| DC | GPIO 20 (`dc`) | D9 |
| RST | GPIO 21 (`reset`) | D8 |
| BUSY | GPIO 22 (`busy`) | D2 |

SPI mode 0, at most 20 MHz; a module with a switch for 3- or 4-line SPI goes on 4. Chips: any with SPI and four free
pins, and 16 KB of flash or more. Proven so far: built for the Uno, the Pico, the ESP32-S3 and the nRF52840; run on the
simulated Uno and Pico against a model of the datasheet's commands, memory and BUSY, which writes what the panel shows to
a file (`--spi 0=ssd1680-213@17,20,21,22=paper.png`): both panels in all four rotations, each whole, in bands of 8 rows
and of 24, the three pictures the same to the pixel; and no panel at all. The model was written from the same datasheet
by the same hand as the driver. Not yet tried on a real panel.

## Round colour TFT (GC9A01)

The round 1.28-inch colour modules of 240x240 pixels, behind a GC9A01 (GC9A01A), on SPI with chip select, DC and maybe
reset: `Gc9a01` in `ChipSharp.Components`, a readonly struct of 14 bytes. It draws as `Tft` does, with `Tft`'s own code
and members, straight on the panel with no picture in RAM; only its set-up is another:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 20_000_000, mode: 0);
var dial = new Gc9a01(bus: 0, cs: 17, dc: 20, reset: 21, rotation: 0);
dial.Open();
dial.Fill(Color.Black);
dial.Line(120, 120, 120, 20, Color.Red);                          // a hand from the middle up
dial.Write(84, 170, "12:30", Color.White, Color.Black, scale: 2);
```

| Member | What it does |
|---|---|
| `Open()` | Reset, set-up, rotation (0 to 3, a quarter turn each), then the panel on: a quarter of a second |
| `Fill`, `Rect`, `Pixel`, `Line`, `Write` | As [`Tft`](#colour-tft-st7735-st7789-ili9341)'s, with an `Rgb`, a `Color` name or an RGB565 number |
| `Gc9a01.Width`, `Height` | 240 and 240, in every rotation |
| `Gc9a01.InitTable`, `MemoryAccessFor(rotation)` | The bytes it sends to set up |

The screen is a circle: the square's corners are in the chip and on no glass. A row `y` pixels above or below the middle
has about √(120² - y²) pixels to each side of it, so a line of text fits best near the middle.

**Most of the set-up is not documented.** The datasheet ("GC9A01 DataSheet", Rev. 1.0 Preliminary) describes the
commands that draw, and 12 of the 43 registers the panel's maker sets up. The other 31 are not in it. `InitTable` has the
values of Zephyr's driver of the chip (Apache-2.0, `Gc9a01Settings.cs` and THIRD-PARTY-NOTICES.txt), each line marked with
the datasheet's section or as not documented; the example code of Waveshare's 1.28inch LCD Module has the same, Adafruit's
and Espressif's drivers nearly. Nobody outside the maker can say what they do. A module with another panel may want others.

| Module | Pico (3.3 V) | Uno (5 V) |
|---|---|---|
| VCC, GND | 3V3, GND | 5V when the module has a regulator, GND |
| SCL (CLK) | GPIO 18 (SCK) | D13 |
| SDA (DIN) | GPIO 19 (TX) | D11 |
| CS | GPIO 17 (`cs`) | D10 |
| DC | GPIO 20 (`dc`) | D9 |
| RST (RES) | GPIO 21 (`reset`) | D8 |
| BL | 3V3, or a pin | 5V or 3.3V as the module says |

On an Uno the five lines need a level shifter unless the module says that it takes 5 V. Filling the screen is 115,200
bytes: 46 ms at 20 MHz, 0.12 s at an Uno's 8 MHz. Chips: any with SPI and three free pins. Proven so far: built for the
Uno, the Pico, the ESP32-S3 and the nRF52840; run on the simulated Uno and Pico against a model of the documented
commands and the chip's memory, which writes the picture to a file (`--spi 0=gc9a01@17,20,21=dial.png`): colours, text at
two scales, a line, a rectangle cut at the edge, in all four rotations, the same picture on both chips. The model cannot
judge the undocumented values, and was written by the same hand as the driver. Not yet tried on a real board. Every
program that uses `Tft` is built as before, byte for byte.

### What these three take

What a whole program takes of the flash, in bytes (the bus opened, the display set up and drawn on, an LED; no console;
the font's 475 bytes in it), and no RAM of the drivers' own; on the ESP32-S3 it is IRAM and DRAM:

| | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Pcd8544`: text, a number, the contrast, inverse, on, cleared | 6937 | 6036 | 10383 | 7416 |
| `Pcd8544`: a picture of 504 bytes with a line, a rectangle and text | 7932 | 6404 | 10435 | 7888 |
| `Ssd1680`: a picture in bands of 250 bytes, refreshed, asleep | 11945 | 6732 | 11851 | 8332 |
| `Gc9a01`: filled, a rectangle, a line, text at two scales, a number | 10861 | 7060 | 11459 | 8732 |
| the same calls of `Spi`, `Pin` and `Timing` with no display | 4887 | 4452 | 8387 | 5976 |

All three run together in `examples/pico-displays`.

## Colour TFTs of 320x480 pixels (ILI9488, ST7796)

The 3.5- and 4.0-inch TFT modules on SPI, with chip select, DC and maybe reset: `Ili9488` and `St7796` in
`ChipSharp.Components`, readonly structs of 16 bytes. Look at the module's label or its seller's page for the chip. Both
have `Tft`'s members and draw straight on the panel, with no picture in RAM, so one word changes the display:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 15_000_000, mode: 0);
var tft = new St7796(bus: 0, cs: 17, dc: 20, reset: 21, rotation: 1);      // or new Ili9488(...): 480 across, 320 down
tft.Open();
tft.Fill(Color.Black);
tft.Rect(300, 100, 150, 80, Color.Orange);
tft.Write(10, 10, "Hello", Color.White, Color.Black, scale: 3);
```

| Member | What it does |
|---|---|
| `Open()` | Reset (with the pin, or by a command when there is none), set-up, rotation, then the panel on: a quarter of a second |
| `Width`, `Height` | 320 and 480, or 480 and 320 in rotations 1 and 3 |
| `Fill`, `Rect`, `Pixel`, `Line`, `Write` | As [`Tft`](#colour-tft-st7735-st7789-ili9341)'s, with an `Rgb`, a `Color` name or an RGB565 number |
| `InitTable`, `MemoryAccessFor(rotation, options)`, `Ili9488.TextRow` | The bytes it sends |

**What your module needs.** The glass differs between modules of one chip, and `options:` says how, combined with `|`:

| Module | Chip | `options` |
|---|---|---|
| LCDWIKI MSP3520, MSP3521 (3.5-inch, red board) | `Ili9488` | `TftOptions.None` (the default) |
| LCDWIKI MSP4020, MSP4021 (4.0-inch), MSP4030, MSP4031 (4.0-inch, capacitive touch) | `St7796` | `TftOptions.None` |
| LCDWIKI MSP3525, MSP3526 (3.5-inch, IPS) | `St7796` | `TftOptions.Inverted` |
| Waveshare 3.5inch Capacitive Touch LCD (IPS) | `St7796` | `TftOptions.Inverted \| TftOptions.Mirrored` |

These are from the makers' example programs, and not yet tried. For another module: every colour the wrong way round, black
for white, wants `Inverted` (IPS panels); red for blue wants `RedFirst`; text as in a mirror wants `Mirrored`.

**Three bytes a pixel on the ILI9488.** Its datasheet gives no way to send RGB565 over SPI: a pixel is three bytes there, 6
bits of each used. The driver spreads each colour over them as it goes out, so the program's colours stay as they are, and
there is no picture in RAM for it. It costs time:

| | `Ili9488` | `St7796` |
|---|---|---|
| Bytes for the whole screen | 460,800 | 307,200 |
| The fastest clock of the datasheet | 20 MHz | 15 MHz |
| The whole screen at that clock, at best | 0.18 s | 0.16 s |
| The whole screen on the simulated Uno (8 MHz) | 1.45 s | 0.97 s |
| 170 chars at scale 2 there | 0.50 s | 0.36 s |

So on the same bus the ST7796 is one and a half times as fast, and on an Uno text and small rectangles are what suits. On a
Pico `Spi` gives 15.6 MHz for 20 and 12.5 MHz for 15: 0.24 s and 0.20 s. The Uno's and the nRF52840's `Spi` go to 8 MHz: say
`frequency: 8_000_000` there (`chipsharp check` refuses more).

| Module | Pico (3.3 V) | Uno (5 V, through a level shifter unless the module has one) |
|---|---|---|
| VCC, GND | 3V3 or 5V as the module says, GND | 5V, GND |
| SCK | GPIO 18 (SCK) | D13 |
| SDI (MOSI) | GPIO 19 (TX) | D11 |
| CS | GPIO 17 (`cs`) | D10 |
| DC (RS) | GPIO 20 (`dc`) | D9 |
| RESET | GPIO 21 (`reset`) | D8 |
| LED (BL) | 3V3, or a pin | 3.3V |
| SDO (MISO) | not wired: nothing is read | not wired |

A touch screen on such a module is a part of its own: [`Xpt2046`](i2c-spi-parts.md) for a resistive one.

The set-up is from two libraries under the MIT license, whose notices are in `St7796Settings.cs`, `Ili9488Settings.cs` and
THIRD-PARTY-NOTICES.txt: Adafruit's driver of the ST7796S, which leaves the gamma curves as the chip has them, and
esp_lcd_ili9488, with the gamma and the voltages its author chose. The datasheets are "ILI9488" V100
([PDF](https://www.hpinfotech.ro/ILI9488.pdf)) and "ST7796S" V1.0
([PDF](http://www.lcdwiki.com/res/MSP4021/ST7796S-Sitronix.pdf)).

Chips: any with SPI and three free pins. Proven so far: built for the Uno, the Pico, the ESP32-S3 and the nRF52840; run on
the simulated Uno and Pico against a model of the datasheets' commands, memory and waits, which writes the picture to a file
(`--spi 0=st7796@17,20,21=screen.png`): text, lines and rectangles beyond column 255 and cut at every edge, the same
picture in each rotation and on both boards. The model was written by the same hand as the drivers. **Not yet tried on a
real board**: how the colours and the contrast look is unproven.

What a whole program takes of the flash (filled, a rectangle, a line, text at two scales, a number; the font in it), on the
ESP32-S3 of its RAM:

| | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `St7796` | 10.4 KB | 7.0 KB | 11.4 KB | 8.7 KB |
| `Ili9488` | 10.4 KB | 7.2 KB | 11.7 KB | 8.8 KB |

[pico-large-tft](../../examples/pico-large-tft/README.md) shows the chip's temperature with one as large digits and a graph.

## Addressable RGB LEDs (WS2812B, SK6812)

A chain of WS2812B LEDs (NeoPixel strips and rings, and the one RGB LED on the ESP32-S3-DevKitC-1 and its N16R8
clones, the ESP32-C5-DevKitC-1, the ESP32-C6 SuperMini and the RP2350-Zero), or of SK6812 and SK6812RGBW ones, in
`ChipSharp.Components`, two ways:

- `Ws2812` drives them through an SPI bus's TX pin, so only TX goes to the LEDs' DIN; the bus's SCK pin toggles, so
  leave it unconnected or give it a pin nothing else uses. The program owns the buffer: 12 bytes an LED
  (`Ws2812.BytesPerLed`), 16 an RGBW one (`Ws2812.BytesPerRgbwLed`). On the chips whose SPI clock can draw the bits
  (below).
- `Ws2812Pin` drives them on any pin the chip times itself, a bit stream (`ChipSharp.Hardware.Bitstream`: the
  RP2040's and the RP2350's PIO, the RMT of the ESP32, S3, C3, C5 and C6, and on the ATmega328P, the ATmega32U4 and
  the ATtiny85 a loop counted in the clock's cycles), with the same members over a buffer of the colours themselves: 3
  bytes an LED, 4 an RGBW one ([On a pin the chip times](#on-a-pin-the-chip-times-ws2812pin)). It is the one way to
  the RP2350-Zero's own LED, on GPIO 16, which no SPI bus's TX reaches, the simplest way to the ESP boards' own LEDs
  (one pin, no SCK to give up), and the one way within the datasheets' times on the Uno.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode); // DIN on GPIO 19
Span<byte> bits = stackalloc byte[8 * Ws2812.BytesPerLed];                          // 8 LEDs: 96 bytes
var strip = new Ws2812(bus: 0, bits);    // order: Ws2812Order.Grb; timing: Ws2812Timing.V5; every LED off
strip.Brightness = 64;                   // a quarter, for the colours set from now on
strip.Set(0, 255, 0, 0);                 // the first LED, nearest the board, red
strip.Fill(0, 0, 255);                   // or every LED blue
strip.Show();                            // sends the bits, then keeps the line low for 300 µs: the LEDs show them
```

| Member | What it does |
|---|---|
| `new Ws2812(bus, bits, order, timing)` | A chain as long as `bits` holds, every LED off. Sends nothing yet |
| `Set(index, red, green, blue)`, `Set(index, red, green, blue, white)` | One LED, 0 to 255 a channel (clamped); an index outside the chain does nothing |
| `Fill(red, green, blue)`, `Fill(..., white)`, `Clear()` | Every LED one colour; every LED off |
| `Set(index, color)`, `Fill(color)` | The same with a colour: a `Color` name (`Color.Orange`), an `Rgb` or an `Hsv` (`new Hsv(hue: 200)`); [Colours](../hardware/names.md#colours). `Ws2812Pin` has them too |
| `Brightness` | 0 to 255 (255 at first): each channel set from now on becomes value × (brightness + 1) / 256 |
| `Show()` | Sends the whole buffer with one `Spi.Write`, then waits `Ws2812.ResetMicroseconds` (300) |
| `Count` | The LEDs in the chain |
| `Ws2812.Frequency`, `Mode`, `BytesPerLed`, `BytesPerRgbwLed`, `BufferSize(count, order)` | The bus's clock (3,400,000 Hz) and mode (1); the buffer's size |
| `Ws2812.Encode`, `Pixel`, `Scale`, `Channels` | The bytes it sends: a channel's, an LED's; the brightness scale; 3 or 4 channels |

Colour orders (`Ws2812Order`): `Grb` (the WS2812B's and the SK6812's, by their datasheets), `Rgb`, `Brg`, `Bgr`, `Rbg`,
`Gbr`, and for RGBW LEDs `Rgbw` (the SK6812RGBW's datasheet, section 13: red, green, blue, white) and `Grbw`. If red and
green come out the other way round, the chain wants another order.

**How it makes the bits.** Each LED bit is a high pulse and a low one; the length of the high says 0 or 1. C# cannot
time a pin that finely, but an SPI controller times its TX pin to its clock, so the part sends 4 bus bits for each LED
bit: `1000` for a 0 and `1100` for a 1, two LED bits in each byte. At a bus clock of 3.0 to 3.45 MHz that meets every
time in the WS2812B-V5's table (Worldsemi WS2812B-V5/W, "Data Transfer Time": a 0 high 220 to 380 ns, low 580 ns to
1 µs; a 1 high and low 580 ns to 1 µs; reset above 280 µs), and the SK6812's and SK6812RGBW's (0.3, 0.9, 0.6 and 0.6 µs,
each ± 0.15 µs; reset 80 µs). The WS2812B before V5 has another table (a 0 high 0.4 µs and low 0.85 µs, a 1 high
0.8 µs and low 0.45 µs, each ± 150 ns; reset above 50 µs): its 1 needs a low of 600 ns at most, which `1100` can't give
along with a long enough high. For those LEDs, `Ws2812Timing.Classic` sends `1110` for a 1, which meets that table from
3.15 to 3.33 MHz. Every byte starts high and ends low, so a pause between two bytes only makes a low longer, never a
high.

**Which chips can do it.** The bus clock is the one the chip makes for `Ws2812.Frequency` (3.4 MHz): the nearest at or
below, as each runtime works it out. The PC tests work each one out the same way and check each LED bit's high and low
against each table, for every value 0 to 255:

| Chip | Bus clock | A bus bit | 0: high / low | 1 with `V5`: high / low | 1 with `Classic`: high / low | Tables met |
|---|---|---|---|---|---|---|
| RP2040 (Pico) | 3,289,473 Hz (125 MHz / 38) | 304 ns | 304 / 912 ns | 608 / 608 ns | 912 / 304 ns | WS2812B-V5, SK6812, earlier WS2812B |
| ESP32, ESP32-S3, ESP32-C6 | 3,333,333 Hz (40 MHz / 12) | 300 ns | 300 / 900 ns | 600 / 600 ns | 900 / 300 ns | WS2812B-V5, SK6812, earlier WS2812B |
| ESP32-C5 | 3,200,000 Hz (48 MHz / 15) | 312.5 ns | 312.5 / 937.5 ns | 625 / 625 ns | 937.5 / 312.5 ns | WS2812B-V5, SK6812, earlier WS2812B |
| CH32V003 | 3,000,000 Hz (48 MHz / 16) | 333 ns | 333 / 1000 ns | 667 / 667 ns | 1000 / 333 ns | WS2812B-V5 and SK6812 by the clock alone (but see below) |
| STM32F103 (Blue Pill) | 2,250,000 Hz (72 MHz / 32) | 444 ns | 444 / 1333 ns | | | none |
| ATmega328P (Uno, Nano), ATmega32U4 (Pro Micro), STM8S103 | 2,000,000 Hz (16 MHz / 8) | 500 ns | 500 / 1500 ns | | | none |
| ATtiny85 (Digispark), ESP8266 (D1 Mini) | none: their SPI stops at 500 kHz and 2 MHz, so `chipsharp check` refuses 3.4 MHz | | | | | none |

What else matters, chip by chip:

- **RP2040:** `Ws2812.Mode` is 1 because of this chip. In modes 1 and 3 its SPI controller keeps the frame signal low
  from one byte to the next (RP2040 datasheet 4.4.3.11). In modes 0 and 2 it pulses the signal high between bytes
  (4.4.3.10), a pause its figure 92 draws as about a bit and a half, enough to stretch a 0's low past 1 µs. When the
  bus is idle the controller forces TX low ("the transmit data line SSPTXD is arbitrarily forced LOW"), which is the
  reset `Show` waits for.
- **ESP32, ESP32-S3, ESP32-C5, ESP32-C6:** the runtime sends 64 bytes per transaction (the controller's 16 data
  registers). Within one transaction the bytes go back to back. Between two, the line stays low for the few
  microseconds the runtime takes to load the next 64: longer than the datasheets' 1 µs limit for a low, but far shorter
  than the reset. A chain of up to 5 LEDs (4 RGBW ones) fits in one transaction, and so does the board's own LED.
- **CH32V003:** its clock gives a 0 a low of exactly 1 µs, the WS2812B-V5's limit. Its runtime sends a byte only after
  the previous one has come back (it waits for RXNE), so every byte's last low is longer than that. Not by the
  datasheet.
- **The others** can't make a bus clock in the window. They need a pin output that the chip times itself: the
  RP2040's and the RP2350's PIO have one, and so does the ESP32 family's RMT; on the AVRs (the Uno, the Nano, the Pro
  Micro, the ATtiny85 and the Digispark) a loop counted in the clock's cycles makes the bits: `Ws2812Pin` below. The
  **RP2350-Zero**'s LED is on GP16, which is SPI0's RX pin, not a TX, so no SPI bus reaches it: `Ws2812Pin` does.

The boards' own LEDs (each board file's `RGB_LED`): GPIO 38 on the ESP32-S3-DevKitC-1 v1.1 (GPIO 48 on v1.0 and on
the USB-C N16R8 clones), GPIO 27 on the ESP32-C5-DevKitC-1, GPIO 8 on the ESP32-C6 SuperMini. Give that pin to
`Ws2812Pin` (below: `esp32s3n16r8-rgb-led` and `esp32c6-rgb-led` do), or as `tx` here with any free pin as `sck`. A
strip powered at 5 V wants a high on DIN of 0.7 × VDD, 3.5 V (the earlier WS2812B datasheet's VIH), so a 3.3 V board
driving it is outside the datasheet: it often works, and a level shifter makes it sure.

Proven by the PC tests (`Ws2812LogicTests`): every channel value's bytes with both timings, decoded back; each chip's
bus clock, and the pulses at that clock against each table, as in the table above; every colour order, RGBW too; the
brightness scale; a chain's buffer after `Set`, `Fill` and `Clear`. And by `Ws2812ProgramTests`: a program using every
member passes `chipsharp check` for the Uno and the Pico and lowers with no heap and no floating point. Both
simulators have a WS2812 chain (`--spi 0=ws2812`, or `sk6812rgbw`: tools/rp2040-sim/devices/ws2812.mjs). It decodes
the bus's bits back into each LED's colour once the line has been low for 280 µs, and checks the bus's clock against
the datasheet's times. On the simulated Pico (`Ws2812SimulatorTests`), an RGB chain on SPI0 and an RGBW one on SPI1
show their colours at 3.29 MHz with every bit within the tables. On the simulated Uno (`UnoWs2812Tests`), the same
program's bytes decode to the same colours, but at the Uno's 2 MHz the chain reports that a 0 is high for 500 ns,
outside every table. No board has run it yet, and no logic analyser has looked at the pulses.

### On a pin the chip times: `Ws2812Pin`

```csharp
Span<byte> colours = stackalloc byte[8 * Ws2812Pin.BytesPerLed];   // 8 LEDs: 24 bytes
var strip = new Ws2812Pin(pin: 2, colours);  // order: Ws2812Order.Grb; timing: Ws2812Timing.V5; every LED off
strip.Brightness = 64;
strip.Set(0, 255, 0, 0);
strip.Show();                                // sets GPIO 2 up as a bit stream, sends, then 300 µs low
```

The same `Set`, `Fill`, `Clear`, `Brightness`, `Count`, colour orders and timings as `Ws2812`; the constructor takes a
pin instead of a bus, and the buffer holds the colours as the LEDs take them (`Ws2812Pin.BytesPerLed`, 3;
`BytesPerRgbwLed`, 4; `Ws2812Pin.BufferSize(count, order)`; `Ws2812Pin.Pixel` works one LED's bytes out). The
constructor touches no hardware; `Show` makes the pin a bit stream at the timing's times (`Bitstream.Open`, which does
nothing the second time) and writes the buffer (`Bitstream.Write`), which keeps the line low for
`Ws2812.ResetMicroseconds` (300 µs) after the last bit. The times (`Ws2812Pin.ZeroHigh`, `OneHigh`, `Period`), in
nanoseconds:

| Timing | Asked for: 0 high / low, 1 high / low | RP2040 (125 MHz) | RP2350 (150 MHz) | ESP32, S3, C3, C6 (RMT, 40 MHz) | ESP32-C5 (RMT, 48 MHz) | Tables met |
|---|---|---|---|---|---|---|
| `V5` | 300 / 950, 625 / 625: the middle of what the WS2812B-V5 and the SK6812 both take, 45 ns or more inside each | 288 / 960, 624 / 624 | 320 / 960, 640 / 640 | 300 / 950, 625 / 625 | 292 / 958, 625 / 625 | WS2812B-V5, SK6812, SK6812RGBW |
| `Classic` | 400 / 850, 800 / 450: the earlier WS2812B's own | 400 / 840, 800 / 440 | 400 / 840, 800 / 440 | 400 / 850, 800 / 450 | 396 / 854, 792 / 458 | WS2812B before V5 |

Each chip makes every edge on a cycle of its clock (a tick of the ESP chips' RMT), 40 ns or more inside each table
([Bit streams](../hardware/bitstream.md) says how). The AVRs make each to a cycle of theirs, inside each table too:
`V5` 313 / 938, 625 / 625 and `Classic` 375 / 875, 813 / 438 at 16 MHz (the Uno, the Nano, the Pro Micro), 250 / 1000,
625 / 625 and 375 / 875, 750 / 500 at 8 MHz (`atmega328p-bare`, `attiny85`), 303 / 909, 606 / 606 and 424 / 848, 788 /
485 at the Digispark's 16.5 MHz, with interrupts off while the bits go ([The
AVRs](../hardware/bitstream.md#the-avrs-atmega328p-atmega32u4-attiny85)). Only a chip with a bit stream has
`Ws2812Pin` (`"bitstream": true`: the Pico, the Pico W, the RP2350-Zero, every ESP32, ESP32-S3, C3, C5 and C6 board,
and the boards of the ATmega328P, the ATmega32U4 and the ATtiny85); `chipsharp check` refuses it on every other, where
`Ws2812` over SPI goes on working as before (a program that uses one has nothing of the other). It also refuses a
constant pin the board keeps for itself, given to `new Ws2812Pin(...)` as to `Bitstream` (the board file's
`"pinFunctions"."bitstream"`):

```
GPIO 12 cannot be a bit stream on the target 'esp32c6-supermini': 1 place in the top-level statements (IL_0014). GPIO 12 is the USB D- of the board's USB-C port (the chip's USB Serial/JTAG: the console, and the only way to flash). A bit stream can be GPIO 0 to 9 or 14 to 23.
```

Chains at once: 8 on the RP chips (a state machine each) and the ESP32 (the RMT's 8 channels), 4 on the ESP32-S3, 2 on
the C3, C5 and C6 (their RMT's TX channels), any number on the AVRs. Flash: the Pico's `pico-ws2812` (8 LEDs) is 6.4
KB and 208 bytes of RAM, the RP2350-Zero's `rp2350zero-rgb-led` 6.1 KB and 236 bytes, the Uno's `uno-ws2812-ring` (16
LEDs on D6) 5.6 KB and 78 bytes; `Bitstream` with its failure messages is most of it. The ESP boards' sizes are in
[Bit streams](../hardware/bitstream.md) and the examples' READMEs.

Why a second struct rather than a second constructor of `Ws2812`: ChipSharp compiles what a program's calls reach, and
one `Show` for both ways would reach both `Spi.Write` and `Bitstream.Write` in every program, so every chip without a
bit stream would refuse `Ws2812` over SPI too, and link code it cannot run. Two structs keep each way's code, and its
chips, its own; `Ws2812`'s compiled code is as it was.

Proven, not yet on a real board: on the PC (`Ws2812PinLogicTests`, `Ws2812PinProgramTests`) the bytes of every order
and RGBW, the brightness, a chain after `Set`, `Fill` and `Clear`; each timing's times against the tables, and the PIO's
divider and parts each chip makes of them; `chipsharp check` passing on every board with a bit stream and refusing
every other, and refusing a pin the board keeps (`BitstreamPinCheckTests`). In the simulators, a WS2812 chain on a pin
(`--pin 2=ws2812`, `ws2812-classic`, `sk6812rgbw`: tools/rp2040-sim/devices/ws2812-pin.mjs, and chipsim's own,
src/ChipSharp.Simulators/Devices/Ws2812Pin.cs) watches the pin's edges with their times, decodes the bits by the
tables' highs, shows each frame's colours once the line has been low for the reset, prints the bits' highs and lows,
and reports any outside the tables (WS2812B-V5 and SK6812 for `ws2812`). On the simulated Pico (rp2040js's PIO, run by
the harness cycle by cycle in simulated time: `Ws2812PinSimulatorTests`) and RP2350-Zero (rp2350js's own PIO:
`Rp2350Ws2812Tests`), five chains at once (RGB, RGBW, `Classic`, two on `Bitstream` itself, the fifth PIO1's) show
their colours with every bit within the tables; the examples `pico-ws2812` (a dot running along 8 LEDs on GPIO 2) and
`rp2350zero-rgb-led` (the board's own LED cycling six colours) run there too. In chipsim, whose RMT models drive the
ESP chips' pins, the same on the ESP32 (`Esp32BitstreamTests`), the ESP32-S3 (`Esp32s3Ws2812Tests`, with
`esp32s3n16r8-rgb-led`), the C3, the C5 and the C6 (`Esp32c3Ws2812Tests`, `Esp32c5Ws2812Tests`, `Esp32c6Ws2812Tests`;
the C6 SuperMini's `esp32c6-rgb-led`). In tools/avr-sim (`--pin D6=ws2812`: `AvrBitstreamSimulatorTests`), the AVRs'
loops on the Uno, the ATmega328P at 8 MHz, the Pro Micro, the ATtiny85 and the Digispark, a `V5` chain and a `Classic`
one, every bit one width and within the tables; and `uno-ws2812-ring`, a dot running round 16 LEDs on the Uno's D6.
chipsim's AVR chips print the same for each of those runs (`chipsim atmega328p Name.hex --pin D6=ws2812`;
`tests/scenarios/avr`).

## APA102 and SK9822 LEDs

A strip or chain of APA102 LEDs ("DotStar") or SK9822 ones, which take the same data, on an SPI bus: the clock to the
LEDs' CI, TX to their DI. Unlike a WS2812 they have a clock wire, so nothing is asked of the chip's timing: any SPI clock
up to the LEDs' works, on every chip with SPI, the Uno too: `Apa102` in `ChipSharp.Components`, a `ref struct` over a
buffer of the program's, 4 bytes an LED (`Apa102.BytesPerLed`), with `Ws2812`'s members and colours:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: Apa102.Frequency, mode: Apa102.Mode);   // 4 MHz, mode 0
Span<byte> frames = stackalloc byte[30 * Apa102.BytesPerLed];
var strip = new Apa102(bus: 0, frames);
strip.Current = 8;                                   // the LEDs' own brightness, 0 to 31
for (var i = 0; i < strip.Count; i++)
{
    strip.Set(i, new Hsv(hue: i * 360 / strip.Count));
}

strip.Show();
```

| Member | What it does |
|---|---|
| `new Apa102(bus, frames, order = Ws2812Order.Bgr)` | The chain, as long as the buffer holds; every LED off. The order of the colour bytes (`Bgr`, the APA102's and the SK9822's) |
| `Set(index, color)`, `Set(index, red, green, blue)`, `Fill(...)`, `Clear()`, `Show()` | As `Ws2812`'s: a colour by name, `Rgb` or `Hsv`; `Show` sends the chain |
| `Brightness`, `Current` | The colours' scale (0 to 255, as `Ws2812`'s), and the LEDs' own 5-bit brightness (0 to 31) for the LEDs set after |
| `Apa102.Pixel`, `BufferSize`, `EndBytes` | An LED's frame, the buffer's size, the zero bytes after the frames |

`Show` sends a start frame of 32 zero bits, the LEDs' frames (three 1 bits and 5 bits of brightness, then blue, green,
red), a reset frame of 32 zero bits that the SK9822 shows its colours at, and (n + 15) / 16 zero bytes so the data
reaches the far end of a chain of n (Shiji Lighting's APA102 datasheet; Tim's articles at cpldcpu.com on the APA102,
2014, and on the SK9822, 2016). `Current` sets an SK9822's current, so a dim colour keeps its 256 steps; on an APA102 it
is a slow PWM over the colours' own. The LEDs run on 5 V and want about 3.5 V on DI and CI: from a 3.3 V chip through a
74AHCT125 (a short strip often works without). Flash, what each adds to a program's flash, in bytes, over the same
program's own `Spi.Write` and `Spi.WriteByte` (llvm-size of the .elf, text and data), with no RAM of its own:

| Program | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| 8 LEDs: `Current`, `Set`, `Show` | 338 | 120 | 184 | 136 |

Proven so far: everything but `Show` runs on .NET; the simulated Pico (and the Uno, whose avr-sim shares the device) runs
the driver against a model of the chain (`--spi 0=apa102`, tools/rp2040-sim/devices/apa102.mjs), which finds each frame in
the bus's bytes, prints each LED's colour and brightness, and says when the start or the end is too short;
`examples/pico-apa102` and `examples/uno-apa102` run there, and `uno-apa102` prints the same in chipsim (`chipsim
atmega328p UnoApa102.hex --spi 0=apa102`, `src/ChipSharp.Simulators/Devices/Apa102.cs`). Real LEDs will be its first real run.
