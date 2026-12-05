# 7-segment display

A 7-segment display with a pin for each segment (A to G, and the decimal point, DP, when it has a pin of its own),
common cathode or common anode: `SevenSegment` in `ChipSharp.Components`, a struct, so a program has as many as it has
displays, with no heap (`examples/pico-seven-segment`):

```csharp
var count = new SevenSegment(firstPin: 2);           // A to G on GPIO 2 to 8, common cathode: the pins outputs, blank
var other = new SevenSegment(a: 10, b: 11, c: 12, d: 13, e: 14, f: 15, g: 16, dp: 17, commonAnode: true);
count.Show(7);                                       // a digit, 0 to 9
other.Show('F');                                     // '0' to '9', A b C d E F, '-', '_', ' '
other.Point(true);                                   // the decimal point
byte bits = SevenSegment.Pattern(7);                 // 0x07, A, B and C: e.g. for a 74HC595 over SPI
```

| Member | What it does |
|---|---|
| `new SevenSegment(firstPin, commonAnode = false)` | A display with A to G on `firstPin` to `firstPin + 6` and no DP: makes those pins outputs and the display blank |
| `new SevenSegment(a, b, c, d, e, f, g, dp = -1, commonAnode = false)` | The same on any pins, with DP on `dp` (-1: none) |
| `Show(digit)`, `Show(character)` | A digit, 0 to 9, or a char: `'0'` to `'9'`, `'A'` to `'F'` (as A b C d E F; `'a'` to `'f'` too), `'-'`, `'_'`, `' '`; on A to G, DP stays as it is |
| `Write(segments)` | Lights the segments whose bits are set, bit 0 for A to bit 6 for G and bit 7 for DP (`0b0111111`, 0x3F, is a 0), the others off |
| `Point(on)` | The decimal point on or off; nothing without a DP |
| `Blank()` | Every segment off, DP too |
| `SevenSegment.Pattern(digit)`, `Pattern(character)` | The bits alone: 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F for 0 to 9, the byte a 74HC595 takes when its Q0 to Q7 drive A to DP |

A digit outside 0 to 9, or a char it has no shape for, shows as `-`: as with the LCD's `?`, nothing stops the program.
A common-anode display (its COM on 3V3) lights a segment whose pin is low, and the struct turns the levels round. A
display made with `default` rather than `new` has no pins and drives nothing, nor does a pin number outside 0 to 254.
The driver is plain C# over `Pin.Output` and `Pin.Write` (`src/ChipSharp.Components/SevenSegment.cs`), a struct of 9
bytes; the shapes are a table of 16 bytes in flash. Nothing waits, so an interrupt handler can call it. It costs about
150 bytes of flash with its table where a program only shows digits (the example), about 420 with every method, and
nothing in a program that does not use it. A real display needs a resistor for each segment (220 ohm on 3.3 V);
Wokwi's needs none.
