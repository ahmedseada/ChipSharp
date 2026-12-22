using System.Runtime.InteropServices;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A colour TFT that <see cref="Tft"/> knows (an ILI9341, an ST7789 or an ST7735) wired by its 3-wire serial interface: chip
/// select, clock and data, maybe a reset pin, and no data/command (DC) pin. The board must be set to that mode by the chip's
/// interface pins (IM0 to IM3, or SPI4W on an ST7735); a display set to 4 wires understands none of this. Open the bus, make
/// one with its pins and panel, then <see cref="Open"/> it; it draws as <see cref="Tft"/> does, with the same members and the
/// same picture, straight on the panel, with no picture in RAM:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
/// var tft = new Tft3Wire(bus: 0, cs: 17, reset: 21, panel: TftPanel.Ili9341, rotation: 1);      // 320x240
/// tft.Open();
/// tft.Fill(Color.Black);
/// tft.Rect(10, 10, 100, 50, Color.Orange);
/// tft.Write(10, 80, "Hello", Color.White, Color.Black, scale: 2);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// In this mode each byte goes with a ninth bit before it, 0 for a command and 1 for its values and the pixels, as frames of 9
/// bits (<see cref="SpiFrames"/>, the spare bits last): ILI9341 datasheet V1.11, 7.1.9 and 7.6.1; ST7789VW V1.0, 8.4; ST7735S
/// V1.1, 9.4. The commands, the set-up tables, the panels' offsets and the rotations are <see cref="Tft"/>'s
/// (<see cref="Tft.InitTable"/>, <see cref="Tft.Window"/>, <see cref="Tft.MemoryAccessFor"/>).
/// </para>
/// <para>
/// <b>The chip select is needed</b>, unlike with <see cref="Tft"/>: its rise is what tells the chip where frames begin. It
/// goes high after a drawing's window, and again within a char, which the datasheets allow (ILI9341 7.1.11 and 7.1.12,
/// ST7789VW 8.5 and 8.6, ST7735S 9.5 and 9.6: data transfer break, and pause).
/// </para>
/// <para>
/// SPI mode 0. The datasheets' shortest clock for writing over three lines is 100 ns on the ILI9341 (18.3.3), 16 ns on the
/// ST7789VW (7.4.2) and 66 ns on the ST7735S (8.3): 10 MHz suits all three. Nothing is read, so the display's SDO stays
/// unwired, and a missing display goes unnoticed. The panels are 3.3 V parts, as with <see cref="Tft"/>.
/// </para>
/// <para>
/// A readonly struct of 10 bytes, no heap; one made with <c>default</c>, or with no chip select, does nothing. Nothing stops
/// the program: what is off the screen is not drawn. <see cref="Open"/> waits 0.2 to 0.8 s, the tables' waits; nothing else
/// waits but the bus.
/// </para>
/// <para>
/// How it is proven, for now: run in the Pico's and the Uno's simulators beside <see cref="Tft"/> against a model of the
/// displays, the same picture from both. Not yet tried on a real panel.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiFrames"/>, <see cref="Spi.Write"/>, <see cref="Pin.Write"/> and <see cref="Timing"/>:
/// ChipSharp compiles what a program calls of it with the program, and nothing of it into one that does not. On .NET itself
/// the constructor reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Tft3Wire
{
    // the commands; the drawings' are in Tft.Window
    private const byte MemoryAccess = 0x36;    // MADCTL
    private const byte InvertOn = 0x21;        // INVON

    // the frames: 9 bits, the first 1 for data; a pixel is two, its colour's high byte first
    private const int FrameBits = 9;
    private const int Data = 256;

    // the most values a command of the tables has (an ST7735's gamma), and the pixels of a rectangle sent at a time
    private const int MaxValues = 16;
    private const int Chunk = 32;

    // the largest scale of text, Tft's
    private const int MaxScale = 8;

    private readonly byte _bus;
    private readonly byte _cs;                 // each pin + 1; 0 (default, or -1): none, and with no CS nothing is done
    private readonly byte _reset;
    private readonly TftPanel _panel;
    private readonly byte _rotation;
    private readonly ushort _width;            // the screen's size, as the rotation turns it
    private readonly ushort _height;

    /// <summary>
    /// The <paramref name="panel"/> on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up), its chip select on
    /// <paramref name="cs"/> and its reset on <paramref name="reset"/> (-1: none, or tied to the board's reset), turned to
    /// <paramref name="rotation"/> (0 to 3): makes the pins outputs, high. Sends nothing yet.
    /// </summary>
    public Tft3Wire(int bus, int cs, int reset = -1, TftPanel panel = TftPanel.Ili9341, int rotation = 0)
    {
        _bus = (byte)bus;
        _cs = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        _reset = (uint)reset < 255 ? (byte)(reset + 1) : (byte)0;
        _panel = panel is >= TftPanel.Ili9341 and <= TftPanel.St7735MiniPlugin ? panel : TftPanel.Ili9341;
        _rotation = (byte)(rotation & 3);
        _width = (ushort)Tft.WidthOf(_panel, _rotation);
        _height = (ushort)Tft.HeightOf(_panel, _rotation);
        Pin.Write(_cs - 1, true);
        Pin.Output(_cs - 1);
        Pin.Write(_reset - 1, true);
        Pin.Output(_reset - 1);
    }

    /// <summary>The pixels across, as the rotation turns the panel (320 for an ILI9341 in rotation 1).</summary>
    public int Width => _width;

    /// <summary>The pixels down, as the rotation turns the panel.</summary>
    public int Height => _height;

    /// <summary>
    /// Resets the panel (with its reset pin, if it has one), sends its <see cref="Tft.InitTable"/>, its rotation (MADCTL)
    /// and, if it needs it, INVON. The panel then shows what its memory holds (noise, after power-up):
    /// <see cref="Fill(ushort)"/> it.
    /// </summary>
    public void Open()
    {
        if (_cs == 0)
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

        var table = Tft.InitTable(_panel);
        var at = 0;
        while (at + 1 < table.Length)
        {
            var command = table[at];
            var count = table[at + 1];
            var parameters = count & ~Tft.Delay;
            Command(command, table.Slice(at + 2, parameters));
            at += 2 + parameters;
            if ((count & Tft.Delay) != 0)
            {
                var milliseconds = table[at++];
                Timing.DelayMilliseconds(milliseconds == 255 ? 500 : milliseconds);
            }
        }

        Span<byte> access = stackalloc byte[1];
        access[0] = Tft.MemoryAccessFor(_panel, _rotation);
        Command(MemoryAccess, access);
        if ((TftSettings.Panels[7 * (int)_panel + 6] & Tft.FlagInvert) != 0)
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
        if (x0 >= x1 || y0 >= y1 || _cs == 0)
        {
            return;
        }

        // 32 pixels, whose 576 bits are whole bytes, sent again and again, then those left
        Window(x0, y0, x1 - 1, y1 - 1);
        Span<ushort> frames = stackalloc ushort[2 * Chunk];
        var left = (x1 - x0) * (y1 - y0);
        if (left >= Chunk)
        {
            Pixels(color, frames);
            Send(frames, left / Chunk);
            left %= Chunk;
        }

        if (left > 0)
        {
            Pixels(color, frames[..(2 * left)]);
            Send(frames[..(2 * left)], 1);
        }
    }

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the screen.</summary>
    public void Pixel(int x, int y, ushort color)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height && _cs != 0)
        {
            Window(x, y, x, y);
            Span<ushort> pixel = stackalloc ushort[2];
            Pixels(color, pixel);
            Send(pixel, 1);
        }
    }

    /// <summary>
    /// A line from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x1"/>, <paramref name="y1"/> in
    /// <paramref name="color"/>, the pixels <see cref="Tft.Line(int, int, int, int, ushort)"/> draws, one by one (small, not
    /// fast: use <see cref="Rect(int, int, int, int, ushort)"/> for a straight one).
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
    /// <paramref name="color"/> and the rest in <paramref name="background"/>; '?' for a char the font does not have. A char
    /// whose cell is not all on the screen is not drawn.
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
    /// Every frame goes out here: <paramref name="frames"/> packed, in their own memory, and sent <paramref name="times"/>
    /// times with chip select low. It goes high at the end, for the display to drop the spare bits, and between two times when
    /// there are any: the display's memory goes on where it was.
    /// </summary>
    private void Send(Span<ushort> frames, int times)
    {
        var bytes = MemoryMarshal.AsBytes(frames);
        var count = SpiFrames.Pack(FrameBits, frames, bytes);
        var whole = (frames.Length & 7) == 0;
        for (var i = 0; i < times; i++)
        {
            if (i == 0 || !whole)
            {
                // high for a microsecond at least: the datasheets ask 40 ns (tCHW: ILI9341 18.3.3, ST7789VW 7.4.2, ST7735S 8.3),
                // which two pin writes on a fast chip may undercut
                Pin.Write(_cs - 1, true);
                Timing.DelayMicroseconds(1);
                Pin.Write(_cs - 1, false);
            }

            Spi.Write(_bus, bytes[..count]);
        }

        Pin.Write(_cs - 1, true);
    }

    /// <summary>Fills <paramref name="frames"/> with pixels of <paramref name="color"/>, two frames each.</summary>
    private static void Pixels(ushort color, Span<ushort> frames)
    {
        for (var i = 0; i + 1 < frames.Length; i += 2)
        {
            frames[i] = (ushort)(Data | (color >> 8));
            frames[i + 1] = (ushort)(Data | (color & 255));
        }
    }

    /// <summary>One command and its values, chip select low around them.</summary>
    private void Command(byte command, ReadOnlySpan<byte> values)
    {
        Span<ushort> frames = stackalloc ushort[1 + MaxValues];
        frames[0] = command;
        for (var i = 0; i < values.Length; i++)
        {
            frames[i + 1] = (ushort)(Data | values[i]);
        }

        Send(frames[..(1 + values.Length)], 1);
    }

    /// <summary>
    /// The window <paramref name="x0"/> to <paramref name="x1"/>, <paramref name="y0"/> to <paramref name="y1"/> set, up to
    /// RAMWR, chip select low around it: the pixels follow when it is low again.
    /// </summary>
    private void Window(int x0, int y0, int x1, int y1)
    {
        Span<byte> bytes = stackalloc byte[Tft.WindowLength];
        Tft.Window(x0, y0, x1, y1, _panel, _rotation, bytes);
        Span<ushort> frames = stackalloc ushort[Tft.WindowLength];
        for (var i = 0; i < Tft.WindowLength; i++)
        {
            frames[i] = (ushort)(i is 0 or 5 or 10 ? bytes[i] : Data | bytes[i]);   // CASET, RASET and RAMWR are the commands
        }

        Send(frames, 1);
    }

    /// <summary>
    /// One char's cell at <paramref name="x"/>, <paramref name="y"/>, if all of it is on the screen: each of its 8 rows made
    /// once and sent <paramref name="scale"/> times. The pixels are those of <see cref="Tft.TextRow"/>.
    /// </summary>
    private void Char(int x, int y, char character, ushort color, ushort background, int scale)
    {
        var size = Font5x7.Advance * scale;
        if (x < 0 || y < 0 || x + size > Width || y + 8 * scale > Height || _cs == 0)
        {
            return;
        }

        Window(x, y, x + size - 1, y + 8 * scale - 1);
        Span<ushort> frames = stackalloc ushort[2 * Font5x7.Advance * MaxScale];
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < Font5x7.Advance; column++)
            {
                var dot = row < Font5x7.Height && ((Font5x7.Column(character, column) >> row) & 1) != 0;
                Pixels(dot ? color : background, frames.Slice(2 * column * scale, 2 * scale));
            }

            Send(frames[..(2 * size)], scale);
        }
    }
}
