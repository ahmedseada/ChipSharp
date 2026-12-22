using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A MAX7219 (or MAX7221) LED driver on an SPI bus, or a chain of them: the 8x8 LED matrix modules (the blue 4-in-1
/// "FC-16" boards, 32x8 pixels) and the 8-digit 7-segment modules. Open the bus (mode 0, at most 10 MHz), make one with
/// its chip select (LOAD) pin, then <see cref="Open"/> it:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 1_000_000, mode: 0);
/// var matrix = new Max7219(bus: 0, cs: 17, count: 4);  // a 4-in-1 module: 32x8
/// matrix.Open();
/// matrix.Text("Hi!");                                  // a char on each 8x8, from the left
/// var digits = new Max7219(bus: 0, cs: 16);           // an 8-digit 7-segment module
/// digits.Open();
/// digits.Number(-1234);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it drives it, as Maxim's datasheet (19-4452) has it: the chip takes 16-bit words, most significant bit first,
/// on the clock's rising edge: 4 bits it ignores, the register (bits 11 to 8: table 2), the value (bits 7 to 0); the
/// rising edge of LOAD takes the last 16 bits in. A chain passes each word on from DOUT to the next one's DIN, so one
/// transfer is a word for each chip, the first for the chip at the far end, and the chips not written get the no-op
/// word 0x0000 (<see cref="Frame"/>). Device 0 is the first of the chain, the one whose DIN the chip's TX drives: on
/// the 4-in-1 modules, whose input is on the right, the rightmost, as MD_MAX72XX numbers them.
/// </para>
/// <para>
/// <see cref="Open"/> leaves display test (register 0x0F) off, scans all 8 digits (0x0B = 7), decodes none (0x09 = 0:
/// each digit register is 8 raw bits), sets the brightness to 7 of 15 (0x0A), clears the digits and wakes the chips
/// (0x0C = 1), as the datasheet's "initial power-up" and LedControl ask: a MAX7219 powers up in shutdown with its
/// other registers undefined. A matrix's rows are its digit registers 1 to 8, top to bottom, on both layouts
/// supported: on an FC-16 board bit 7 of a row is its leftmost pixel, on a Parola one (Wokwi's
/// <c>wokwi-max7219-matrix</c> by default) bit 0 is (MD_MAX72XX's flags: FC16 rows, columns not reversed; PAROLA rows,
/// columns reversed); the methods here take rows with bit 7 on the left and turn them round for a Parola board
/// (<see cref="Bits"/>). A char is <see cref="Font5x7"/>'s glyph in columns 1 to 5 and rows 0 to 6 of its 8x8
/// (<see cref="Dots"/>).
/// </para>
/// <para>
/// A 7-segment module's digit registers are its digits, 1 the rightmost; with no decoding a digit's bits are D7 the
/// point, D6 A, D5 B, D4 C, D3 D, D2 E, D1 F, D0 G (table 6), the other way round from <see cref="SevenSegment"/>'s
/// bit 0 for A: <see cref="Segments"/> turns one into the other, so it shows what <see cref="SevenSegment.Pattern(int)"/>
/// draws, the hex letters too, which the chip's own Code B decoding does not have.
/// </para>
/// <para>
/// One transfer is 2 bytes for each chip, sent a chip's word at a time while LOAD is low (2 bytes on the stack), so an
/// 8x8 frame of a 4-in-1 module is 8 transfers of 8 bytes. Nothing waits but the bus, nothing allocates and nothing
/// stops the program: a device,
/// row or position outside the chain shows nothing. A struct of 4 bytes (bus, chip select, count, layout);
/// <c>default</c> drives no pin. The MAX7219 is a 5 V part: its inputs want 3.5 V for a high at 5 V, so a 3.3 V
/// board is out of its specification (it mostly works; a level shifter makes it sure).
/// </para>
/// <para>
/// How it is proven, for now: the PC tests check every byte stream it sends against the datasheet's tables and
/// MD_MAX72XX's module types: <see cref="Frame"/> (a chain's transfer, with its no-ops), <see cref="Bits"/> (FC-16 and
/// Parola rows), <see cref="Dots"/> (a char on an 8x8) and <see cref="Segments"/> (the 7-segment bits). Its flash on
/// each chip: the table in docs/components/displays.md. Runs in the simulators and on boards come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/> and <see cref="Pin.Write"/>: ChipSharp compiles what a program calls of it
/// with the program. The static methods run on .NET too; on .NET itself the constructor reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Max7219
{
    /// <summary>The chips in a chain the driver drives, at most: 8 (a transfer of 16 bytes).</summary>
    public const int MaxCount = 8;

    /// <summary>The device of <see cref="Frame"/> that writes every chip of the chain the same word.</summary>
    public const int Every = -1;

    // the registers (datasheet table 2)
    private const int NoOp = 0x00;
    private const int Digit0 = 0x01;           // to 0x08: digit 0 to 7, a matrix's rows 0 to 7
    private const int DecodeMode = 0x09;
    private const int Intensity = 0x0A;
    private const int ScanLimit = 0x0B;
    private const int Shutdown = 0x0C;         // 0 shut down, 1 running
    private const int DisplayTest = 0x0F;      // 1 every LED on

    private readonly byte _bus;
    private readonly byte _cs;                 // the chip select pin + 1: 0 (default) is pin -1, which Pin ignores
    private readonly byte _count;
    private readonly Max7219Layout _layout;

    /// <summary>
    /// The chain of <paramref name="count"/> chips (1 to 8) on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets
    /// up), their LOAD pins on <paramref name="cs"/>, matrices wired as <paramref name="layout"/>: makes the pin an
    /// output, high. Sends nothing yet.
    /// </summary>
    public Max7219(int bus, int cs, int count = 1, Max7219Layout layout = Max7219Layout.Fc16)
    {
        _bus = (byte)bus;
        _cs = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        _count = (byte)(count < 1 ? 1 : count > MaxCount ? MaxCount : count);
        _layout = layout;
        Pin.Output(_cs - 1);
        Pin.Write(_cs - 1, true);
    }

    /// <summary>The chips in the chain.</summary>
    public int Count => _count;

    /// <summary>
    /// Sets every chip up and turns it on, blank: display test off, all 8 digits scanned, no decoding, brightness 7,
    /// every digit (row) 0, then out of shutdown.
    /// </summary>
    public void Open()
    {
        Send(Every, DisplayTest, 0);
        Send(Every, ScanLimit, 7);
        Send(Every, DecodeMode, 0);
        Send(Every, Intensity, 7);
        Clear();
        Send(Every, Shutdown, 1);
    }

    /// <summary>The brightness of every chip, 0 (1/32 of the time) to 15 (31/32: datasheet table 7); clamped.</summary>
    public void Brightness(int level) => Send(Every, Intensity, level < 0 ? 0 : level > 15 ? 15 : level);

    /// <summary>Turns every chip on (true) or shuts it down (false: dark, the digits kept).</summary>
    public void On(bool on) => Send(Every, Shutdown, on ? 1 : 0);

    /// <summary>Every LED of every chip off.</summary>
    public void Clear()
    {
        for (var digit = 0; digit < 8; digit++)
        {
            Send(Every, Digit0 + digit, 0);
        }
    }

    /// <summary>
    /// Row <paramref name="row"/> (0 at the top) of the 8x8 of <paramref name="device"/> (0 the first of the chain):
    /// <paramref name="bits"/>, bit 7 the leftmost pixel.
    /// </summary>
    public void Row(int device, int row, int bits)
    {
        if ((uint)device < _count && (uint)row < 8)
        {
            Send(device, Digit0 + row, Bits(bits, _layout));
        }
    }

    /// <summary><paramref name="character"/> on the 8x8 of <paramref name="device"/> ('?' for a char the font does not have).</summary>
    public void Char(int device, char character)
    {
        if ((uint)device < _count)
        {
            for (var row = 0; row < 8; row++)
            {
                Send(device, Digit0 + row, Bits(Dots(character, row), _layout));
            }
        }
    }

    /// <summary>
    /// <paramref name="text"/> on the chain, a char on each 8x8 from the left: the first on the last device, the far
    /// end of the chain; blank where the text is shorter, cut off where it is longer.
    /// </summary>
    public void Text(ReadOnlySpan<char> text)
    {
        if (_count == 0)
        {
            return;
        }

        for (var row = 0; row < 8; row++)
        {
            // the first word reaches the last device: the leftmost 8x8
            Begin();
            for (var i = 0; i < _count; i++)
            {
                Word(Digit0 + row, Bits(Dots(i < text.Length ? text[i] : ' ', row), _layout));
            }

            End();
        }
    }

    /// <summary>Writes <paramref name="text"/> as the span overload does; blank for null.</summary>
    public void Text(string text)
    {
        // the chars a chain can show, blanks after the text's end: as the span overload shows a shorter text
        Span<char> chars = stackalloc char[MaxCount];
        for (var i = 0; i < MaxCount; i++)
        {
            chars[i] = text is not null && i < text.Length ? text[i] : ' ';
        }

        Text(chars);
    }

    /// <summary>
    /// A picture of the whole chain: 8 bytes for each 8x8 from the left (the rows, top to bottom, bit 7 on the left),
    /// so the first 8 go to the last device; blank where <paramref name="rows"/> is shorter. The rows may be given one
    /// by one, each drawn as text with <see cref="Picture.Row"/>: <c>matrix.Show(Picture.Row(".##..##."), ...)</c>, the
    /// bytes worked out as the program builds and kept on the stack.
    /// </summary>
    public void Show(params ReadOnlySpan<byte> rows)
    {
        if (_count == 0)
        {
            return;
        }

        for (var row = 0; row < 8; row++)
        {
            Begin();
            for (var i = 0; i < _count; i++)
            {
                var at = 8 * i + row;
                Word(Digit0 + row, Bits(at < rows.Length ? rows[at] : 0, _layout));
            }

            End();
        }
    }

    /// <summary>
    /// On a 7-segment module (device 0): <paramref name="value"/> at <paramref name="position"/> (0 the rightmost digit,
    /// to 7), 0 to 9 or 10 to 15 as A b C d E F ('-' for any other), with the point when <paramref name="point"/>.
    /// </summary>
    public void Digit(int position, int value, bool point = false)
    {
        if ((uint)position < 8)
        {
            Send(0, Digit0 + position, Segments(Shape(value) | (point ? 0x80 : 0)));
        }
    }

    /// <summary>
    /// The segments <see cref="Digit"/> shows for <paramref name="value"/>: 0 to 9 as the digits, 10 to 15 as A b C d E F
    /// (<see cref="SevenSegment.Pattern(char)"/>'s letters), '-' for any other.
    /// </summary>
    private static byte Shape(int value) =>
        (uint)(value - 10) < 6 ? SevenSegment.Pattern((char)('A' - 10 + value)) : SevenSegment.Pattern(value);

    /// <summary>
    /// On a 7-segment module (device 0): the segments of <paramref name="segments"/> at <paramref name="position"/>,
    /// bit 0 for A to bit 6 for G and bit 7 for the point, as <see cref="SevenSegment.Pattern(char)"/> gives them.
    /// </summary>
    public void Write(int position, int segments)
    {
        if ((uint)position < 8)
        {
            Send(0, Digit0 + position, Segments(segments));
        }
    }

    /// <summary>
    /// On a 7-segment module (device 0): <paramref name="value"/> in decimal, right-aligned on the 8 digits, '-' before
    /// a negative one, blank on the left; 8 dashes for one that does not fit (below -9,999,999). As
    /// <see cref="Tm1637.Digits(int, bool, Span{byte})"/> works it out.
    /// </summary>
    public void Number(int value)
    {
        Span<byte> digits = stackalloc byte[8];
        Tm1637.Digits(value, false, digits);
        for (var position = 0; position < 8; position++)
        {
            Send(0, Digit0 + position, Segments(digits[7 - position]));
        }
    }

    /// <summary>
    /// One transfer for a chain of <paramref name="count"/> chips (1 to 8) into <paramref name="words"/> (at least
    /// 2 × count bytes): <paramref name="register"/> and <paramref name="data"/> (bits 11 to 8 and 7 to 0 of the word,
    /// most significant byte first) for <paramref name="device"/> (0 the first of the chain, or <see cref="Every"/>),
    /// the no-op word 0x0000 for the others. The first word sent reaches the last chip, so device d's word is bytes
    /// 2 × (count - 1 - d) and the one after.
    /// </summary>
    public static void Frame(int device, int register, int data, int count, Span<byte> words)
    {
        for (var i = 0; i < count; i++)
        {
            var mine = device == Every || device == count - 1 - i;
            words[2 * i] = mine ? (byte)(register & 0x0F) : (byte)NoOp;
            words[2 * i + 1] = mine ? (byte)data : (byte)0;
        }
    }

    /// <summary>
    /// What a digit register of a matrix takes for a row of <paramref name="bits"/> (bit 7 the leftmost pixel): the
    /// bits as they are on an FC-16 board, turned round (bit 7 to bit 0) on a Parola one.
    /// </summary>
    public static byte Bits(int bits, Max7219Layout layout)
    {
        if (layout != Max7219Layout.Parola)
        {
            return (byte)bits;
        }

        var turned = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            turned = (turned << 1) | ((bits >> bit) & 1);
        }

        return (byte)turned;
    }

    /// <summary>
    /// Row <paramref name="row"/> (0 to 7, from the top) of <paramref name="character"/> on an 8x8, bit 7 the leftmost
    /// pixel: <see cref="Font5x7"/>'s glyph in columns 1 to 5 (bits 6 to 2), rows 0 to 6; row 7 and the other columns
    /// blank.
    /// </summary>
    public static byte Dots(char character, int row)
    {
        var dots = 0;
        for (var column = 0; column < Font5x7.Width; column++)
        {
            dots |= ((Font5x7.Column(character, column) >> row) & 1) << (6 - column);
        }

        return (byte)((uint)row < Font5x7.Height ? dots : 0);
    }

    /// <summary>
    /// A digit register's value with no decoding for <paramref name="segments"/>, bit 0 A to bit 6 G and bit 7 the
    /// point (<see cref="SevenSegment"/>'s order): D7 the point, D6 A, D5 B, D4 C, D3 D, D2 E, D1 F, D0 G (datasheet
    /// table 6).
    /// </summary>
    public static byte Segments(int segments)
    {
        var bits = segments & 0x80;
        for (var segment = 0; segment < 7; segment++)
        {
            bits |= ((segments >> segment) & 1) << (6 - segment);
        }

        return (byte)bits;
    }

    /// <summary>
    /// One register of <paramref name="device"/> (or <see cref="Every"/>) written, no-ops to the others: the words of
    /// <see cref="Frame"/>, the far end's first.
    /// </summary>
    private void Send(int device, int register, int data)
    {
        if (_count == 0)
        {
            return;                            // made with default: no pin, no bus
        }

        Begin();
        for (var i = _count - 1; i >= 0; i--)
        {
            var mine = device == Every || device == i;
            Word(mine ? register : NoOp, mine ? data : 0);
        }

        End();
    }

    /// <summary>A transfer's start: LOAD low.</summary>
    private void Begin() => Pin.Write(_cs - 1, false);

    /// <summary>A transfer's end: LOAD high, and each chip takes the last word it was sent.</summary>
    private void End() => Pin.Write(_cs - 1, true);

    /// <summary>
    /// One chip's word, <paramref name="register"/> (bits 3 to 0) and <paramref name="data"/>, most significant byte
    /// first: the words of a transfer go one after the other while LOAD is low, as one write of all of them would.
    /// </summary>
    private void Word(int register, int data)
    {
        Spi.Write(_bus, stackalloc byte[] { (byte)(register & 0x0F), (byte)data });
    }
}

/// <summary>How a MAX7219 matrix module is wired (MD_MAX72XX's module types): which bit of a row is its leftmost pixel.</summary>
public enum Max7219Layout : byte
{
    /// <summary>The blue 4-in-1 "FC-16" boards: digit registers are rows, bit 7 the leftmost pixel.</summary>
    Fc16 = 0,

    /// <summary>The Parola modules, and Wokwi's <c>wokwi-max7219-matrix</c> by default: rows, bit 0 the leftmost pixel.</summary>
    Parola = 1,
}
