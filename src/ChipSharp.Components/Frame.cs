namespace ChipSharp.Components;

/// <summary>
/// Drawing on a monochrome picture in a buffer of the program's, laid out as an SSD1306's memory is: pages of 8 rows,
/// a byte for each column of a page, bit 0 the page's top row. <see cref="Ssd1306.Show"/> sends it to the panel:
/// <code>
/// Span&lt;byte&gt; frame = stackalloc byte[1024];       // 128x64: 128 bytes a page, 8 pages (512 for 128x32)
/// Frame.Rect(frame, 128, 0, 0, 128, 64, fill: false, on: true);
/// Frame.Line(frame, 128, 0, 0, 127, 63, on: true);
/// Frame.Text(frame, 128, 10, 28, "Hello");
/// oled.Show(frame);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A picture is <c>width</c> pixels wide (128 for the OLEDs) and as many pages high as the buffer holds: the pixel at
/// x, y (0, 0 at the top left) is bit y % 8 of byte (y / 8) × width + x (SSD1306 datasheet rev. 1.1, section 8.7). A
/// pixel outside the picture (x or y below 0, x at or past the width, y past the buffer's last page) is left alone,
/// so shapes and text that run off the edge are cut there, and nothing stops the program.
/// </para>
/// <para>
/// The buffer is the program's: none is kept here. On an Uno (2 KB of RAM) a 128x64 picture, 1024 bytes, is half the
/// RAM: use a 128x32 panel (512 bytes) there, or <see cref="Ssd1306"/>'s text, which needs no buffer. Nothing
/// allocates and nothing waits, so an interrupt handler may draw.
/// </para>
/// <para>
/// Plain C# with no call into ChipSharp.Hardware: it runs on .NET as on a chip, and the PC tests check its pixels there.
/// </para>
/// </remarks>
public static class Frame
{
    /// <summary>Turns every pixel of <paramref name="frame"/> off.</summary>
    public static void Clear(Span<byte> frame)
    {
        for (var i = 0; i < frame.Length; i++)
        {
            frame[i] = 0;
        }
    }

    /// <summary>
    /// Turns the pixel at <paramref name="x"/>, <paramref name="y"/> of a picture <paramref name="width"/> pixels wide on
    /// or off; nothing for one outside it.
    /// </summary>
    public static void Pixel(Span<byte> frame, int width, int x, int y, bool on)
    {
        if (x < 0 || x >= width || y < 0)
        {
            return;
        }

        var at = (y >> 3) * width + x;
        if (at < frame.Length)
        {
            var bit = (byte)(1 << (y & 7));
            frame[at] = on ? (byte)(frame[at] | bit) : (byte)(frame[at] & ~bit);
        }
    }

    /// <summary>True when the pixel at <paramref name="x"/>, <paramref name="y"/> is on; false for one outside the picture.</summary>
    public static bool Get(ReadOnlySpan<byte> frame, int width, int x, int y)
    {
        if (x < 0 || x >= width || y < 0)
        {
            return false;
        }

        var at = (y >> 3) * width + x;
        return at < frame.Length && (frame[at] & (1 << (y & 7))) != 0;
    }

    /// <summary>
    /// A line from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x1"/>, <paramref name="y1"/>, both
    /// ends on, the pixels between chosen as Bresenham's algorithm does.
    /// </summary>
    public static void Line(Span<byte> frame, int width, int x0, int y0, int x1, int y1, bool on)
    {
        var dx = x1 > x0 ? x1 - x0 : x0 - x1;
        var dy = y1 > y0 ? y0 - y1 : y1 - y0;
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            Pixel(frame, width, x0, y0, on);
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
    /// A rectangle <paramref name="w"/> by <paramref name="h"/> pixels with its top left at <paramref name="x"/>,
    /// <paramref name="y"/>: its edge (<paramref name="fill"/> false) or all of it; nothing when w or h is 0 or less.
    /// </summary>
    public static void Rect(Span<byte> frame, int width, int x, int y, int w, int h, bool fill, bool on)
    {
        for (var row = y; row < y + h; row++)
        {
            var edge = row == y || row == y + h - 1;
            for (var column = x; column < x + w; column++)
            {
                if (fill || edge || column == x || column == x + w - 1)
                {
                    Pixel(frame, width, column, row, on);
                }
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> with its first char's top left at <paramref name="x"/>, <paramref name="y"/>
    /// (any pixel, not only a page's top): each char a cell of 6 by 8 pixels, <see cref="Font5x7"/>'s glyph set to
    /// <paramref name="on"/> and the rest of the cell (the blank column right of it, the row under it) to the other,
    /// so text is readable on anything; '?' for a char the font does not have.
    /// </summary>
    public static void Text(Span<byte> frame, int width, int x, int y, ReadOnlySpan<char> text, bool on = true)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Char(frame, width, x + i * Font5x7.Advance, y, text[i], on);
        }
    }

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public static void Text(Span<byte> frame, int width, int x, int y, string text, bool on = true)
    {
        var length = text is null ? 0 : text.Length;
        for (var i = 0; i < length; i++)
        {
            Char(frame, width, x + i * Font5x7.Advance, y, text![i], on);
        }
    }

    /// <summary>
    /// Draws a picture of <paramref name="rows"/> with its top left at <paramref name="x"/>, <paramref name="y"/>: the
    /// rows from the top, 8 pixels each, bit 7 the leftmost, which <see cref="ChipSharp.Components.Picture.Row"/> draws
    /// as text. Each of its pixels is set as the picture has it, on or off, as a char's cell is; what runs off the
    /// picture's edge is cut.
    /// <code>
    /// Frame.Picture(frame, 128, 60, 28,
    ///     Picture.Row("..####.."),
    ///     Picture.Row(".#....#."),
    ///     Picture.Row("#.#..#.#"),
    ///     Picture.Row("#......#"),
    ///     Picture.Row("#.#..#.#"),
    ///     Picture.Row("#..##..#"),
    ///     Picture.Row(".#....#."),
    ///     Picture.Row("..####.."));
    /// </code>
    /// </summary>
    public static void Picture(Span<byte> frame, int width, int x, int y, params ReadOnlySpan<byte> rows)
    {
        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                Pixel(frame, width, x + column, y + row, ((rows[row] << column) & 128) != 0);
            }
        }
    }

    /// <summary>One char's cell of 6 by 8 pixels.</summary>
    private static void Char(Span<byte> frame, int width, int x, int y, char character, bool on)
    {
        for (var column = 0; column < Font5x7.Advance; column++)
        {
            var dots = Font5x7.Column(character, column);
            for (var row = 0; row < 8; row++)
            {
                Pixel(frame, width, x + column, y + row, ((dots >> row) & 1) != 0 == on);
            }
        }
    }
}
