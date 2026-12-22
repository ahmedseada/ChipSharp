using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The LCD of the Nokia 5110 on an SPI bus: 84 by 48 pixels, black on the glass, behind a PCD8544. <see cref="Spi.Open"/>
/// the bus at 4 MHz or less, make one with its pins, then <see cref="Open"/> it. It writes text with no buffer at all
/// (14 chars on each of 6 rows), and shows a whole picture drawn with <see cref="Frame"/> on a buffer of the program's:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 4_000_000, mode: 0);
/// var lcd = new Pcd8544(bus: 0, cs: 17, dc: 20, reset: 21);
/// lcd.Open();
/// lcd.Line(0, "Hello, 5110");
/// lcd.Write(0, 2, 42);
/// Span&lt;byte&gt; frame = stackalloc byte[Pcd8544.FrameLength];          // 504 bytes: 84 a row of 8 pixels, 6 rows
/// Frame.Rect(frame, Pcd8544.Width, 0, 0, 84, 48, fill: false, on: true);
/// lcd.Show(frame);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Philips' datasheet has it (PCD8544, Product specification, 1999 Apr 12,
/// https://www.sparkfun.com/datasheets/LCD/Monochrome/Nokia5110.pdf): bytes, the most significant bit first, with chip
/// select (SCE) low; D/C low makes a byte a command, high a byte of the picture (section 7). Its memory is 6 banks of 84
/// bytes; a byte is one column of a bank, bit 0 the top row (figure 6), the layout of <see cref="Font5x7"/>'s glyphs and
/// of a <see cref="Frame"/>, and the address goes on by itself to the right, then to the next bank (8.3.2, V = 0).
/// <see cref="Open"/> pulses the reset pin, sends <see cref="Init"/>'s commands (table 1), clears the memory, which
/// powers up with anything in it, and only then turns the display on.
/// </para>
/// <para>
/// The chip must be reset after power-up: "the device may be damaged if not properly reset" (8.1, which wants RES low
/// within 100 ms of the supply). Give it a pin, or tie it to the board's own reset; do not leave it open.
/// </para>
/// <para>
/// The contrast is the voltage across the glass, 3.06 V + 0.06 V times the value (8.9). The right one depends on the
/// glass, and no module's seller documents it: 56 (6.42 V) is this driver's choice, and modules differ. All black: take
/// less; empty or pale: take more, five at a time (<see cref="Contrast"/>). The bias is 1/8, the one the datasheet
/// recommends for 48 rows (table 4), and the temperature coefficient 0, the reset's.
/// </para>
/// <para>
/// Text: rows are the banks (0 to 5), columns the chars (0 to 13, 6 pixels each); the text that does not fit is cut off
/// at the end of its row, and a row or column outside the screen shows nothing of it. ' ' to '~' show as
/// <see cref="Font5x7"/> draws them, any other char as '?'. Text needs no RAM. A picture needs a buffer of the program's,
/// 504 bytes, a quarter of an Uno's RAM. SPI mode 0 (or 3), at most 4 MHz (section 12): a whole picture takes 1 ms.
/// </para>
/// <para>
/// It is a 3.3 V part (2.7 to 3.3 V, section 11): on a 5 V board its five lines need a level shifter, or a module that
/// has one. The backlight is LEDs of the module's own, on a pin named LIGHT, BL or LED, which this driver does not touch.
/// </para>
/// <para>
/// A readonly struct of 5 bytes, no heap: one for each display; one made with <c>default</c> has no pins, and does
/// nothing. The chip never answers, so a missing one goes unnoticed. Nothing waits but the bus and
/// <see cref="Open"/>'s 2 ms, nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's commands and memory. Not yet tried on a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/>, <see cref="Pin"/> and <see cref="Timing.DelayMilliseconds"/>: ChipSharp
/// compiles what a program calls of it with the program, and nothing of it into one that does not. <see cref="Init"/>
/// and <see cref="Address"/> run on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Pcd8544
{
    /// <summary>The columns of pixels: 84.</summary>
    public const int Width = 84;

    /// <summary>The rows of pixels: 48.</summary>
    public const int Height = 48;

    /// <summary>The chars in a row of text: 14 (6 pixels each).</summary>
    public const int Columns = Width / Font5x7.Advance;

    /// <summary>The rows of text: 6.</summary>
    public const int Rows = Height / 8;

    /// <summary>The bytes of a whole picture: 504.</summary>
    public const int FrameLength = Width * Rows;

    /// <summary>The bytes of <see cref="Init"/>: 6 commands.</summary>
    public const int InitLength = 6;

    // the commands (table 1): function set with bit 0 for the extended ones, then those
    private const byte FunctionSet = 0x20;     // PD 0 (on), V 0 (to the right), H 0
    private const byte Extended = 0x21;        // H 1
    private const byte Temperature = 0x04;     // TC in bits 1 and 0
    private const byte Bias = 0x10;            // BS in bits 2 to 0
    private const byte Voltage = 0x80;         // VOP in bits 6 to 0
    private const byte DisplayBlank = 0x08;    // D 0, E 0 (table 2)
    private const byte DisplayNormal = 0x0C;   // D 1, E 0
    private const byte DisplayInverse = 0x0D;  // D 1, E 1
    private const byte RowAddress = 0x40;
    private const byte ColumnAddress = 0x80;

    private const int BiasFor48Rows = 3;       // n = 4, 1/8 (table 4)

    private readonly byte _bus;
    private readonly byte _select;             // each pin + 1; 0 (default, or -1) is none
    private readonly byte _dc;
    private readonly byte _reset;
    private readonly byte _contrast;

    /// <summary>
    /// The display on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select (CE or SCE)
    /// on <paramref name="cs"/>, D/C on <paramref name="dc"/> and RST on <paramref name="reset"/> (-1 when it is tied to
    /// the board's reset), with a <paramref name="contrast"/> of 0 to 127 (clamped): makes the pins outputs, high. Sends
    /// nothing yet.
    /// </summary>
    public Pcd8544(int bus, int cs, int dc, int reset, int contrast = 56)
    {
        _bus = (byte)bus;
        _select = Stored(cs);
        _dc = Stored(dc);
        _reset = Stored(reset);
        _contrast = Clamped(contrast);
        High(_select);
        High(_dc);
        High(_reset);
    }

    /// <summary>
    /// Resets the display, sends its <see cref="Init"/>, clears it and turns it on. Takes 2 ms and what clearing takes.
    /// </summary>
    public void Open()
    {
        if (_reset != 0)
        {
            Pin.Write(_reset - 1, false);
            Timing.DelayMilliseconds(1);                       // RES low for 100 ns at least (section 12)
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(1);
        }

        Span<byte> commands = stackalloc byte[InitLength];
        Send(commands[..Init(_contrast, commands)], data: false);
        Show(default);
        Command(DisplayNormal);
    }

    /// <summary>Clears the display: every pixel white.</summary>
    public void Clear() => Show(default);

    /// <summary>The voltage across the glass, 0 to 127 (clamped): 3.06 V + 0.06 V times it; more is darker.</summary>
    public void Contrast(int value) => Send([Extended, (byte)(Voltage | Clamped(value)), FunctionSet], data: false);

    /// <summary>Shows every pixel the other way round (true: white on black), or as it is.</summary>
    public void Invert(bool on) => Command(on ? DisplayInverse : DisplayNormal);

    /// <summary>Shows the picture, or an empty glass (false); the picture stays in the display's memory.</summary>
    public void On(bool on) => Command(on ? DisplayNormal : DisplayBlank);

    /// <summary>
    /// Writes <paramref name="text"/> from <paramref name="column"/> (0 to 13) on, in <paramref name="row"/> (0 to 5);
    /// what is there after it stays. Nothing for null.
    /// </summary>
    public void Write(int column, int row, string text)
    {
        var length = text is null ? 0 : text.Length;
        var first = column < 0 ? -column : 0;
        var end = End(column, row, length);
        if (first < end)
        {
            Place((column + first) * Font5x7.Advance, row);
            for (var i = first; i < end; i++)
            {
                Char(text![i]);
            }
        }
    }

    /// <summary>Writes the chars of <paramref name="text"/> from <paramref name="column"/> on, in <paramref name="row"/>.</summary>
    public void Write(int column, int row, ReadOnlySpan<char> text)
    {
        var first = column < 0 ? -column : 0;
        var end = End(column, row, text.Length);
        if (first < end)
        {
            Place((column + first) * Font5x7.Advance, row);
            for (var i = first; i < end; i++)
            {
                Char(text[i]);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="number"/> in decimal, from <paramref name="column"/> on, in <paramref name="row"/>: '-' and
    /// its digits ("7", "-120"), with no string made.
    /// </summary>
    public void Write(int column, int row, int number)
    {
        // the digits from the last, then '-': int.MinValue's magnitude is a uint
        Span<char> digits = stackalloc char[11];
        var magnitude = number < 0 ? 0u - (uint)number : (uint)number;
        var at = digits.Length;
        do
        {
            digits[--at] = (char)('0' + (int)(magnitude % 10));
            magnitude /= 10;
        }
        while (magnitude != 0);

        if (number < 0)
        {
            digits[--at] = '-';
        }

        Write(column, row, (ReadOnlySpan<char>)digits[at..]);
    }

    /// <summary>
    /// Writes <paramref name="text"/> as the whole of <paramref name="row"/>: from column 0, then blank to the right
    /// edge, so nothing of what was there is left (a status line). Blank for null.
    /// </summary>
    public void Line(int row, string text)
    {
        if ((uint)row < Rows)
        {
            Place(0, row);
            var length = text is null ? 0 : text.Length;
            for (var i = 0; i < Columns; i++)
            {
                Char(i < length ? text![i] : ' ');
            }
        }
    }

    /// <summary>Writes the chars of <paramref name="text"/> as the whole of <paramref name="row"/>, then blank to its end.</summary>
    public void Line(int row, ReadOnlySpan<char> text)
    {
        if ((uint)row < Rows)
        {
            Place(0, row);
            for (var i = 0; i < Columns; i++)
            {
                Char(i < text.Length ? text[i] : ' ');
            }
        }
    }

    /// <summary>
    /// Shows <paramref name="frame"/>, a picture of 84 bytes a bank (<see cref="Frame"/>'s layout: byte bank × 84 + x, bit
    /// y % 8), over the whole display; where it is shorter than <see cref="FrameLength"/> the rest is cleared.
    /// </summary>
    public void Show(ReadOnlySpan<byte> frame)
    {
        if (_select == 0 || _dc == 0)
        {
            return;
        }

        Place(0, 0);
        var length = frame.Length < FrameLength ? frame.Length : FrameLength;
        Pin.Write(_dc - 1, true);
        Pin.Write(_select - 1, false);
        if (length > 0)
        {
            Spi.Write(_bus, frame[..length]);
        }

        for (var left = FrameLength - length; left > 0; left--)
        {
            Spi.WriteByte(_bus, 0);
        }

        Pin.Write(_select - 1, true);
    }

    /// <summary>
    /// The commands that set the display up, into <paramref name="commands"/> (at least <see cref="InitLength"/> long):
    /// their number, or 0 for a shorter span. Function set with the extended commands (0x21), the
    /// <paramref name="contrast"/> (0x80 + VOP, 0 to 127, clamped), temperature coefficient 0 (0x04), bias 1/8 (0x13),
    /// function set with the basic ones, to the right and on (0x20), the display blank (0x08): <see cref="Open"/> clears
    /// the memory, then shows it (0x0C). Table 1.
    /// </summary>
    public static int Init(int contrast, Span<byte> commands)
    {
        if (commands.Length < InitLength)
        {
            return 0;
        }

        commands[0] = Extended;
        commands[1] = (byte)(Voltage | Clamped(contrast));
        commands[2] = Temperature;
        commands[3] = Bias | BiasFor48Rows;
        commands[4] = FunctionSet;
        commands[5] = DisplayBlank;
        return InitLength;
    }

    /// <summary>
    /// The two commands that make the data after them start at column <paramref name="x"/> (0 to 83) of
    /// <paramref name="row"/> (0 to 5), into <paramref name="commands"/>: 0x40 + row, 0x80 + x (8.5, 8.6). Returns 2.
    /// </summary>
    public static int Address(int x, int row, Span<byte> commands)
    {
        commands[0] = (byte)(RowAddress | row);
        commands[1] = (byte)(ColumnAddress | x);
        return 2;
    }

    /// <summary>
    /// Where a text of <paramref name="length"/> chars at <paramref name="column"/> in <paramref name="row"/> stops being
    /// on the display: the index of the first char past the row's end (or past the text); 0 when the row is not there.
    /// </summary>
    private static int End(int column, int row, int length)
    {
        if ((uint)row >= Rows || column >= Columns)
        {
            return 0;
        }

        return Columns - column < length ? Columns - column : length;
    }

    private void Place(int x, int row)
    {
        Span<byte> commands = stackalloc byte[2];
        Send(commands[..Address(x, row, commands)], data: false);
    }

    /// <summary>One glyph, its 5 columns and a blank one, where the address is.</summary>
    private void Char(char character)
    {
        Span<byte> bytes = stackalloc byte[Font5x7.Advance];
        for (var i = 0; i < Font5x7.Advance; i++)
        {
            bytes[i] = Font5x7.Column(character, i);
        }

        Send(bytes, data: true);
    }

    private void Command(byte command)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = command;
        Send(bytes, data: false);
    }

    /// <summary>Commands, or bytes of the picture: chip select low around them, D/C as they need it.</summary>
    private void Send(ReadOnlySpan<byte> bytes, bool data)
    {
        if (_select == 0 || _dc == 0)
        {
            return;
        }

        Pin.Write(_dc - 1, data);
        Pin.Write(_select - 1, false);
        Spi.Write(_bus, bytes);
        Pin.Write(_select - 1, true);
    }

    /// <summary>Makes the pin stored as <paramref name="pin"/> an output, high from the start; nothing for none.</summary>
    private static void High(byte pin)
    {
        if (pin != 0)
        {
            Pin.Write(pin - 1, true);
            Pin.Output(pin - 1);
        }
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;

    private static byte Clamped(int contrast) => (byte)(contrast < 0 ? 0 : contrast > 127 ? 127 : contrast);
}
