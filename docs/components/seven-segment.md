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
byte bits = SevenSegment.Pattern(7);                 // 7: A, B and C (bits 0 to 2), e.g. for a 74HC595 over SPI
```

| Member | What it does |
|---|---|
| `new SevenSegment(firstPin, commonAnode = false)` | A display with A to G on `firstPin` to `firstPin + 6` and no DP: makes those pins outputs and the display blank |
| `new SevenSegment(a, b, c, d, e, f, g, dp = -1, commonAnode = false)` | The same on any pins, with DP on `dp` (-1: none) |
| `Show(digit)`, `Show(character)` | A digit, 0 to 9, or a char: `'0'` to `'9'`, `'A'` to `'F'` (as A b C d E F; `'a'` to `'f'` too), `'-'`, `'_'`, `' '`; on A to G, DP stays as it is |
| `Write(segments)` | Lights the segments whose bits are set, bit 0 for A to bit 6 for G and bit 7 for DP (`0b0111111`, 63, is a 0), the others off |
| `Write(Segments)` | The same, the segments by name: `Write(Segments.B \| Segments.C)` is a 1 (`Segments.A` to `G`, `Point`; [Named options](../hardware/names.md#named-options)) |
| `Point(on)` | The decimal point on or off; nothing without a DP |
| `Blank()` | Every segment off, DP too |
| `SevenSegment.Pattern(digit)`, `Pattern(character)` | The bits alone: 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 for 0 to 9, the byte a 74HC595 takes when its Q0 to Q7 drive A to DP |

A digit outside 0 to 9, or a char it has no shape for, shows as `-`: as with the LCD's `?`, nothing stops the program.
A common-anode display (its COM on 3V3) lights a segment whose pin is low, and the struct turns the levels round. A
display made with `default` rather than `new` has no pins and drives nothing, nor does a pin number outside 0 to 254.
The driver is plain C# over `Pin.Output` and `Pin.Write` (`src/ChipSharp.Components/SevenSegment.cs`), a struct of 9
bytes; the shapes are a table of 16 bytes in flash. Nothing waits, so an interrupt handler can call it. It costs on the
Pico about 120 bytes of flash with its table where a program only shows digits, about 470 with every method (370 and 780
on the Uno; the programs, written again as the first ones were not kept, are in
[tools/size-tables](../../tools/size-tables/measure.cs)), and nothing in a program that does not use it. A real display
needs a resistor for each segment (220 ohm on 3.3 V); Wokwi's needs none.

## Several digits, lit one at a time: `SevenSegmentDigits`

The 4-digit displays with 12 pins (the 5461AS and its kin, in the starter kits) have 8 segment pins that every digit
shares and one common pin for each digit. Only one digit can show its own segments at a time, so `SevenSegmentDigits`
lights the digits one after another, so fast that the eye sees all of them at once (a scan). It drives 2 to 8 digits,
common cathode or common anode, with the decimal points, a struct with no heap:

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);   // A to DP on D2 to D9, digits on D10 to D13
var count = 0;
display.Number(count);
for (var ticks = 1; ; ticks++)
{
    display.Refresh();                       // the next digit on
    Timing.DelayMicroseconds(2000);          // every 2 ms: each digit 125 times a second
    if (ticks % 500 == 0)                    // 500 refreshes: about a second
    {
        display.Number(++count);
    }
}
```

