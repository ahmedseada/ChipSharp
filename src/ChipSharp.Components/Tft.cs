using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A colour TFT on an SPI bus: an ILI9341 (2.4- to 3.2-inch, 240x320), an ST7789 (240x320, 240x240, 135x240) or an
/// ST7735 (128x160, 128x128, 80x160), with a chip select pin, a data/command (DC) pin and maybe a reset pin. Open the
/// bus (mode 0; up to 10 MHz suits all three), make one with its pins and panel, then <see cref="Open"/> it; it draws
/// straight on the panel, with no picture in RAM. A module with no CS pin (some 240x240 ST7789s: CS tied low) takes
/// <c>cs: -1</c> and SPI mode 3:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
/// var tft = new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.Ili9341, rotation: 1);   // 320x240
/// tft.Open();
/// tft.Fill(Tft.Black);
/// tft.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
/// tft.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The three chips share the MIPI DCS commands (ILI9341 datasheet v1.11 8.1-8.2, ST7735S 10.1, ST7789V 9.1): DC low
/// makes a byte a command, DC high its parameters and the pixels; chip select is low over each command, or over a
/// whole drawing. <see cref="Open"/> pulses the reset pin when there is one (low 1 ms, then 120 ms: ILI9341 15.4),
/// then sends the panel's <see cref="InitTable"/> (Adafruit's proven sequences, with their power and gamma settings
/// and waits; SWRESET and SLPOUT first), then MADCTL (0x36) for the rotation and, on the panels that need it, INVON.
/// Every drawing sets a window (<see cref="Window"/>: CASET 0x2A, RASET 0x2B, each with its two 16-bit ends, then RAMWR
/// 0x2C) and streams its pixels, RGB565 with the high byte first (<see cref="Rgb565"/>), 32 at a time from a buffer on
/// the stack. Text is <see cref="Font5x7"/>, each char a cell of 6 by 8 pixels times the scale (1 to 8), its glyph in
/// one colour and the rest of the cell in the other, streamed row by row (<see cref="TextRow"/>); a char whose cell is
/// not all on the screen is not drawn, nor are the parts of a rectangle off it.
/// </para>
/// <para>
/// The panels (<see cref="TftPanel"/>) differ in their size, in where their pixels start in the chip's memory
/// (offsets, which change with the rotation), in red and blue's order (BGR) and in whether they need inverting, as
/// Adafruit's ILI9341, ST7735 (<c>initR</c>, <c>setRotation</c>) and ST7789 (<c>init</c>, <c>setRotation</c>) drivers
/// have them. Rotation 0 is the panel's portrait; 1, 2 and 3 turn it a quarter further each time.
/// </para>
/// <para>
/// Waits: <see cref="Open"/> takes 0.5 s (ILI9341), 0.8 s (ST7735) or 0.2 s (ST7789), as the tables say; nothing else
/// waits but the bus. Filling a 240x320 panel is 153,600 bytes: 0.15 s at 10 MHz, more than 0.2 s on an Uno (8 MHz at
/// most), where text and small rectangles are what suits. Nothing allocates and nothing stops the program: what is
/// off the screen is not drawn. A struct of 12 bytes (bus, pins, panel, rotation, offsets, size); <c>default</c> (no DC pin) does
/// nothing. The
/// panels are 3.3 V parts (most modules have no level shifter): on an Uno, put one in, or series resistors.
/// </para>
/// <para>
/// How it is proven, for now: the PC tests check every byte stream it sends against Adafruit's drivers and the
/// datasheets: <see cref="InitTable"/> for each chip (parsed back to its commands and waits), <see cref="Window"/> with
/// each panel's offsets in each rotation, <see cref="MemoryAccessFor"/>, <see cref="Rgb565"/> and <see cref="TextRow"/>.
/// Runs in the simulators and on boards, and its size and RAM on each chip, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/>, <see cref="Pin.Write"/> and <see cref="Timing"/>: ChipSharp compiles what a
/// program calls of it with the program. The static methods run on .NET too; on .NET itself the constructor reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Tft
{
    /// <summary>Black in RGB565.</summary>
    public const ushort Black = 0x0000;

    /// <summary>White in RGB565.</summary>
    public const ushort White = 0xFFFF;

    /// <summary>Red in RGB565.</summary>
    public const ushort Red = 0xF800;

    /// <summary>Green in RGB565.</summary>
    public const ushort Green = 0x07E0;

    /// <summary>Blue in RGB565.</summary>
    public const ushort Blue = 0x001F;

    /// <summary>The bytes of <see cref="Window"/>: CASET and its 4, RASET and its 4, RAMWR.</summary>
    public const int WindowLength = 11;

    // the commands
    private const byte ColumnSet = 0x2A;       // CASET
    private const byte RowSet = 0x2B;          // RASET (PASET on the ILI9341)
    private const byte MemoryWrite = 0x2C;     // RAMWR
    private const byte MemoryAccess = 0x36;    // MADCTL
    private const byte InvertOn = 0x21;        // INVON

    // MADCTL's bits: the rows from the bottom, the columns from the right, rows and columns swapped, BGR
    private const int MY = 0x80;
    private const int MX = 0x40;
    private const int MV = 0x20;
    private const int Bgr = 0x08;

    // a panel's flags in its row of Panels
    private const int FlagBgr = 0x01;
    private const int FlagInvert = 0x02;       // INVON after the table
    private const int FamilyMask = 0x0C;
    private const int FamilyIli9341 = 0x00;
    private const int FamilySt7735 = 0x04;
    private const int FamilySt7789 = 0x08;

    // a delay after a command of a table: count | Delay, then the milliseconds (255: 500)
    private const int Delay = 0x80;

    // the bytes of pixels streamed at a time from the stack: 64, 32 pixels
    private const int Chunk = 64;

    // the largest scale of text: a cell of 48 by 64 pixels, 96 bytes a row
    private const int MaxScale = 8;

    private readonly byte _bus;
    private readonly byte _cs;                 // each pin + 1: 0 (default, or -1) is pin -1, which Pin ignores
    private readonly byte _dc;
    private readonly byte _reset;
    private readonly TftPanel _panel;
    private readonly byte _rotation;
    private readonly byte _dx;                 // the panel's offsets in the chip's memory, for the rotation
    private readonly byte _dy;
    private readonly ushort _width;            // the screen's size, as the rotation turns it
    private readonly ushort _height;

    /// <summary>
    /// The <paramref name="panel"/> on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up), its chip select on
    /// <paramref name="cs"/>, DC on <paramref name="dc"/> and reset on <paramref name="reset"/> (-1: none, or tied to the
    /// board's reset), turned to <paramref name="rotation"/> (0 to 3): makes the pins outputs, high. Sends nothing yet.
    /// </summary>
    public Tft(int bus, int cs, int dc, int reset = -1, TftPanel panel = TftPanel.Ili9341, int rotation = 0)
    {
        _bus = (byte)bus;
        _cs = Stored(cs);
        _dc = Stored(dc);
        _reset = Stored(reset);
        _panel = (uint)panel < PanelCount ? panel : TftPanel.Ili9341;
        _rotation = (byte)(rotation & 3);
        _dx = (byte)Offset(_panel, _rotation, across: true);
        _dy = (byte)Offset(_panel, _rotation, across: false);
        _width = (ushort)Size(_panel, _rotation, across: true);
        _height = (ushort)Size(_panel, _rotation, across: false);
        Pin.Output(_cs - 1);
        Pin.Write(_cs - 1, true);
        Pin.Output(_dc - 1);
        Pin.Write(_dc - 1, true);
        Pin.Output(_reset - 1);
        Pin.Write(_reset - 1, true);
    }

    /// <summary>
    /// A panel of another chip with these commands, which sets it up itself (<see cref="Gc9a01"/>): only what draws is used
    /// of this one, on a screen of <paramref name="width"/> by <paramref name="height"/> pixels from the chip's first.
    /// </summary>
    internal Tft(int bus, int cs, int dc, int width, int height)
    {
        _bus = (byte)bus;
        _cs = Stored(cs);
        _dc = Stored(dc);
        _width = (ushort)width;
        _height = (ushort)height;
        Pin.Write(_cs - 1, true);
        Pin.Output(_cs - 1);
        Pin.Write(_dc - 1, true);
        Pin.Output(_dc - 1);
    }

    /// <summary>The pixels across, as the rotation turns the panel (320 for an ILI9341 in rotation 1).</summary>
    public int Width => _width;

    /// <summary>The pixels down, as the rotation turns the panel.</summary>
    public int Height => _height;

    /// <summary>
    /// Resets the panel (with its reset pin, if it has one), sends its <see cref="InitTable"/>, its rotation (MADCTL)
    /// and, if it needs it, INVON. The panel then shows what its memory holds (noise, after power-up): <see cref="Fill(ushort)"/>
    /// it.
    /// </summary>
    public void Open()
    {
        if (_dc == 0)
        {
            return;
        }

        if (_reset != 0)
        {
            Pin.Write(_reset - 1, false);
            Timing.DelayMilliseconds(1);
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(120);
        }

        var table = InitTable(_panel);
        var at = 0;
        while (at + 1 < table.Length)
        {
            var command = table[at];
            var count = table[at + 1];
            var parameters = count & ~Delay;
            Command(command, table.Slice(at + 2, parameters));
            at += 2 + parameters;
            if ((count & Delay) != 0)
            {
                var milliseconds = table[at++];
                Timing.DelayMilliseconds(milliseconds == 255 ? 500 : milliseconds);
            }
        }

        Span<byte> access = stackalloc byte[1];
        access[0] = MemoryAccessFor(_panel, _rotation);
        Command(MemoryAccess, access);
        if ((Flags(_panel) & FlagInvert) != 0)
        {
            Command(InvertOn, default);
        }
    }

    /// <summary>The whole screen in <paramref name="color"/> (RGB565).</summary>
    public void Fill(ushort color) => Rect(0, 0, Width, Height, color);

    /// <summary>
    /// A filled rectangle <paramref name="w"/> by <paramref name="h"/> pixels with its top left at <paramref name="x"/>,
    /// <paramref name="y"/>, in <paramref name="color"/>; the part off the screen is not drawn.
    /// </summary>
    public void Rect(int x, int y, int w, int h, ushort color)
    {
        var x0 = x < 0 ? 0 : x;
        var y0 = y < 0 ? 0 : y;
        var x1 = x + w > Width ? Width : x + w;
        var y1 = y + h > Height ? Height : y + h;
        if (x0 >= x1 || y0 >= y1 || _dc == 0)
        {
            return;
        }

        Span<byte> pixels = stackalloc byte[Chunk];
        for (var i = 0; i < Chunk; i += 2)
        {
            pixels[i] = (byte)(color >> 8);
            pixels[i + 1] = (byte)color;
        }

        Start(x0, y0, x1 - 1, y1 - 1);
        var left = (x1 - x0) * (y1 - y0);
        while (left > 0)
        {
            var now = left < Chunk / 2 ? left : Chunk / 2;
            Spi.Write(_bus, pixels[..(2 * now)]);
            left -= now;
        }

        Pin.Write(_cs - 1, true);
    }

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the screen.</summary>
    public void Pixel(int x, int y, ushort color)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height && _dc != 0)
        {
            Span<byte> pixel = stackalloc byte[2];
            pixel[0] = (byte)(color >> 8);
            pixel[1] = (byte)color;
            Start(x, y, x, y);
            Spi.Write(_bus, pixel);
            Pin.Write(_cs - 1, true);
        }
    }

    /// <summary>
    /// A line from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x1"/>, <paramref name="y1"/> in
    /// <paramref name="color"/>, pixel by pixel as Bresenham's algorithm chooses them (small, not fast: use
    /// <see cref="Rect(int, int, int, int, ushort)"/> for a straight one).
    /// </summary>
    public void Line(int x0, int y0, int x1, int y1, ushort color)
    {
        var dx = x1 > x0 ? x1 - x0 : x0 - x1;
        var dy = y1 > y0 ? y0 - y1 : y1 - y0;
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            Pixel(x0, y0, color);
            if (x0 == x1 && y0 == y1)
            {
                return;
            }

            var twice = 2 * error;
            if (twice >= dy)
            {
                error += dy;
                x0 += sx;
            }

            if (twice <= dx)
            {
                error += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> with its first char's top left at <paramref name="x"/>, <paramref name="y"/>: each
    /// char a cell of 6 by 8 pixels times <paramref name="scale"/> (1 to 8; clamped), its glyph in
    /// <paramref name="color"/> and the rest in <paramref name="background"/>; '?' for a char the font does not have.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, ushort color, ushort background, int scale = 1)
    {
        scale = scale < 1 ? 1 : scale > MaxScale ? MaxScale : scale;
        for (var i = 0; i < text.Length; i++)
        {
            Char(x + i * Font5x7.Advance * scale, y, text[i], color, background, scale);
        }
    }

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, ushort color, ushort background, int scale = 1)
    {
        scale = scale < 1 ? 1 : scale > MaxScale ? MaxScale : scale;
        var length = text is null ? 0 : text.Length;
        for (var i = 0; i < length; i++)
        {
            Char(x + i * Font5x7.Advance * scale, y, text![i], color, background, scale);
        }
    }

    /// <summary>Writes <paramref name="number"/> in decimal ('-' and its digits) as text, with no string made.</summary>
    public void Write(int x, int y, int number, ushort color, ushort background, int scale = 1)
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

        Write(x, y, (ReadOnlySpan<char>)digits[at..], color, background, scale);
    }

    /// <summary>The whole screen in <paramref name="color"/>: a name (<c>Color.Navy</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => Fill(color.ToRgb565());

    /// <summary>A filled rectangle as <see cref="Rect(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Rect(int x, int y, int w, int h, Rgb color) => Rect(x, y, w, h, color.ToRgb565());

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the screen.</summary>
    public void Pixel(int x, int y, Rgb color) => Pixel(x, y, color.ToRgb565());

    /// <summary>A line as <see cref="Line(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Line(int x0, int y0, int x1, int y1, Rgb color) => Line(x0, y0, x1, y1, color.ToRgb565());

    /// <summary>
    /// Writes <paramref name="text"/> as <see cref="Write(int, int, ReadOnlySpan{char}, ushort, ushort, int)"/> does, its
    /// glyphs in <paramref name="color"/> on <paramref name="background"/>: <c>tft.Write(0, 0, "Hi", Color.White,
    /// Color.Black)</c>.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, Rgb color, Rgb background, int scale = 1) =>
        Write(x, y, text, color.ToRgb565(), background.ToRgb565(), scale);

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, Rgb color, Rgb background, int scale = 1) =>
        Write(x, y, text, color.ToRgb565(), background.ToRgb565(), scale);

    /// <summary>Writes <paramref name="number"/> in decimal as text, with no string made.</summary>
    public void Write(int x, int y, int number, Rgb color, Rgb background, int scale = 1) =>
        Write(x, y, number, color.ToRgb565(), background.ToRgb565(), scale);

    /// <summary>
    /// <paramref name="r"/>, <paramref name="g"/> and <paramref name="b"/> (0 to 255; clamped) as RGB565, the colour the
    /// panels take: red's top 5 bits, green's top 6, blue's top 5 ((r &gt;&gt; 3) &lt;&lt; 11 | (g &gt;&gt; 2) &lt;&lt; 5 | b &gt;&gt; 3).
    /// </summary>
    public static ushort Rgb565(int r, int g, int b)
    {
        r = r < 0 ? 0 : r > 255 ? 255 : r;
        g = g < 0 ? 0 : g > 255 ? 255 : g;
        b = b < 0 ? 0 : b > 255 ? 255 : b;
        return (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
    }

    /// <summary>
    /// The commands that make the pixels after them fill <paramref name="x0"/> to <paramref name="x1"/> and
    /// <paramref name="y0"/> to <paramref name="y1"/> (the screen's, as <paramref name="rotation"/> turns it) of
    /// <paramref name="panel"/>, into <paramref name="bytes"/> (at least <see cref="WindowLength"/>): CASET, x0 and x1
    /// as 16 bits, high byte first; RASET, y0 and y1; RAMWR. Bytes 0, 5 and 10 are commands (DC low), the others their
    /// parameters (DC high). The panel's offsets for the rotation are added (an ST7789 of 240x240 in rotation 0 starts
    /// at row 80). Returns <see cref="WindowLength"/>.
    /// </summary>
    public static int Window(int x0, int y0, int x1, int y1, TftPanel panel, int rotation, Span<byte> bytes)
    {
        var dx = Offset(panel, rotation, across: true);
        var dy = Offset(panel, rotation, across: false);
        Put(bytes, 0, ColumnSet, x0 + dx, x1 + dx);
        Put(bytes, 5, RowSet, y0 + dy, y1 + dy);
        bytes[10] = MemoryWrite;
        return WindowLength;
    }

    /// <summary>
    /// The pixels of row <paramref name="row"/> (0 to 7, from the top; 7 is the blank row under the glyph) of
    /// <paramref name="character"/>'s cell at <paramref name="scale"/>, into <paramref name="pixels"/>: 6 × scale pixels,
    /// RGB565 high byte first, <paramref name="color"/> where the glyph has a dot and <paramref name="background"/>
    /// elsewhere (the sixth column is the gap to the next char). Returns the bytes written, 12 × scale, or 0 when
    /// <paramref name="pixels"/> is shorter. <see cref="Write(int, int, ReadOnlySpan{char}, ushort, ushort, int)"/> sends
    /// each row scale times.
    /// </summary>
    public static int TextRow(char character, int row, int scale, ushort color, ushort background, Span<byte> pixels)
    {
        var length = 2 * Font5x7.Advance * scale;
        if (scale < 1 || pixels.Length < length)
        {
            return 0;
        }

        var at = 0;
        for (var column = 0; column < Font5x7.Advance; column++)
        {
            var dot = (uint)row < Font5x7.Height && ((Font5x7.Column(character, column) >> row) & 1) != 0;
            var value = dot ? color : background;
            for (var i = 0; i < scale; i++)
            {
                pixels[at++] = (byte)(value >> 8);
                pixels[at++] = (byte)value;
            }
        }

        return length;
    }

    /// <summary>
    /// The commands that set <paramref name="panel"/> up, in Adafruit's encoding: each a command, its count of
    /// parameters (+ 0x80 when a wait follows), the parameters, and then the wait in milliseconds (255 for 500). The
    /// ILI9341's: SWRESET (150 ms), then Adafruit_ILI9341's <c>initcmd</c> (its vendor power settings EF, CF, ED, E8,
    /// CB, F7, EA, power C0 C1, VCOM C5 C7, MADCTL, VSCRSADD, COLMOD 0x55, frame rate B1, display function B6, F2, gamma
    /// 26 E0 E1, SLPOUT and DISPON with 150 ms each). The ST7735's: Adafruit's <c>Rcmd1</c> and <c>Rcmd3</c> (SWRESET 150
    /// ms, SLPOUT 500 ms, frame rates B1 B2 B3, inversion control B4, power C0 to C4, VCOM C5, INVOFF, MADCTL, COLMOD
    /// 0x05, gamma E0 E1, NORON 10 ms, DISPON 100 ms). The ST7789's: Adafruit's <c>generic_st7789</c> (SWRESET 150 ms,
    /// SLPOUT 10 ms, COLMOD 0x55, MADCTL, INVON, NORON, DISPON, 10 ms each). Their window commands (Rcmd2's, and the
    /// ST7789's CASET and RASET) are left out: every drawing sets its own window. In flash.
    /// </summary>
    public static ReadOnlySpan<byte> InitTable(TftPanel panel) => (Flags(panel) & FamilyMask) switch
    {
        FamilySt7735 => St7735Init,
        FamilySt7789 => St7789Init,
        _ => Ili9341Init,
    };

    /// <summary>The pixels across <paramref name="panel"/> in <paramref name="rotation"/>: its width, or its height in rotations 1 and 3.</summary>
    public static int WidthOf(TftPanel panel, int rotation) => Size(panel, rotation, across: true);

    /// <summary>The pixels down <paramref name="panel"/> in <paramref name="rotation"/>.</summary>
    public static int HeightOf(TftPanel panel, int rotation) => Size(panel, rotation, across: false);

    /// <summary>MADCTL for <paramref name="panel"/> in <paramref name="rotation"/>: the axes' directions and the colour order.</summary>
    public static byte MemoryAccessFor(TftPanel panel, int rotation)
    {
        // the ST77xx's (Adafruit's setRotation): MX MY, MY MV, none, MX MV; the ILI9341's is the same with MY the other way
        var flags = Flags(panel);
        var access = (rotation & 3) switch
        {
            0 => MX | MY,
            1 => MY | MV,
            2 => 0,
            _ => MX | MV,
        };
        if ((flags & FamilyMask) == FamilyIli9341)
        {
            access ^= MY;
        }

        return (byte)(access | ((flags & FlagBgr) != 0 ? Bgr : 0));
    }

    /// <summary>The panels of <see cref="TftPanel"/>: 10.</summary>
    private const int PanelCount = 10;

    /// <summary>
    /// Each panel's row: its width, its height / 8, the column and row offsets of rotations 0 and 1 (colstart,
    /// rowstart), those of rotations 2 and 3 (colstart2, rowstart2), its flags: Adafruit's values.
    /// </summary>
    private static ReadOnlySpan<byte> Panels =>
    [
        240, 320 / 8, 0, 0, 0, 0, FamilyIli9341 | FlagBgr,            // Ili9341
        240, 320 / 8, 0, 0, 0, 0, FamilySt7789,                       // St7789: 240x320
        240, 240 / 8, 0, 80, 0, 0, FamilySt7789,                      // St7789Square: 240x240, rows 80 to 319 at first
        135, 240 / 8, 53, 40, 52, 40, FamilySt7789,                   // St7789Small: 135x240, centred
        128, 160 / 8, 0, 0, 0, 0, FamilySt7735 | FlagBgr,             // St7735: the red tab
        128, 160 / 8, 0, 0, 0, 0, FamilySt7735,                       // St7735Black: the black tab, RGB
        128, 160 / 8, 2, 1, 2, 1, FamilySt7735 | FlagBgr,             // St7735Green: the green tab
        128, 128 / 8, 2, 3, 2, 1, FamilySt7735 | FlagBgr,             // St7735Square: 1.44-inch, the green tab 144
        80, 160 / 8, 24, 0, 24, 0, FamilySt7735,                      // St7735Mini: 0.96-inch, RGB
        80, 160 / 8, 26, 1, 26, 1, FamilySt7735 | FlagBgr | FlagInvert, // St7735MiniPlugin: 0.96-inch IPS, inverted
    ];

    private static ReadOnlySpan<byte> Ili9341Init =>
    [
        0x01, Delay, 150,                                              // SWRESET
        0xEF, 3, 0x03, 0x80, 0x02,
        0xCF, 3, 0x00, 0xC1, 0x30,
        0xED, 4, 0x64, 0x03, 0x12, 0x81,
        0xE8, 3, 0x85, 0x00, 0x78,
        0xCB, 5, 0x39, 0x2C, 0x00, 0x34, 0x02,
        0xF7, 1, 0x20,
        0xEA, 2, 0x00, 0x00,
        0xC0, 1, 0x23,                                                 // PWCTR1
        0xC1, 1, 0x10,                                                 // PWCTR2
        0xC5, 2, 0x3E, 0x28,                                           // VMCTR1
        0xC7, 1, 0x86,                                                 // VMCTR2
        0x36, 1, 0x48,                                                 // MADCTL
        0x37, 1, 0x00,                                                 // VSCRSADD
        0x3A, 1, 0x55,                                                 // COLMOD: 16 bits a pixel
        0xB1, 2, 0x00, 0x18,                                           // FRMCTR1
        0xB6, 3, 0x08, 0x82, 0x27,                                     // DFUNCTR
        0xF2, 1, 0x00,                                                 // 3-gamma off
        0x26, 1, 0x01,                                                 // GAMMASET
        0xE0, 15, 0x0F, 0x31, 0x2B, 0x0C, 0x0E, 0x08, 0x4E, 0xF1, 0x37, 0x07, 0x10, 0x03, 0x0E, 0x09, 0x00,
        0xE1, 15, 0x00, 0x0E, 0x14, 0x03, 0x11, 0x07, 0x31, 0xC1, 0x48, 0x08, 0x0F, 0x0C, 0x31, 0x36, 0x0F,
        0x11, Delay, 150,                                              // SLPOUT
        0x29, Delay, 150,                                              // DISPON
    ];

    private static ReadOnlySpan<byte> St7735Init =>
    [
        0x01, Delay, 150,                                              // SWRESET
        0x11, Delay, 255,                                              // SLPOUT, 500 ms
        0xB1, 3, 0x01, 0x2C, 0x2D,                                     // FRMCTR1
        0xB2, 3, 0x01, 0x2C, 0x2D,                                     // FRMCTR2
        0xB3, 6, 0x01, 0x2C, 0x2D, 0x01, 0x2C, 0x2D,                   // FRMCTR3
        0xB4, 1, 0x07,                                                 // INVCTR
        0xC0, 3, 0xA2, 0x02, 0x84,                                     // PWCTR1
        0xC1, 1, 0xC5,                                                 // PWCTR2
        0xC2, 2, 0x0A, 0x00,                                           // PWCTR3
        0xC3, 2, 0x8A, 0x2A,                                           // PWCTR4
        0xC4, 2, 0x8A, 0xEE,                                           // PWCTR5
        0xC5, 1, 0x0E,                                                 // VMCTR1
        0x20, 0,                                                       // INVOFF
        0x36, 1, 0xC8,                                                 // MADCTL
        0x3A, 1, 0x05,                                                 // COLMOD: 16 bits a pixel
        0xE0, 16, 0x02, 0x1C, 0x07, 0x12, 0x37, 0x32, 0x29, 0x2D, 0x29, 0x25, 0x2B, 0x39, 0x00, 0x01, 0x03, 0x10,
        0xE1, 16, 0x03, 0x1D, 0x07, 0x06, 0x2E, 0x2C, 0x29, 0x2D, 0x2E, 0x2E, 0x37, 0x3F, 0x00, 0x00, 0x02, 0x10,
        0x13, Delay, 10,                                               // NORON
        0x29, Delay, 100,                                              // DISPON
    ];

    private static ReadOnlySpan<byte> St7789Init =>
    [
        0x01, Delay, 150,                                              // SWRESET
        0x11, Delay, 10,                                               // SLPOUT
        0x3A, 1 | Delay, 0x55, 10,                                     // COLMOD: 16 bits a pixel
        0x36, 1, 0x08,                                                 // MADCTL
        0x21, Delay, 10,                                               // INVON
        0x13, Delay, 10,                                               // NORON
        0x29, Delay, 10,                                               // DISPON
    ];

    /// <summary>A panel's flags: its family, BGR, inverted.</summary>
    private static int Flags(TftPanel panel) => Panels[7 * (int)panel + 6];

    /// <summary>The screen's width (<paramref name="across"/>) or height as <paramref name="rotation"/> turns it.</summary>
    private static int Size(TftPanel panel, int rotation, bool across)
    {
        var row = 7 * (int)panel;
        var width = Panels[row];
        var height = Panels[row + 1] * 8;
        return across == ((rotation & 1) == 0) ? width : height;
    }

    /// <summary>
    /// The column (<paramref name="across"/>) or row offset of <paramref name="panel"/>'s pixels in the chip's memory in
    /// <paramref name="rotation"/>, as Adafruit's setRotation has them: the column and row offsets swap places with the
    /// axes, and rotations 2 and 3 take a second pair, which differs on the panels whose memory is larger than them on
    /// one side only (the ST7789's 240x240 and 135x240, the ST7735's 128x128).
    /// </summary>
    private static int Offset(TftPanel panel, int rotation, bool across)
    {
        // a row of Panels: width, height / 8, colstart, rowstart, colstart2, rowstart2: rotations 0 to 3 read
        // (colstart, rowstart), (rowstart, colstart2), (colstart2, rowstart2), (rowstart2, colstart)
        var at = 7 * (int)panel + 2 + (rotation & 3);
        return across ? Panels[at] : Panels[(rotation & 3) == 3 ? at - 3 : at + 1];
    }

    /// <summary>A command and its two 16-bit ends, high bytes first, at <paramref name="at"/>.</summary>
    private static void Put(Span<byte> bytes, int at, byte command, int start, int end)
    {
        bytes[at] = command;
        bytes[at + 1] = (byte)(start >> 8);
        bytes[at + 2] = (byte)start;
        bytes[at + 3] = (byte)(end >> 8);
        bytes[at + 4] = (byte)end;
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;

    /// <summary>One command and its parameters, chip select low around them: DC low for the command, high for the rest.</summary>
    internal void Command(byte command, ReadOnlySpan<byte> parameters)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = command;
        Pin.Write(_cs - 1, false);
        Pin.Write(_dc - 1, false);
        Spi.Write(_bus, bytes);
        Pin.Write(_dc - 1, true);
        if (parameters.Length > 0)
        {
            Spi.Write(_bus, parameters);
        }

        Pin.Write(_cs - 1, true);
    }

    /// <summary>
    /// Chip select low, and the window <paramref name="x0"/> to <paramref name="x1"/>, <paramref name="y0"/> to
    /// <paramref name="y1"/> set: the pixels follow, then chip select goes high.
    /// </summary>
    private void Start(int x0, int y0, int x1, int y1)
    {
        Span<byte> bytes = stackalloc byte[WindowLength];
        Put(bytes, 0, ColumnSet, x0 + _dx, x1 + _dx);
        Put(bytes, 5, RowSet, y0 + _dy, y1 + _dy);
        bytes[10] = MemoryWrite;
        Pin.Write(_cs - 1, false);
        for (var at = 0; at < WindowLength; at += 5)
        {
            Pin.Write(_dc - 1, false);
            Spi.Write(_bus, bytes.Slice(at, 1));
            Pin.Write(_dc - 1, true);
            if (at + 1 < WindowLength)
            {
                Spi.Write(_bus, bytes.Slice(at + 1, 4));
            }
        }
    }

    /// <summary>One char's cell at <paramref name="x"/>, <paramref name="y"/>, if all of it is on the screen.</summary>
    private void Char(int x, int y, char character, ushort color, ushort background, int scale)
    {
        var size = Font5x7.Advance * scale;
        if (x < 0 || y < 0 || x + size > Width || y + 8 * scale > Height || _dc == 0)
        {
            return;
        }

        Span<byte> pixels = stackalloc byte[2 * Font5x7.Advance * MaxScale];
        Start(x, y, x + size - 1, y + 8 * scale - 1);
        for (var row = 0; row < 8; row++)
        {
            var length = TextRow(character, row, scale, color, background, pixels);
            for (var i = 0; i < scale; i++)
            {
                Spi.Write(_bus, pixels[..length]);
            }
        }

        Pin.Write(_cs - 1, true);
    }
}

