using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A greyscale OLED of 128 by 128 pixels, 16 levels of grey each, behind an SSD1327, on an I2C bus: the 1.5-inch modules,
/// at address 60 (61 with its SA0 pin high; Adafruit's board ships at 61). <see cref="I2c.Open"/> the bus, make one, then
/// <see cref="Open"/> it. It writes text with no buffer at all (21 chars on each of 16 rows, in any grey), and shows a
/// whole picture from a buffer of the program's: 16 greys (8192 bytes), or a monochrome <see cref="Frame"/> (2048 bytes)
/// in one grey:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var oled = new Ssd1327(bus: 0);                    // SA0 low; new Ssd1327(bus: 0, Ssd1306Address.Sa0High) for 61
/// if (oled.Open())                                   // false when nothing answers
/// {
///     oled.Line(0, "Hello, grey");                   // the brightest, 15
///     oled.Write(0, 2, "dim", level: 4);             // 0 (off) to 15
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Solomon Systech's SSD1327 datasheet (rev. 1.1, December 2008) has it: each I2C write is the
/// address (0111100 or 0111101 by SA0, the D/C# pin; section 8.1.5), a control byte, 0 for commands (their values are
/// sent as commands too) or 64 for display data, then the bytes. Its memory is 128 rows of 64 bytes, each byte two pixels
/// of 4 bits (section 8.7). <see cref="Open"/> sends <see cref="Init"/>'s commands in one write (Adafruit_SSD1327's
/// <c>begin</c> sequence, among them A0 51: the columns and the rows remapped, as Adafruit's panel is mounted, and
/// horizontal addressing), clears the memory and only then turns the panel on (AF; the rows and columns on 200 ms after
/// it, section 8.9). With that set-up a byte at row y × 64 + x / 2 holds the pixel at x, y in its high 4 bits when x is
/// even, in its low 4 bits when x is odd (the layout Adafruit_GrayOLED draws its 4-bit pictures in): <see cref="Pixel"/>
/// draws so. Each drawing sets the window it fills (<see cref="Window"/>: columns 15 x0 / 2 x1 / 2, rows 75 y0 y1, table
/// 9-1), then sends data in writes of at most 32 bytes, so the stack stays small: a char is one write of 24 bytes (its 6
/// columns by 8 rows), a whole picture 256 writes of 32. At 400 kHz a char takes about 0.8 ms and a whole picture 0.2 s.
/// </para>
/// <para>
/// Text: rows of 8 pixels (0 to 15), columns the chars (0 to 20, 6 pixels each), each char as <see cref="Font5x7"/> draws
/// it, its dots at <c>level</c> (0 to 15) and the rest 0; the text that does not fit is cut off at the end of its row. A
/// picture: <see cref="Show"/> sends 8192 bytes of 16 greys as <see cref="Pixel"/> lays them out (too much RAM for an
/// Uno: the Pico, the ESP32s, the STM32s); <see cref="ShowFrame"/> sends a monochrome picture of <see cref="Frame"/>'s
/// layout, 128 wide and up to 16 pages (2048 bytes), its lit pixels at one grey, working the greys out as it goes, so
/// <see cref="Frame"/>'s lines, rectangles, text and pictures draw on it too. Nothing allocates, nothing waits but the bus
/// (and <see cref="Open"/>'s reset pulse), and nothing stops the program: a missing panel makes <see cref="Open"/> say
/// false, and the others send to nobody. A readonly struct of 3 bytes: one for each panel; <c>default</c> is no panel,
/// which does nothing.
/// </para>
/// <para>
/// RES: the datasheet wants RES# low for at least 100 us after power-up (section 8.9); a module made with its RES pin
/// gets a pulse of 1 ms in <see cref="Open"/>, then 1 ms to wake. A module whose RES has its own reset circuit needs
/// none. The modules take 3.3 V to 5 V (their own regulator and boost converter); a module made for SPI as well is set to
/// I2C by resistors on its back, as its seller's page shows.
/// </para>
/// <para>
/// How far it is proven: <see cref="Init"/>, <see cref="Window"/> and <see cref="Pixel"/> run on .NET too; the whole
/// driver runs on the simulated Pico with a model of the chip written from the datasheet
/// (tools/rp2040-sim/devices/oleds.mjs: <c>--i2c 0:0x3c=ssd1327=screen.png</c>), which draws what the panel shows, in its
/// greys, into a PNG file. Whether a module from another maker mounts its panel as Adafruit's does (the picture mirrored
/// otherwise) only a real panel shows.
/// </para>
/// </remarks>
public readonly struct Ssd1327
{
    /// <summary>The columns of pixels: 128.</summary>
    public const int Width = 128;

    /// <summary>The rows of pixels: 128.</summary>
    public const int Height = 128;

    /// <summary>The chars in a row of text: 21 (6 pixels each).</summary>
    public const int Columns = Width / Font5x7.Advance;

    /// <summary>The rows of text: 16 (8 pixels each).</summary>
    public const int Rows = Height / 8;

    /// <summary>The bytes of a picture of 16 greys (<see cref="Show"/>): 8192, two pixels a byte.</summary>
    public const int FrameSize = Width * Height / 2;

    /// <summary>The bytes of a monochrome picture of the whole panel (<see cref="ShowFrame"/>): 2048, <see cref="Frame"/>'s layout.</summary>
    public const int MonoFrameSize = Width * Height / 8;

    /// <summary>The brightest grey: 15.</summary>
    public const int MaxLevel = 15;

    /// <summary>The bytes of <see cref="Init"/>: the control byte and 29 commands and values.</summary>
    public const int InitLength = 30;

    // the control byte before display data
    private const byte Data = 0x40;

    // the commands of Contrast, Invert and On (table 9-1)
    private const byte SetColumns = 0x15;
    private const byte SetRows = 0x75;
    private const byte SetContrast = 0x81;
    private const byte Normal = 0xA4;
    private const byte Inverse = 0xA7;
    private const byte DisplayOff = 0xAE;
    private const byte DisplayOn = 0xAF;

    // the data bytes sent in one write
    private const int Chunk = 32;

    private readonly byte _bus;
    private readonly byte _address;
    private readonly byte _reset;              // the RES pin + 1; 0: not wired

    /// <summary>
    /// The panel at <paramref name="address"/> on <paramref name="bus"/> (which <see cref="I2c.Open"/> sets up), its RES
    /// pin on <paramref name="reset"/> (-1 when it is not wired). Sends nothing yet.
    /// </summary>
    public Ssd1327(int bus, int address = (int)Ssd1306Address.Sa0Low, int reset = -1)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _reset = (uint)reset < 255 ? (byte)(reset + 1) : (byte)0;
    }

    /// <summary>
    /// The panel on <paramref name="bus"/> whose SA0 pin is wired as <paramref name="address"/> says (the SSD1306's rule,
    /// which the SSD1327 has too): <c>new Ssd1327(bus: 0, Ssd1306Address.Sa0High)</c>. Sends nothing yet.
    /// </summary>
    public Ssd1327(int bus, Ssd1306Address address, int reset = -1)
        : this(bus, (int)address, reset)
    {
    }

    /// <summary>
    /// Pulses RES (when the module was made with its pin), sets the panel up (<see cref="Init"/>), clears it and turns it
    /// on. True when it answered and took every byte; false, at once, when nothing answers at the address (or for no panel).
    /// </summary>
    public bool Open()
    {
        if (_address == 0)
        {
            return false;
        }

        if (_reset != 0)
        {
            Pin.Write(_reset - 1, false);
            Pin.Output(_reset - 1);
            Timing.DelayMilliseconds(1);       // RES# low: at least 100 us (section 8.9)
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(1);
        }

        Span<byte> commands = stackalloc byte[InitLength];
        Init(commands);
        if (!I2c.Write(_bus, _address, commands))
        {
            return false;
        }

        return Show(default) && Command(DisplayOn);
    }

    /// <summary>Clears the panel: every pixel off.</summary>
    public void Clear() => Show(default);

    /// <summary>The brightness of every grey, 0 to 255 (128 after <see cref="Open"/>); clamped.</summary>
    public void Contrast(int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = Ssd1306.Commands;
        bytes[1] = SetContrast;
        bytes[2] = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
        Send(bytes);
    }

    /// <summary>Shows every grey the other way round (true: 0 as 15, 15 as 0), or as it is.</summary>
    public void Invert(bool on) => Command(on ? Inverse : Normal);

    /// <summary>Turns the panel on or off (it keeps what it shows, and draws little current off).</summary>
    public void On(bool on) => Command(on ? DisplayOn : DisplayOff);

    /// <summary>
    /// Writes <paramref name="text"/> from <paramref name="column"/> (0 to 20) on, in <paramref name="row"/> (0 to 15),
    /// its dots at <paramref name="level"/> (0 to 15); what is there after it stays. Nothing for null.
    /// </summary>
    public void Write(int column, int row, string text, int level = MaxLevel) =>
        Text(column, row, text, default, true, level, false);

    /// <summary>Writes the chars of <paramref name="text"/> from <paramref name="column"/> on, in <paramref name="row"/>, at <paramref name="level"/>.</summary>
    public void Write(int column, int row, ReadOnlySpan<char> text, int level = MaxLevel) =>
        Text(column, row, null, text, false, level, false);

    /// <summary>
    /// Writes <paramref name="number"/> in decimal, from <paramref name="column"/> on, in <paramref name="row"/>, at
    /// <paramref name="level"/>: '-' and its digits, with no string made.
    /// </summary>
    public void Write(int column, int row, int number, int level = MaxLevel)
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

        Text(column, row, null, digits[at..], false, level, false);
    }

    /// <summary>
    /// Writes <paramref name="text"/> as the whole of <paramref name="row"/>: from column 0, then blank to the right edge,
    /// so nothing of what was there is left (a status line). Blank for null.
    /// </summary>
    public void Line(int row, string text, int level = MaxLevel) => Text(0, row, text, default, true, level, true);

    /// <summary>Writes the chars of <paramref name="text"/> as the whole of <paramref name="row"/>, then blank to its end.</summary>
    public void Line(int row, ReadOnlySpan<char> text, int level = MaxLevel) => Text(0, row, null, text, false, level, true);

    /// <summary>
    /// Shows <paramref name="grey"/>, a picture of 16 greys (<see cref="Pixel"/>'s layout: byte y × 64 + x / 2, x even in
    /// the high 4 bits), over the whole panel; where it is shorter than 8192 bytes the rest is cleared. True when the panel
    /// took every byte.
    /// </summary>
    public bool Show(ReadOnlySpan<byte> grey)
    {
        Span<byte> bytes = stackalloc byte[1 + Chunk];
        var answered = Send(bytes[..Window(0, Width - 1, 0, Height - 1, bytes)]);
        bytes[0] = Data;
        for (var start = 0; start < FrameSize && answered; start += Chunk)
        {
            for (var i = 0; i < Chunk; i++)
            {
                bytes[1 + i] = start + i < grey.Length ? grey[start + i] : (byte)0;
            }

            answered = I2c.Write(_bus, _address, bytes);
        }

        return answered;
    }

    /// <summary>
    /// Shows <paramref name="frame"/>, a monochrome picture of <see cref="Frame"/>'s layout 128 pixels wide (byte page ×
    /// 128 + x, bit y % 8; up to 16 pages, 2048 bytes), over the whole panel: its lit pixels at <paramref name="level"/>
    /// (0 to 15), the others and the rows past the buffer off. True when the panel took every byte.
    /// </summary>
    public bool ShowFrame(ReadOnlySpan<byte> frame, int level = MaxLevel)
    {
        var grey = Level(level);
        Span<byte> bytes = stackalloc byte[1 + Chunk];
        var answered = Send(bytes[..Window(0, Width - 1, 0, Height - 1, bytes)]);
        bytes[0] = Data;
        for (var start = 0; start < FrameSize && answered; start += Chunk)
        {
            // 32 bytes: 64 pixels of one row, from x = 2 × (start % 64) on
            var y = start / (Width / 2);
            var x = 2 * (start % (Width / 2));
            for (var i = 0; i < Chunk; i++)
            {
                var left = Frame.Get(frame, Width, x + 2 * i, y) ? grey << 4 : 0;
                var right = Frame.Get(frame, Width, x + 2 * i + 1, y) ? grey : 0;
                bytes[1 + i] = (byte)(left | right);
            }

            answered = I2c.Write(_bus, _address, bytes);
        }

        return answered;
    }

    /// <summary>
    /// Fills a rectangle on the panel itself, with no buffer: <paramref name="width"/> by <paramref name="height"/> pixels
    /// from <paramref name="x"/>, <paramref name="y"/> (the top left), every pixel at <paramref name="level"/> (0 to 15;
    /// 0 clears it). The memory holds two pixels a byte, so the columns go in pairs: an odd <paramref name="x"/> starts at
    /// the pixel before it, and an even right edge takes the pixel after it. The part off the panel is left out. True when
    /// the panel took every byte.
    /// </summary>
    public bool Rect(int x, int y, int width, int height, int level)
    {
        var x0 = x < 0 ? 0 : x;
        var y0 = y < 0 ? 0 : y;
        var x1 = x + width - 1 > Width - 1 ? Width - 1 : x + width - 1;
        var y1 = y + height - 1 > Height - 1 ? Height - 1 : y + height - 1;
        if (x0 > x1 || y0 > y1)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[1 + Chunk];
        var answered = Send(bytes[..Window(x0, x1, y0, y1, bytes)]);
        var pair = (byte)(Level(level) * 17);  // the grey in both halves of a byte
        bytes[0] = Data;
        for (var i = 0; i < Chunk; i++)
        {
            bytes[1 + i] = pair;
        }

        for (var left = ((x1 >> 1) - (x0 >> 1) + 1) * (y1 - y0 + 1); left > 0 && answered; left -= Chunk)
        {
            answered = I2c.Write(_bus, _address, bytes[..(1 + (left < Chunk ? left : Chunk))]);
        }

        return answered;
    }

    /// <summary>
    /// Sets the pixel at <paramref name="x"/>, <paramref name="y"/> of a picture of 16 greys, <paramref name="grey"/>
    /// (8192 bytes for the whole panel), to <paramref name="level"/> (0 to 15, clamped): the high 4 bits of byte y × 64 +
    /// x / 2 for an even x, the low 4 bits for an odd one. Nothing for a pixel outside the picture.
    /// </summary>
    public static void Pixel(Span<byte> grey, int x, int y, int level)
    {
        if ((uint)x >= Width || y < 0)
        {
            return;
        }

        var at = y * (Width / 2) + (x >> 1);
        if (at >= grey.Length)
        {
            return;
        }

        var value = Level(level);
        grey[at] = (x & 1) == 0 ? (byte)((grey[at] & 0x0F) | (value << 4)) : (byte)((grey[at] & 0xF0) | value);
    }

    /// <summary>
    /// The write that sets the panel up, into <paramref name="commands"/> (at least <see cref="InitLength"/> long): its
    /// length, <see cref="InitLength"/>, or 0 for a shorter span. The control byte 0x00, then (Adafruit_SSD1327's
    /// <c>begin</c>, SSD1327 datasheet table 9-1): AE display off; 81 80 contrast; A0 51 the columns remapped, the rows
    /// remapped and split odd and even, horizontal addressing; A1 00 start line 0; A2 00 no offset; A6 all off; A8 7F 128
    /// rows; B1 11 the phase lengths; B3 00 the clock; AB 01 the internal VDD regulator on; B6 04 the second pre-charge; BE
    /// 0F VCOMH; BC 08 the pre-charge voltage; D5 62 function selection B; FD 12 commands unlocked; A4 show the memory. The
    /// panel stays off: <see cref="Open"/> clears it, then turns it on (AF). The values: <see cref="Ssd1327Settings"/>, which
    /// keeps Adafruit's notice.
    /// </summary>
    public static int Init(Span<byte> commands)
    {
        if (commands.Length < InitLength)
        {
            return 0;
        }

        var setup = Ssd1327Settings.Setup;
        for (var i = 0; i < InitLength; i++)
        {
            commands[i] = setup[i];
        }

        return InitLength;
    }

    /// <summary>
    /// The write that makes the data after it fill columns <paramref name="x0"/> to <paramref name="x1"/> (0 to 127; two
    /// pixels a column of the memory, so x0 is taken down and x1 up to a pair) of rows <paramref name="y0"/> to
    /// <paramref name="y1"/> (0 to 127), into <paramref name="commands"/> (at least 7 long): its length, 7. 00, 15
    /// x0 / 2 x1 / 2, 75 y0 y1; the data then fills each row of the window from its left, then the next row.
    /// </summary>
    public static int Window(int x0, int x1, int y0, int y1, Span<byte> commands)
    {
        commands[0] = Ssd1306.Commands;
        commands[1] = SetColumns;
        commands[2] = (byte)((x0 >> 1) & 0x3F);
        commands[3] = (byte)((x1 >> 1) & 0x3F);
        commands[4] = SetRows;
        commands[5] = (byte)(y0 & 0x7F);
        commands[6] = (byte)(y1 & 0x7F);
        return 7;
    }

    /// <summary>A grey, 0 to 15 (clamped).</summary>
    private static int Level(int level) => level < 0 ? 0 : level > MaxLevel ? MaxLevel : level;

    /// <summary>
    /// The chars of a text (<paramref name="text"/> when <paramref name="isString"/>, else <paramref name="chars"/>) from
    /// <paramref name="column"/> on, in <paramref name="row"/>, at <paramref name="level"/>; with <paramref name="whole"/>
    /// the whole row, blank after the text. One window over the chars, then their rows of pixels in writes of 32.
    /// </summary>
    private void Text(int column, int row, string? text, ReadOnlySpan<char> chars, bool isString, int level, bool whole)
    {
        if ((uint)row >= Rows || column >= Columns)
        {
            return;
        }

        var length = isString ? text is null ? 0 : text.Length : chars.Length;
        var first = column < 0 ? -column : 0;
        var end = whole ? Columns : Columns - column < length ? Columns - column : length;
        if (first >= end)
        {
            return;
        }

        // the window: the chars' columns (and, for a whole row, the 2 pixels right of the 21st char), the row's 8 rows
        var x0 = (column + first) * Font5x7.Advance;
        var x1 = whole ? Width - 1 : (column + end) * Font5x7.Advance - 1;
        Span<byte> bytes = stackalloc byte[1 + Chunk];
        Send(bytes[..Window(x0, x1, row * 8, row * 8 + 7, bytes)]);

        var grey = Level(level);
        bytes[0] = Data;
        var count = 0;
        for (var dot = 0; dot < 8; dot++)
        {
            // one row of pixels across the chars: 3 bytes of 2 pixels each for a char's 6 columns
            for (var i = first; i < end; i++)
            {
                var c = i < length ? isString ? text![i] : chars[i] : ' ';
                for (var pair = 0; pair < Font5x7.Advance; pair += 2)
                {
                    var left = (Font5x7.Column(c, pair) >> dot & 1) != 0 ? grey << 4 : 0;
                    var right = (Font5x7.Column(c, pair + 1) >> dot & 1) != 0 ? grey : 0;
                    bytes[1 + count++] = (byte)(left | right);
                    if (count == Chunk)
                    {
                        I2c.Write(_bus, _address, bytes);
                        count = 0;
                    }
                }
            }

            if (whole)
            {
                bytes[1 + count++] = 0;            // the 2 pixels right of the 21st char
                if (count == Chunk)
                {
                    I2c.Write(_bus, _address, bytes);
                    count = 0;
                }
            }
        }

        if (count > 0)
        {
            I2c.Write(_bus, _address, bytes[..(1 + count)]);
        }
    }

    /// <summary>One command with no value; true when the panel took it.</summary>
    private bool Command(byte command)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = Ssd1306.Commands;
        bytes[1] = command;
        return Send(bytes);
    }

    /// <summary>One write to the panel; true when it took every byte, false at once for no panel.</summary>
    private bool Send(ReadOnlySpan<byte> bytes) => _address != 0 && I2c.Write(_bus, _address, bytes);
}
