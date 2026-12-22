using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A display of 2 to 8 seven-segment digits that share their segment pins, with one select (common) pin for each digit,
/// as the 4-digit displays with 12 pins are wired (the 5461AS and its kin): the digits are lit one at a time (a scan).
/// Make one with its pins, give it what to show, and call <see cref="Refresh()"/> over and over, so fast that the eye
/// sees every digit lit at once:
/// <code>
/// var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);  // A to DP on D2 to D9, digits on D10 to D13
/// display.Number(1234);
/// while (true)
/// {
///     display.Refresh();                       // the next digit on: call it every 1 to 3 ms, or more often
///     Timing.DelayMilliseconds(2);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The refresh is the program's to call, not a timer's, for three reasons. The timer event belongs to the program: it
/// has one <c>[Interrupt(Event.Timer)]</c> method, and a driver that started the timer would take it from the program and
/// from the other parts. A handler that refreshed a display the program also writes would share a struct with
/// <c>Main</c>, which <c>chipsharp check</c> refuses (a struct cannot be volatile, and the chip writes it field by field,
/// so the handler could show half of a number). And a call in the program's loop runs on every chip, needs no interrupt
/// and costs nothing when the program does not call it. A program whose loop waits longer than a few milliseconds can
/// still refresh from its own timer handler: it keeps the display in a static field that the handler alone uses (made
/// where it is declared, before <c>Main</c>) and gives it the number through a <c>volatile int</c>
/// (docs/components/seven-segment.md, "From the timer").
/// </para>
/// <para>
/// Each refresh turns the lit digit off, puts the next digit's segments on the segment pins, then turns that digit on, so
/// no digit shows another's segments for a moment (ghosting). Every digit has to come round at least some 60 to 100
/// times a second not to flicker: a refresh every 4 ms or less for 4 digits, every 2 ms for 8. Each digit is lit for a
/// share of the time (a quarter on 4 digits), so it is dimmer than a digit lit alone. Digit 0 is the leftmost, the first
/// select pin given; the segments are bit 0 for A to bit 6 for G and bit 7 for DP, as <see cref="SevenSegment"/> has
/// them, and the digits and A to F are its shapes. The letters are SevSeg's (Dean Reading's Arduino library,
/// SevSeg.cpp's character table): A b C d E F G H I J L n O P q r S t U y Z, K and X as H, V as U, M and W blank;
/// '-' for a char with no shape.
/// </para>
/// <para>
/// The levels: a common-cathode display (its digit pins to the chip) lights a segment whose pin is high while its digit
/// pin is low; a common-anode one the other way round. A digit pin carries the current of up to 8 segments at once:
/// at 5 V through 1 kOhm each that is some 3 mA a segment and 24 mA a digit, within the ATmega328P's 40 mA a pin (its
/// datasheet's absolute maximum; 20 mA is its test condition). For brighter digits put a transistor on each digit pin
/// (an NPN under a common cathode, a PNP over a common anode) and say <c>transistors: true</c>, which turns the digit
/// pins' level round. Through two 74HC595s in a chain (<see cref="Shifted"/>, <see cref="Refresh(ref Hc595)"/>) a
/// display takes three pins: the first chip's Q0 to Q7 drive A to DP, the second's Q0 to Q7 digits 0 to 7.
/// </para>
/// <para>
/// A struct of 27 bytes on a chip (the pins and the digits' segments, a byte each), no heap: several displays at once,
/// on a chip without a heap too. <c>new</c> keeps the pins and touches none of them; the first <see cref="Refresh()"/>
/// drives each one to its off level and only then makes it an output. Keep a display in one place (a local, or a static field that is not
/// readonly) and pass it with <c>ref</c>: a copy keeps its own digits. One made with <c>default</c> has no digits and
/// drives nothing; a pin below 0 or above 254 is no pin (a display without DP: -1 for it). Nothing waits and nothing
/// allocates; a position outside the display is ignored.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, with fake pins, the order of every pin change of the first refreshes and of a
/// full round (the pins set up at their off levels first, a digit off before the segments change), the levels of the
/// four wirings (common cathode or anode, with or without transistors), the two bytes a 74HC595 chain is sent, and what
/// <see cref="Number"/>, <see cref="Time"/>, <see cref="Text(ReadOnlySpan{char})"/> and <see cref="Pattern"/> show;
/// <c>chipsharp check</c> passes it, with no heap, in a program for the Uno. Runs in the simulators and on boards come
/// later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin"/> (through <see cref="BoardPins"/>): ChipSharp compiles what a program calls of it with
/// the program, and nothing of it into one that does not. Everything but <see cref="Refresh()"/> runs on .NET too;
/// <see cref="Refresh()"/> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct SevenSegmentDigits
{
    /// <summary>The digits a display has, at most.</summary>
    public const int MaxDigits = LedScan.MaxCount;

    private const byte PointBit = 0x80;

    private LedScan _scan;

    /// <summary>
    /// A display whose segments A, B, C, D, E, F, G and DP are on the pins <paramref name="firstSegment"/> to
    /// <paramref name="firstSegment"/> + 7 (e.g. D2 to D9) and whose <paramref name="digits"/> digit pins (2 to 8), the
    /// leftmost first, are on <paramref name="firstDigit"/> onwards (e.g. D10 to D13). Touches no pin.
    /// </summary>
    public SevenSegmentDigits(int firstSegment, int firstDigit, int digits, bool commonAnode = false,
        bool transistors = false)
    {
        _scan = new LedScan(firstSegment, firstDigit, digits, commonAnode, transistors);
    }

    /// <summary>
    /// A display whose segments A, B, C, D, E, F, G and DP are on <paramref name="segments"/> (in that order; 7 pins for
    /// one without DP, -1 for one not wired) and whose digit pins, the leftmost first, are <paramref name="digits"/> (2 to
    /// 8): <c>new SevenSegmentDigits(segments: [2, 3, 4, 5, 6, 7, 8, 9], digits: [10, 11, 12, 13])</c>. Touches no pin.
    /// </summary>
    public SevenSegmentDigits(ReadOnlySpan<int> segments, ReadOnlySpan<int> digits, bool commonAnode = false,
        bool transistors = false)
    {
        _scan = new LedScan(segments, digits, commonAnode, transistors);
    }

    private SevenSegmentDigits(LedScan scan) => _scan = scan;

    /// <summary>
    /// A display of <paramref name="digits"/> digits (2 to 8) through two 74HC595s in a chain, with no pins of its own:
    /// the program makes the chain (<c>Hc595.Pins(data, clock, latch, count: 2)</c>, or over SPI) and refreshes the
    /// display with <see cref="Refresh(ref Hc595)"/>. The first chip's Q0 to Q7 drive A to DP, the second's Q0 to Q7 the
    /// digits, the leftmost on Q0.
    /// </summary>
    public static SevenSegmentDigits Shifted(int digits, bool commonAnode = false, bool transistors = false) =>
        new(LedScan.Shifted(digits, commonAnode, transistors));

    /// <summary>The digits: 0 for one made with <c>default</c>.</summary>
    public readonly int Count => _scan.Count;

    /// <summary>
    /// The next digit on: the lit one off, the next one's segments on the segment pins, that digit on. The first call sets
    /// every pin up (its off level, then an output) and lights digit 0. Call it every 1 to 3 ms, or more often.
    /// </summary>
    public void Refresh()
    {
        var pins = default(BoardPins);
        _scan.Refresh(ref pins);
    }

    /// <summary>
    /// The next digit on, through the 74HC595s of <paramref name="chain"/> (two in a chain; a display made with
    /// <see cref="Shifted"/>): its segments to the first chip, its select to the second, latched together.
    /// </summary>
    public void Refresh(ref Hc595 chain) => _scan.Refresh(ref chain);

    /// <summary><see cref="Refresh()"/> through <paramref name="pins"/>: on .NET, fake pins that record what a refresh does.</summary>
    public void Refresh<TPins>(ref TPins pins) where TPins : struct, IPins => _scan.Refresh(ref pins);

    /// <summary>
    /// <paramref name="value"/> in decimal, right-aligned on all the digits: blank on the left, or zeros when
    /// <paramref name="leadingZeros"/>; '-' before a negative one; a '-' on every digit for one that does not fit (as
    /// <see cref="Tm1637.Digits(int, bool, Span{byte})"/> works it out).
    /// </summary>
    public void Number(int value, bool leadingZeros = false)
    {
        Span<byte> digits = stackalloc byte[MaxDigits];
        var shown = digits[.._scan.Count];
        Tm1637.Digits(value, leadingZeros, shown);
        _scan.Show(shown);
    }

    /// <summary>
    /// A time on the 4 leftmost digits: <paramref name="hours"/> and <paramref name="minutes"/> with two digits each,
    /// the point of digit 1 between them when <paramref name="colon"/> ("09.05"); a '-' on the four for a number
    /// outside 0 to 99, the digits after them blank.
    /// </summary>
    public void Time(int hours, int minutes, bool colon = true)
    {
        Span<byte> digits = stackalloc byte[MaxDigits];
        digits.Clear();
        Tm1637.Digits(hours, minutes, colon, digits);
        _scan.Show(digits);
    }

    /// <summary>
    /// <paramref name="text"/> from the leftmost digit, a char a digit (<see cref="Pattern"/>'s shapes); a '.' lights the
    /// point of the digit before it (on a digit of its own at the start, or after another '.'); blank where the text is
    /// shorter, cut off where it is longer.
    /// </summary>
    public void Text(ReadOnlySpan<char> text)
    {
        Span<byte> digits = stackalloc byte[MaxDigits];
        digits.Clear();
        var at = 0;
        for (var i = 0; i < text.Length; i++)
        {
            at = Put(text[i], digits, at, _scan.Count);
        }

        _scan.Show(digits);
    }

    /// <summary>Shows <paramref name="text"/> as the span overload does; blank for null.</summary>
    public void Text(string text)
    {
        Span<byte> digits = stackalloc byte[MaxDigits];
        digits.Clear();
        var at = 0;
        for (var i = 0; text is not null && i < text.Length; i++)
        {
            at = Put(text[i], digits, at, _scan.Count);
        }

        _scan.Show(digits);
    }

    /// <summary>
    /// <paramref name="value"/> at <paramref name="position"/> (0 the leftmost digit): 0 to 9, or 10 to 15 as A b C d E F
    /// ('-' for any other), with the point when <paramref name="point"/>.
    /// </summary>
    public void Digit(int position, int value, bool point = false)
    {
        var shape = value is >= 10 and <= 15 ? SevenSegment.Pattern((char)('A' + value - 10)) : SevenSegment.Pattern(value);
        _scan.Show(position, shape | (point ? PointBit : 0));
    }

    /// <summary>
    /// The segments of <paramref name="segments"/> at <paramref name="position"/> (0 the leftmost digit), bit 0 for A to
    /// bit 6 for G and bit 7 for DP, as <see cref="SevenSegment.Pattern(int)"/> gives them; the others off.
    /// </summary>
    public void Write(int position, int segments) => _scan.Show(position, segments);

    /// <summary>
    /// The segments named in <paramref name="segments"/> at <paramref name="position"/> (0 the leftmost digit), the
    /// others off, as <see cref="Write(int, int)"/> does: <c>digits.Write(0, Segments.G)</c> shows a '-'.
    /// </summary>
    public void Write(int position, Segments segments) => _scan.Show(position, (int)segments);

    /// <summary>The point of the digit at <paramref name="position"/> on (true) or off; its segments stay.</summary>
    public void Point(int position, bool on)
    {
        var segments = _scan.Shown(position);
        _scan.Show(position, on ? segments | PointBit : segments & ~PointBit);
    }

    /// <summary>Every digit off, its point too: dark from the next refresh on.</summary>
    public void Blank() => _scan.Clear();

    /// <summary>The segments the digit at <paramref name="position"/> shows (0 for a position outside the display).</summary>
    public readonly byte Segments(int position) => _scan.Shown(position);

    /// <summary>
    /// The segments that show <paramref name="character"/>, bit 0 for A to bit 6 for G: <see cref="SevenSegment.Pattern(char)"/>'s
    /// digits, A to F, '-', '_' and ' ', and the other letters SevSeg's table has, upper and lower case alike (G 0x3D,
    /// H 0x76, I 0x30, J 0x0E, K as H, L 0x38, M blank, n 0x54, O 0x3F, P 0x73, q 0x67, r 0x50, S 0x6D, t 0x78, U 0x3E,
    /// V as U, W blank, X as H, y 0x6E, Z 0x5B); '.' the point alone (0x80), '*' and '°' a degree sign (0x63); '-' for
    /// any other char.
    /// </summary>
    public static byte Pattern(char character)
    {
        // 'A' to 'Z' and 'a' to 'z' alike: setting bit 5 makes an upper-case letter lower-case
        var letter = character | 0x20;
        if (letter is >= 'a' and <= 'z')
        {
            return Letters[letter - 'a'];
        }

        return character switch
        {
            '.' => PointBit,
            '*' or '°' => 0x63,
            _ => SevenSegment.Pattern(character),
        };
    }

    /// <summary>
    /// SevSeg's letters, A to Z (its digitCodeMap, entries 10 to 35): A to F are <see cref="SevenSegment"/>'s hex
    /// shapes; constant data, in flash.
    /// </summary>
    private static ReadOnlySpan<byte> Letters =>
    [
        0x77, 0x7C, 0x39, 0x5E, 0x79, 0x71, 0x3D, 0x76, 0x30, 0x0E, 0x76, 0x38, 0x00,
        0x54, 0x3F, 0x73, 0x67, 0x50, 0x6D, 0x78, 0x3E, 0x3E, 0x00, 0x76, 0x6E, 0x5B,
    ];

    /// <summary>
    /// <paramref name="character"/> into <paramref name="digits"/> at <paramref name="at"/> of <paramref name="count"/>:
    /// a '.' onto the digit before when it has no point yet; the next free digit.
    /// </summary>
    private static int Put(char character, Span<byte> digits, int at, int count)
    {
        if (character == '.' && at > 0 && (digits[at - 1] & PointBit) == 0)
        {
            digits[at - 1] |= PointBit;
            return at;
        }

        if (at >= count)
        {
            return at;
        }

        digits[at] = Pattern(character);
        return at + 1;
    }
}