| Member | What it does |
|---|---|
| `new SevenSegmentDigits(firstSegment, firstDigit, digits, commonAnode = false, transistors = false)` | A display with A, B, C, D, E, F, G and DP on `firstSegment` to `firstSegment + 7` and its `digits` (2 to 8) digit pins from `firstDigit` on, the leftmost first. Touches no pin |
| `new SevenSegmentDigits(segments, digits, commonAnode = false, transistors = false)` | The same on any pins: `segments: [2, 3, 4, 5, 6, 7, 8, 9]` in the order A to DP (7 pins for a display without DP, -1 for one not wired), `digits: [10, 11, 12, 13]` the leftmost first |
| `SevenSegmentDigits.Shifted(digits, commonAnode = false, transistors = false)` | A display through two 74HC595s, three pins in all (below) |
| `Refresh()` | The next digit on: the lit digit off, the next one's segments on the segment pins, that digit on. The first call drives every pin to its off level and only then makes it an output |
| `Refresh(ref chain)` | The same through a chain of two 74HC595s (`Hc595`) |
| `Number(value, leadingZeros = false)` | A number in decimal, right-aligned: blank (or zeros) on the left, '-' before a negative one, a '-' on every digit for one that does not fit |
| `Time(hours, minutes, colon = true)` | "12.34" on the 4 leftmost digits, the point of digit 1 between hours and minutes |
| `Text(text)` | Chars from the left, a char a digit; a '.' lights the point of the digit before it ("1.2.3.4" fits 4 digits) |
| `Digit(position, value, point = false)` | 0 to 9 (10 to 15 as A b C d E F) at a position, 0 the leftmost |
| `Write(position, segments)` | Raw segments at a position, bit 0 for A to bit 7 for DP, as `SevenSegment.Pattern` gives them |
| `Write(position, Segments)` | The same, by name: `Write(0, Segments.G)` is a '-' |
| `Point(position, on)` | One digit's point on or off, its segments as they are |
| `Blank()` | Every digit dark |
| `Segments(position)`, `Count` | What a digit shows; the digits |
| `SevenSegmentDigits.Pattern(character)` | The segments of a char: `SevenSegment`'s digits and A to F, and the letters of the SevSeg Arduino library's table (A b C d E F G H I J L n O P q r S t U y Z; K and X as H, V as U, M and W blank), '.' the point, '*' and '°' a degree sign, '-' for a char with no shape |

Nothing shows until the program calls `Refresh`, and a digit stays lit until the next call: call it every 1 to 3 ms, or
more often. Each digit has to come round some 60 to 100 times a second not to flicker: a refresh every 4 ms or less for
4 digits, every 2 ms for 8. A wait longer than that in the loop (a `Timing.DelayMilliseconds(1000)`) leaves one digit
lit and the others dark: count the refreshes instead, as above, or read `DateTime.Now` or a `Stopwatch`. Each digit is
lit for its share of the time (a quarter on 4 digits), so it is dimmer than a single digit on its own pins.

### Why the program calls `Refresh`

A timer could call it, but the timer event belongs to the program: a program has one `[Interrupt(Event.Timer)]` method,
and a driver that started the timer would take it away from the program and from every other part. A handler that
refreshed a display the program also writes would share a struct with `Main`, which `chipsharp check` refuses: a struct
cannot be `volatile`, and the chip writes it field by field, so the handler could show half of a new number. A call in
the program's loop works on every chip, needs no interrupt, and costs nothing when the program does not make it.

### From the timer

A program whose loop waits longer can still refresh from its own timer handler: the display lives in a static field
that the handler alone uses, made where it is declared (before `Main` runs), and `Main` hands it the number through a
`volatile int` (`chipsharp check` passes this, and refuses the same program when `Main` touches the display):

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

partial class Program
{
    static SevenSegmentDigits display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
    static volatile int count;
    static int shown = -1;

    static void Main()
    {
        Timing.EveryMicroseconds(2000);      // the handler every 2 ms
        while (true)
        {
            count++;
            Timing.DelayMilliseconds(1000);  // the display keeps going meanwhile
        }
    }

