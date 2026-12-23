# LCD

A character LCD on an I2C backpack is `Lcd`, below; one wired straight to the chip's pins, with no backpack, is
[`LcdPins`](#without-a-backpack-lcdpins).

A character LCD, an HD44780 (a 16x2 "1602", a 20x4 "2004") behind a PCF8574 I2C backpack, usually at address 39
(`LcdAddress.Pcf8574`; 63, `LcdAddress.Pcf8574A`, for a PCF8574A), as Wokwi's `wokwi-lcd1602` with `"pins": "i2c"` is too: `Lcd` in `ChipSharp.Components`
(`using ChipSharp.Components;`, and a reference to `src/ChipSharp.Components`, as `examples/pico-i2c-lcd1602` has):

```csharp
I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);   // the backpack's bus first
if (Lcd.Open(1))                                     // a 1602 behind the usual backpack; false when nothing answers
{
    Lcd.Line(0, "Hello, ChipSharp");                 // the whole row: what was there after the text goes
    Lcd.Write(0, 1, "count");                        // from column 0 of row 1 on; the rest of the row stays
    Lcd.Write(6, 1, 42);                             // a number, digit by digit: no string made
}
```

| Method | What it does |
|---|---|
| `Lcd.Open(bus, address, columns, rows)` | Waits for the display to power up (40 ms), sets it up in 4-bit mode as the HD44780's datasheet does, clears it, turns it and the backlight on (no cursor). `true` when the backpack answered; `false` at once when nothing answers or the size is not one an HD44780 has (1 to 4 rows, at most 40 columns, 20 on more than two rows) |
| `Lcd.Open(bus, address = LcdAddress.Pcf8574, columns = 16, rows = 2)` | The same, the backpack named: `Lcd.Open(bus)` for a 1602 behind the usual backpack (a PCF8574), `Lcd.Open(bus, LcdAddress.Pcf8574A, columns: 20, rows: 4)` for a 2004 behind a PCF8574A one ([Names, not numbers](../hardware/names.md#i2c-parts-by-name)) |
| `Lcd.Clear()` | Every character a space (it waits the 2 ms that takes) |
| `Lcd.Write(column, row, text)` | Writes a string, a `ReadOnlySpan<char>`, a `char` or an `int` from the column on, columns and rows counting from 0 at the top left |
| `Lcd.Line(row, text)` | Writes a string or a span as the whole row: from column 0, then spaces to its end, so nothing of what was there is left (a status line) |
| `Lcd.Backlight(on)` | The backlight on or off; the text stays |
| `Lcd.Character(code, rows)` | Makes character `code` (0 to 7) a picture of your own: 8 rows of 5 pixels from the top, bit 4 the leftmost, each drawn as text with `Picture.Row` ([below](#characters-of-your-own)) |
| `Lcd.WriteCharacter(column, row, code)` | Shows character `code` (0 to 7) at the column of the row |

Text that does not fit is cut off at the end of its row (it never runs on into another row), and a row or column
outside the display shows nothing of it. The display shows ASCII from `' '` to `'~'` as its ROM (A00, the usual one)
has it, but for `'\'` as `¥` and `'~'` as `→`; any other char (`é`, `°`, a line end) shows as `?`. The driver is
plain C# over `I2c.Write` and `Timing` (`src/ChipSharp.Components/Lcd.cs`): the backpack's outputs are P0 RS, P1 RW,
P2 E, P3 the backlight, P4 to P7 D4 to D7 (the common modules' and Wokwi's layout), each character is one transfer of
five bytes followed by the HD44780's 50 us, so any bus clock works (a row of 16 takes about 10 ms at 100 kHz, 3 ms at
400 kHz). Nothing allocates and nothing stops the program: before `Open` (or after one that said `false`) the other
methods do nothing; on a target without I2C, `chipsharp check` names its `I2c` calls. It costs about 1.5 KB of flash
and 8 bytes of RAM on the Pico, 2.3 KB and 50 bytes on the Uno (measured, as the sizes below, with the programs in
[tools/size-tables](../../tools/size-tables/measure.cs)), and nothing in a program that does not call it; `Open` and
`Clear` wait, so an interrupt handler cannot call them. A real 1602 is a 5 V part: on VBUS its text has more contrast,
but the backpack's pull-ups then take SDA and SCL to 5 V, more than the RP2040's pins stand (take them off, or use a 3.3
V display); `examples/pico-i2c-lcd1602` runs it on 3V3. The Uno and the Nano are 5 V boards: there it wires straight to
5V, A4 and A5.

## Characters of your own

The HD44780 has room for 8 characters of the program's own, codes 0 to 7, each 5 pixels wide and 8 high (its CGRAM:
Hitachi ADE-207-272, tables 5 and 6). `Lcd.Character` makes one, its rows drawn as text with `Picture.Row` ('#' a pixel
on, '.' off; [Pictures drawn as text](../hardware/names.md#pictures-drawn-as-text)), and `Lcd.WriteCharacter` shows it:

```csharp
Lcd.Character(0,
    Picture.Row(".#.#."),
    Picture.Row("#####"),
    Picture.Row("#####"),
    Picture.Row(".###."),
    Picture.Row("..#.."),
    Picture.Row("....."),
    Picture.Row("....."),
    Picture.Row("....."));
Lcd.Line(0, "I   C#");
Lcd.WriteCharacter(2, 0, 0);                         // the heart in column 2: "I ♥ C#"
```

The rows are worked out while the program builds (a picture is its 8 bytes, as if written by hand, and no string goes
into the image) and passed on the stack. A row not given is blank; the eighth is where the cursor would be, so most
characters leave it blank. The display keeps them until its power goes off, so a program makes them once, after
`Open`; making one again changes it at once wherever it is shown. Text written with `Write` or `Line` shows the codes 0
to 7 as `?`: `WriteCharacter` is the way to put one on the display. Each character is 9 bytes for the display, about 5
ms at 100 kHz. The simulators' LCD (`--i2c 0:39=lcd1602`) shows such a character as `▯`.

## Without a backpack: LcdPins

The same display with no I2C backpack on it, its own 16-pin header wired to six of the chip's pins: `LcdPins`, a struct
with `Lcd`'s members. It needs no I2C, so it runs on every chip with the pins to spare:

```csharp
using ChipSharp.Components;

var lcd = new LcdPins(rs: 12, enable: 11, d4: 5, d5: 4, d6: 3, d7: 2);   // the order of Arduino's LiquidCrystal
lcd.Open();                                          // a 1602; lcd.Open(columns: 20, rows: 4) for a 2004
lcd.Line(0, "Hello, ChipSharp");
lcd.Write(0, 1, "count");
lcd.Write(6, 1, 42);
```

| Member | What it does |
|---|---|
| `new LcdPins(rs, enable, d4, d5, d6, d7, backlight = -1)` | A display on these pins; touches none yet. `backlight` is a pin that lights the backlight when it is high, through a transistor; -1 when the backlight is wired to the supply |
| `Open(columns = 16, rows = 2)` | Makes the pins outputs, waits for the display to power up, sets it up in 4-bit mode as the HD44780's datasheet does, clears it, turns it and the backlight on (no cursor). `false`, with no pin touched, for a missing pin or a size an HD44780 does not have. It cannot tell whether a display is there: nothing comes back on these pins |
| `Clear()`, `Write(column, row, ...)`, `Line(row, ...)`, `Character(code, rows)`, `WriteCharacter(column, row, code)` | As `Lcd`'s, above: the same text, cut at the end of its row, and the same characters of your own |
| `Backlight(on)` | The backlight on or off, when it has a pin |

The display's header, pin by pin (the numbers are printed on most modules):

| LCD pin | To |
|---|---|
| 1 VSS, 5 RW, 16 K | GND. **RW must be on GND**: high, the display drives D4 to D7 itself, at 5 V |
| 2 VDD | 5V (a 3.3 V display: 3V3) |
| 3 V0 | The contrast: the wiper of a 10 kOhm potentiometer between VDD and GND |
| 4 RS, 6 E | The `rs` and `enable` pins |
| 7 to 10, D0 to D3 | Nothing |
| 11 to 14, D4 to D7 | The `d4` to `d7` pins |
| 15 A | The backlight's anode: 5V, through a resistor (220 Ohm) when the module has none. To switch it, a transistor that the `backlight` pin turns on: the backlight takes more than a pin gives |

With RW on GND the chip never sees the display's 5 V, so a 3.3 V board can drive a 5 V display. The datasheet asks for a
high of at least 2.2 V on these pins at a 5 V supply, which 3.3 V is ("DC Characteristics", VIH1).

The display cannot say it is busy with RW on GND, so `LcdPins` waits as long as each byte can take: the datasheet's 37 us
at its slowest oscillator (190 kHz, not the 270 kHz of its table), 61 us in all, and 3 ms to clear the display. A row of
16 takes about 1.2 ms, against 10 ms on the backpack at 100 kHz. `Open` and `Clear` wait longer, so an interrupt handler
cannot call them. Nothing allocates, and before `Open` (or after one that said `false`) the other members do nothing.
Each `LcdPins` is a display of its own (9 bytes), so a program can have two; pass one to a method by `ref`.

A program that opens a 20x4 display and writes two lines, a text and a number takes 4.4 KB of flash on the Uno, 4.8 KB on
the Pico, 5.6 KB on the nRF52840, 4.9 KB on the CH32V003 and 5.1 KB of the STM8S103's 8 KB, and 9.1 KB of IRAM on the
ESP32-S3; a program that only blinks a pin takes 1.2 KB on the Uno and the Pico. The facts are from the HD44780U's
datasheet (Hitachi, ADE-207-272(Z), Rev. 0.0: "Interfacing to the MPU", table 6, "Clock Characteristics", "Bus Timing
Characteristics" and figure 24).

**How far it is proven:** in the Uno's, the Pico's and the RP2350's simulators, on a model of the display on pins
(`--lcd 12,11,5,4,3,2=lcd1602`: [Pins in the simulator](../hardware/simulator.md#pins-in-the-simulator)) that loses a byte
sent while it is busy and says when a pulse is shorter than the datasheet's times: every member shows what it should, no
byte is lost and no pulse is too short. On the ESP32-S3, the nRF52840, the CH32V003 and the STM8S103 it is built only. Not
yet tried on a real board.
