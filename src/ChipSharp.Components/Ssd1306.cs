using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A monochrome OLED of 128 by 64 (or 128 by 32) pixels on an I2C bus: an SSD1306, or the SH1106 of most 1.3-inch
/// modules, at address 0x3C (0x3D with its SA0 pin high). <see cref="I2c.Open"/> the bus, make one, then
/// <see cref="Open"/> it. It writes text with no buffer at all (21 chars on each of 8 rows), and shows a whole picture
/// drawn with <see cref="Frame"/> on a buffer of the program's:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var oled = new Ssd1306(bus: 0);                    // 128x64, SA0 low (Ssd1306Address.Sa0Low)
/// if (oled.Open())                                   // false when nothing answers
/// {
///     oled.Line(0, "Hello, OLED");
///     oled.Write(0, 2, 42);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Solomon Systech's SSD1306 datasheet (rev. 1.1) has it: each I2C write is the address, a
/// control byte, 0x00 for commands or 0x40 for display data (section 8.1.5.2), then the bytes. Its memory is 128
/// columns by 8 pages of 8 rows; a data byte is one column of a page, bit 0 the top row (section 8.7), the layout of
/// <see cref="Font5x7"/>'s glyphs and of a <see cref="Frame"/>. <see cref="Open"/> sends <see cref="Init"/>'s commands
/// in one write (Adafruit_SSD1306's <c>begin</c> sequence, horizontal addressing), clears the memory (it powers up
/// with noise) and only then turns the panel on, so the noise never shows. Each drawing sets the window it fills
/// (<see cref="Window"/>: columns 0x21, pages 0x22, section 10.1.4 and 10.1.5), then sends data in writes of at most
/// 32 bytes, so the stack stays small: a glyph is one write of 6 bytes (its 5 columns and a blank one), a whole
/// frame 32 writes of 32. At 400 kHz a char takes about 0.2 ms and a whole frame 25 ms.
/// </para>
/// <para>
/// The SH1106 (made with <c>sh1106: true</c>) has 132 columns, of which the panel shows 2 to 129, and no horizontal
/// addressing: each page is written on its own after its page, low column and high column commands (0xB0 + page,
/// 0x02, 0x10 for column 0). The same <see cref="Init"/> works on it: it ignores the two commands it does not have
/// (0x8D, 0x20), as U8g2's SH1106 driver, which sends the SSD1306's sequence too, relies on.
/// </para>
/// <para>
/// Text: rows are the pages (0 to 7, or 0 to 3 on 128x32), columns the chars (0 to 20, 6 pixels each); the text that
/// does not fit is cut off at the end of its row, and a row or column outside the screen shows nothing of it. ' ' to
/// '~' show as <see cref="Font5x7"/> draws them, any other char as '?'. Text needs no RAM: the glyphs go from flash
/// straight to the panel. A picture needs a buffer of the program's, 128 bytes a page: 1024 bytes for 128x64, half
/// an Uno's RAM, or 512 for 128x32; <see cref="Show"/> sends it. Nothing allocates, nothing waits but the bus, and
/// nothing stops the program: a missing panel makes <see cref="Open"/> say false, and the others send to nobody. A
/// struct of 4 bytes (bus, address, pages, kind): one for each panel; <c>default</c> is no panel, which does nothing.
/// </para>
/// <para>
/// The modules have a 3.3 V regulator and their pull-ups go to its output, so they work on 3.3 V and 5 V boards.
/// </para>
/// <para>
/// How it is proven, for now: the PC tests check every byte stream it sends against the datasheet and Adafruit's
/// driver: <see cref="Init"/> for both heights, <see cref="Window"/> for the SSD1306 and the SH1106, the glyphs it sends
/// (<see cref="Font5x7"/>) and the pictures <see cref="Frame"/> draws. Runs in the simulators and on boards, and its size
/// and RAM on each chip, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>: ChipSharp compiles what a program calls of it with the program, for a chip
/// whose target has I2C. <see cref="Init"/> and <see cref="Window"/> run on .NET too; on .NET itself
/// <see cref="Open"/> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Ssd1306
{
    /// <summary>The columns of pixels: 128.</summary>
    public const int Width = 128;

    /// <summary>The chars in a row of text: 21 (6 pixels each).</summary>
    public const int Columns = Width / Font5x7.Advance;

    /// <summary>The bytes of <see cref="Init"/>: the control byte and 25 commands and values.</summary>
    public const int InitLength = 26;

    // the control byte after the address: what the bytes after it are
    private const byte Commands = 0x00;
    private const byte Data = 0x40;

    // the commands of Contrast, Invert and On
    private const byte SetContrast = 0x81;
    private const byte Normal = 0xA6;
    private const byte Inverted = 0xA7;
    private const byte DisplayOff = 0xAE;
    private const byte DisplayOn = 0xAF;

    // the data bytes sent in one write: half an AVR's TWI buffer in Arduino's Wire, as Adafruit's driver does
    private const int Chunk = 32;

    private readonly byte _bus;
    private readonly byte _address;
    private readonly byte _pages;              // 8 or 4; 0 for default, or a height it does not have
    private readonly bool _sh1106;

    /// <summary>
    /// The panel at <paramref name="address"/> on <paramref name="bus"/> (which <see cref="I2c.Open"/> sets up),
    /// <paramref name="height"/> rows high (64 or 32; any other is no panel), an SH1106 when <paramref name="sh1106"/>.
    /// Sends nothing yet.
    /// </summary>
    public Ssd1306(int bus, int address = 0x3C, int height = 64, bool sh1106 = false)
    {
        _bus = (byte)bus;
        _address = (byte)address;
        _pages = (byte)(height == 64 ? 8 : height == 32 ? 4 : 0);
        _sh1106 = sh1106;
    }

    /// <summary>
    /// The panel on <paramref name="bus"/> whose SA0 pin is wired as <paramref name="address"/> says, as
    /// <see cref="Ssd1306(int, int, int, bool)"/> makes it: <c>new Ssd1306(bus: 0, Ssd1306Address.Sa0High)</c>. Sends
    /// nothing yet.
    /// </summary>
    public Ssd1306(int bus, Ssd1306Address address, int height = 64, bool sh1106 = false)
        : this(bus, (int)address, height, sh1106)
    {
    }

    /// <summary>The rows of pixels: 64 or 32 (0 for no panel).</summary>
    public int Height => _pages * 8;

    /// <summary>The rows of text, the pages: 8 or 4.</summary>
    public int Rows => _pages;

    /// <summary>
    /// Sets the panel up (<see cref="Init"/>), clears it and turns it on. True when it answered and took every byte;
    /// false, at once, when nothing answers at the address (or for no panel).
    /// </summary>
    public bool Open()
    {
        Span<byte> commands = stackalloc byte[InitLength];
        var length = Init(Height, commands);
        if (length == 0 || !I2c.Write(_bus, _address, commands[..length]))
        {
            return false;
        }

        return Show(default) && Command(DisplayOn);
    }

    /// <summary>Clears the panel: every pixel off.</summary>
    public void Clear() => Show(default);

    /// <summary>The brightness, 0 to 255 (0xCF after <see cref="Open"/> on 128x64, 0x8F on 128x32); clamped.</summary>
    public void Contrast(int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = Commands;
        bytes[1] = SetContrast;
        bytes[2] = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
        Send(bytes);
    }

    /// <summary>Shows every pixel the other way round (true: lit on dark becomes dark on lit), or as it is.</summary>
    public void Invert(bool on) => Command(on ? Inverted : Normal);

    /// <summary>Turns the panel on or off (it keeps what it shows, and draws little current off).</summary>
    public void On(bool on) => Command(on ? DisplayOn : DisplayOff);

    /// <summary>
    /// Writes <paramref name="text"/> from <paramref name="column"/> (0 to 20) on, in <paramref name="row"/> (0 to 7);
    /// what is there after it stays. Nothing for null.
    /// </summary>
    public void Write(int column, int row, string text)
    {
        var length = text is null ? 0 : text.Length;
        var first = column < 0 ? -column : 0;
        var end = End(column, row, length);
        if (first < end && Place((column + first) * Font5x7.Advance, row))
        {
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
        if (first < end && Place((column + first) * Font5x7.Advance, row))
        {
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
        if (Place(0, row))
        {
            var length = text is null ? 0 : text.Length;
            for (var i = 0; i < Columns; i++)
            {
                Char(i < length ? text![i] : ' ');
            }

            Edge();
        }
    }

    /// <summary>Writes the chars of <paramref name="text"/> as the whole of <paramref name="row"/>, then blank to its end.</summary>
    public void Line(int row, ReadOnlySpan<char> text)
    {
        if (Place(0, row))
        {
            for (var i = 0; i < Columns; i++)
            {
                Char(i < text.Length ? text[i] : ' ');
            }

            Edge();
        }
    }

    /// <summary>
    /// Shows <paramref name="frame"/>, a picture of 128 bytes a page (<see cref="Frame"/>'s layout: byte page × 128 +
    /// x, bit y % 8), over the whole panel; where it is shorter than the panel the rest is cleared. True when the
    /// panel took every byte.
    /// </summary>
    public bool Show(ReadOnlySpan<byte> frame)
    {
        Span<byte> bytes = stackalloc byte[1 + Chunk];
        var answered = _pages > 0;
        for (var page = 0; page < _pages; page++)
        {
            // the SSD1306 runs on from page to page in one window; the SH1106 needs each page's
            if (_sh1106 || page == 0)
            {
                answered &= Send(bytes[..Window(0, Width - 1, page, _pages - 1, _sh1106, bytes)]);
            }

            bytes[0] = Data;
            for (var start = page * Width; start < (page + 1) * Width; start += Chunk)
            {
                for (var i = 0; i < Chunk; i++)
                {
                    bytes[1 + i] = start + i < frame.Length ? frame[start + i] : (byte)0;
                }

                answered &= I2c.Write(_bus, _address, bytes);
            }
        }

        return answered;
    }

    /// <summary>
    /// The write that sets a panel of <paramref name="height"/> rows (64 or 32) up, into <paramref name="commands"/>
    /// (at least <see cref="InitLength"/> long): its length, <see cref="InitLength"/>, or 0 for another height or a
    /// shorter span. The control byte 0x00, then (SSD1306 datasheet section 10, Adafruit_SSD1306's <c>begin</c>):
    /// AE display off; D5 80 clock; A8 3F (1F) multiplex, height - 1; D3 00 no offset; 40 start line 0; 8D 14 the
    /// charge pump on; 20 00 horizontal addressing; A1 column 127 at the left (segment remap); C8 the rows from the
    /// bottom (COM scan descending), so the picture is the right way up on the modules; DA 12 (02) the COM pins;
    /// 81 CF (8F) contrast; D9 F1 pre-charge; DB 40 VCOMH; A4 show the memory; A6 not inverted; 2E no scrolling.
    /// The panel stays off: <see cref="Open"/> clears it, then turns it on (AF).
    /// </summary>
    public static int Init(int height, Span<byte> commands)
    {
        if ((height != 64 && height != 32) || commands.Length < InitLength)
        {
            return 0;
        }

        var setup = Setup;
        for (var i = 0; i < InitLength; i++)
        {
            commands[i] = setup[i];
        }

        if (height == 32)
        {
            commands[5] = 0x1F;                // multiplex: 32 rows
            commands[16] = 0x02;               // COM pins: sequential, as 128x32 panels are wired
            commands[18] = 0x8F;               // contrast
        }

        return InitLength;
    }

    /// <summary>
    /// The write that makes the data after it fill columns <paramref name="x0"/> to <paramref name="x1"/> (0 to 127) of
    /// pages <paramref name="page0"/> to <paramref name="page1"/> (0 to 7), into <paramref name="commands"/> (at least
    /// 7 long): its length. For an SSD1306 (7 bytes): 00, 21 x0 x1, 22 page0 page1; the data then fills x0 to x1 of
    /// page0, then of the next page, to page1. For an SH1106 (4 bytes): 00, B0 + page0, the low and the high half of
    /// x0 + 2 (02 10 for column 0); the data then fills page0 from x0 on (x1 and page1 do not matter).
    /// </summary>
    public static int Window(int x0, int x1, int page0, int page1, bool sh1106, Span<byte> commands)
    {
        commands[0] = Commands;
        if (sh1106)
        {
            var column = x0 + 2;
            commands[1] = (byte)(0xB0 | (page0 & 7));
            commands[2] = (byte)(column & 0x0F);
            commands[3] = (byte)(0x10 | ((column >> 4) & 0x0F));
            return 4;
        }

        commands[1] = 0x21;
        commands[2] = (byte)x0;
        commands[3] = (byte)x1;
        commands[4] = 0x22;
        commands[5] = (byte)page0;
        commands[6] = (byte)page1;
        return 7;
    }

    /// <summary>The write of <see cref="Init"/> for 128x64, in flash: <see cref="Init"/> changes three values for 128x32.</summary>
    private static ReadOnlySpan<byte> Setup =>
    [
        Commands, 0xAE, 0xD5, 0x80, 0xA8, 0x3F, 0xD3, 0x00, 0x40, 0x8D, 0x14, 0x20, 0x00, 0xA1, 0xC8, 0xDA, 0x12, 0x81,
        0xCF, 0xD9, 0xF1, 0xDB, 0x40, 0xA4, 0xA6, 0x2E,
    ];

    /// <summary>
    /// Where a text of <paramref name="length"/> chars at <paramref name="column"/> in <paramref name="row"/> stops being
    /// on the panel: the index of the first char past the row's end (or past the text); 0 when the row is not there.
    /// </summary>
    private int End(int column, int row, int length)
    {
        if ((uint)row >= _pages || column >= Columns)
        {
            return 0;
        }

        return Columns - column < length ? Columns - column : length;
    }

    /// <summary>Sets the window to the rest of page <paramref name="row"/> from <paramref name="x"/> on; false when the row is not there.</summary>
    private bool Place(int x, int row)
    {
        if ((uint)row >= _pages)
        {
            return false;
        }

        Span<byte> commands = stackalloc byte[7];
        Send(commands[..Window(x, Width - 1, row, row, _sh1106, commands)]);
        return true;
    }

    /// <summary>One glyph, its 5 columns and a blank one, where the window is.</summary>
    private void Char(char character)
    {
        Span<byte> bytes = stackalloc byte[1 + Font5x7.Advance];
        bytes[0] = Data;
        for (var i = 0; i < Font5x7.Advance; i++)
        {
            bytes[1 + i] = Font5x7.Column(character, i);
        }

        I2c.Write(_bus, _address, bytes);
    }

    /// <summary>The 2 columns right of the 21st char of a row, blank.</summary>
    private void Edge()
    {
        Span<byte> bytes = stackalloc byte[1 + Width - Columns * Font5x7.Advance];
        bytes[0] = Data;
        bytes[1] = 0;
        bytes[2] = 0;
        I2c.Write(_bus, _address, bytes);
    }

    /// <summary>One command with no value; true when the panel took it.</summary>
    private bool Command(int command)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = Commands;
        bytes[1] = (byte)command;
        return Send(bytes);
    }

    /// <summary>One write to the panel; true when it took every byte, false at once for no panel.</summary>
    private bool Send(ReadOnlySpan<byte> bytes) => _pages > 0 && I2c.Write(_bus, _address, bytes);
}

/// <summary>
/// Where an SSD1306 (or SH1106) panel answers, by the level of its SA0 pin, the D/C# pin in I2C mode (Solomon Systech's
/// SSD1306 datasheet, rev. 1.1, section 8.1.5: 011110 and SA0). A module's back has a resistor or pad to move it.
/// </summary>
public enum Ssd1306Address
{
    /// <summary>SA0 low: address 60, which modules write 0x3C (the usual 0.96-inch module's).</summary>
    Sa0Low = 0x3C,

    /// <summary>SA0 high: address 61 (0x3D), which some modules print as "0x7A" (the address shifted, with the write bit).</summary>
    Sa0High = 0x3D,
}