/// <summary>The TFT panels <see cref="Tft"/> knows: their chip, size, offsets, colour order and inversion (Adafruit's).</summary>
public enum TftPanel : byte
{
    /// <summary>An ILI9341, 240x320 (the 2.4-, 2.8- and 3.2-inch modules), BGR.</summary>
    Ili9341 = 0,

    /// <summary>An ST7789 of 240x320 (2.0-inch), inverted.</summary>
    St7789 = 1,

    /// <summary>An ST7789 of 240x240 (1.3- and 1.54-inch), inverted: in rotations 0 and 1 its pixels start 80 rows (columns) in.</summary>
    St7789Square = 2,

    /// <summary>An ST7789 of 135x240 (1.14-inch), inverted, centred in the chip's 240x320: 52 or 53 columns and 40 rows in.</summary>
    St7789Small = 3,

    /// <summary>An ST7735 of 128x160 (1.8-inch), Adafruit's "red tab": BGR, no offset.</summary>
    St7735 = 4,

    /// <summary>An ST7735 of 128x160, the "black tab": RGB, no offset.</summary>
    St7735Black = 5,

    /// <summary>An ST7735 of 128x160, the "green tab": BGR, 2 columns and 1 row in.</summary>
    St7735Green = 6,

    /// <summary>An ST7735 of 128x128 (1.44-inch, the "green tab 144"): BGR, 2 columns and 3 rows in (1 row in rotations 2 and 3).</summary>
    St7735Square = 7,

    /// <summary>An ST7735 of 80x160 (0.96-inch, Adafruit's "mini"): RGB, 24 columns in.</summary>
    St7735Mini = 8,

    /// <summary>An ST7735 of 80x160 (the 0.96-inch IPS modules, Adafruit's "mini plugin"): BGR, inverted, 26 columns and 1 row in.</summary>
    St7735MiniPlugin = 9,
}