    [Interrupt(Event.Timer)]
    static void Scan()
    {
        var now = count;
        if (now != shown)                    // a new number: work its digits out once
        {
            display.Number(now);
            shown = now;
        }

        display.Refresh();
    }
}
```

### Wiring a 4-digit display on the Uno

The pins of a 5461AS, as the KYX-5461AS's table has them: 1 E, 2 D, 3 DP, 4 C, 5 G, 6 digit 4, 7 B, 8 digit 3, 9
digit 2, 10 F, 11 A, 12 digit 1. On most such displays pins 1 to 6 run along the bottom edge from the left, under the
decimal points, and 7 to 12 along the top edge from the right; check your display's sheet. For
`new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4)`:

| Display pin | Is | Uno |
|---|---|---|
| 11 | A | D2, through 1 kOhm |
| 7 | B | D3, through 1 kOhm |
| 4 | C | D4, through 1 kOhm |
| 2 | D | D5, through 1 kOhm |
| 1 | E | D6, through 1 kOhm |
| 10 | F | D7, through 1 kOhm |
| 5 | G | D8, through 1 kOhm |
| 3 | DP | D9, through 1 kOhm |
| 12 | digit 1 (leftmost) | D10 |
| 9 | digit 2 | D11 |
| 8 | digit 3 | D12 |
| 6 | digit 4 | D13 |

A resistor on each segment pin, none on the digit pins: a digit pin carries up to 8 segments at once. At 5 V through
1 kOhm a red segment takes some 3 mA, a whole digit 24 mA, within the ATmega328P's 40 mA a pin (its datasheet's absolute
maximum); smaller resistors make the digits brighter but a digit pin hotter than that. For brighter digits put a
transistor on each digit pin (an NPN under a common cathode, a PNP over a common anode) and say `transistors: true`,
which turns the digit pins' level round. A 5461AS is a common cathode, a 5461BS a common anode (the letters as the
1088 matrices' sheet uses them, "yin" AS and "yang" BS; XLITX lists its 5461BS as common anode): if nothing lights, say
`commonAnode: true`.

### Through two 74HC595s

Two 74HC595s in a chain take the 12 pins down to three, with `Hc595`: the first chip (its SER on the board's data pin)
drives the segments, Q0 A to Q7 DP, each through its resistor; its QH' goes to the second chip's SER, whose Q0 to Q3
drive digits 1 to 4. Both chips share SRCLK (clock) and RCLK (latch); OE to GND, SRCLR to 5V. Each refresh sends the two
bytes and latches them together:

```csharp
var chain = Hc595.Pins(data: 2, clock: 3, latch: 4, count: 2);   // or over SPI: new Hc595(bus: 0, latch: 10, count: 2)
var display = SevenSegmentDigits.Shifted(digits: 4);
display.Number(1234);
while (true)
{
    display.Refresh(ref chain);
    Timing.DelayMicroseconds(2000);
}
```

A 74HC595 output takes at most 35 mA and a chip 70 mA in all (TI's SN74HC595 datasheet, Absolute Maximum Ratings), so
the 1 kOhm resistors (24 mA for a whole digit on one output of the second chip) keep within it.

### How far it is proven

On the PC, with fake pins that record every change: the first refresh's pins (each at its off level before it is an
output), the order of a full round (a digit off before the segments change, the next on after), the levels of the four
wirings, the two bytes a 74HC595 chain is sent, and what `Number`, `Time`, `Text`, `Digit`, `Point` and `Pattern` show;
`chipsharp check` passes it with no heap for the Uno and the CH32V003, and a display refreshed from the timer as above.
On the simulated Uno (avr8js, `tools/avr-sim`, run by hand, no test yet) a program of `Number` and a refresh every 2 ms
shows the scan on the pins: D10 low for 2.2 ms, D10 high, the next digit's segments, D11 low, and so on. **Not yet tried
on a real board.**

Plain C# over `Pin` (`src/ChipSharp.Components/SevenSegmentDigits.cs`; the scan, which the 8x8 matrix shares, in
`LedScan.cs`). A struct of 27 bytes on a chip; nothing waits and nothing allocates. A program of `Number` and
`Refresh` (the counter above) adds some 2.7 KB to the Uno's flash over its own pin and timing calls, 0.5 KB of it the
32-bit division of `Number` (shared with `Tm1637`); the letters are a table of 26 bytes in flash. `SevenSegment` and its
programs are as they were, byte for byte.
