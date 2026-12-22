using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A colour TFT of 320 by 480 pixels (the 3.5-inch modules) on an SPI bus, behind an ILI9488, with a chip select pin, a
/// data/command (DC) pin and maybe a reset pin. Open the bus, make one with its pins, then <see cref="Open"/> it; it has
/// <see cref="Tft"/>'s members and draws straight on the panel, with no picture in RAM:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 20_000_000, mode: 0);
/// var tft = new Ili9488(bus: 0, cs: 17, dc: 20, reset: 21, rotation: 1);          // 480 across, 320 down
/// tft.Open();
/// tft.Fill(Color.Black);
/// tft.Rect(300, 100, 150, 80, Color.Orange);
/// tft.Write(10, 10, "Hello", Color.White, Color.Black, scale: 3);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Three bytes a pixel.</b> Over SPI the chip takes 18 bits a pixel, a byte for each of red, green and blue whose top 6
/// bits count, or 8 colours; not the 16 bits of RGB565 ("ILI9488", ILI Technology Corp., V100,
/// https://www.hpinfotech.ro/ILI9488.pdf, 4.7.2.1 and 4.7.2.2. The list in 4.7.2 names RGB565 as well, without a format for
/// it, and LCDWIKI's example program for its module sends three bytes). So the drawing here is its own: each colour is spread over three bytes as it goes
/// out, a few pixels at a time from the stack. The colours a program gives are the same as for <see cref="Tft"/>: an RGB565
/// number (<see cref="Tft.Rgb565"/>, <see cref="Tft.White"/>), or a <see cref="Color"/>, an <see cref="Rgb"/> or an
/// <see cref="Hsv"/>, of which this panel shows 6 bits of red and blue, not 5.
/// </para>
/// <para>
/// What that costs: filling the screen is 460,800 bytes, half as many again as an <see cref="St7796"/>'s 307,200. At the
/// most their datasheets allow, 0.18 s at 20 MHz against 0.16 s at 15 MHz; at the same clock, one and a half times as long:
/// on the simulated Uno (8 MHz) 1.45 s against 0.97 s, and text 1.4 times as long.
/// </para>
/// <para>
/// The modules: LCDWIKI's MSP3520 and MSP3521 (the red 3.5-inch ones, a TN panel) take <see cref="TftOptions.None"/>, by the
/// maker's example program. An IPS panel wants <see cref="TftOptions.Inverted"/>. The panel fills the chip's memory, so
/// there are no offsets. The display's SDO pin can stay unwired: this driver never reads, and a touch controller or an SD card
/// on the same bus then has the line to itself.
/// </para>
/// <para>
/// The commands are the MIPI DCS ones of <see cref="Tft"/> (datasheet, 5.2), the set-up is <see cref="InitTable"/>: the
/// values of the driver esp_lcd_ili9488 (MIT; Ili9488Settings.cs says which file and what was changed), each of a register
/// the datasheet describes. The gamma curves and the voltages in it are the choice of that driver for its panel. <see cref="Open"/>
/// pulses the reset pin, or sends SWRESET when there is none, waits 120 ms, sends the table, MADCTL (0x36) for the rotation,
/// INVON or INVOFF and SLPOUT, waits 120 ms, and sends DISPON.
/// </para>
/// <para>
/// SPI mode 0, a write's clock 50 ns at least (17.4.3): 20 MHz. The chip is a 3.3 V part: on an Uno, put a level shifter in,
/// or take a module that has one.
/// </para>
/// <para>
/// A readonly struct of 16 bytes, no heap; one made with <c>default</c>, or with no DC pin, does nothing. The chip is never
/// read, so a missing one goes unnoticed. Nothing waits but the bus and <see cref="Open"/> (a quarter of a second), nothing
/// stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's commands and memory. Not yet tried on a real board, so the picture's
/// colours and contrast are unproven.
/// </para>
/// </remarks>
public readonly struct Ili9488
{
    // the bytes of pixels streamed at a time from the stack: 63, 21 pixels
    private const int Chunk = 63;

    // the largest scale of text: a cell of 48 by 64 pixels, 144 bytes a row
    private const int MaxScale = 8;

    private readonly Tft _tft;                 // the pins, the size, the commands and the windows
    private readonly byte _reset;              // the pin + 1; 0: none
    private readonly byte _rotation;
    private readonly TftOptions _options;

    /// <summary>
    /// The panel on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up), its chip select on
    /// <paramref name="cs"/> (-1: tied low), DC on <paramref name="dc"/> and reset on <paramref name="reset"/> (-1: none, or
    /// tied to the board's reset), turned to <paramref name="rotation"/> (0 to 3, a quarter turn each; 1 and 3 are 480
    /// across), its glass as <paramref name="options"/> say: makes the pins outputs, high. Sends nothing yet.
    /// </summary>
    public Ili9488(int bus, int cs, int dc, int reset = -1, int rotation = 0, TftOptions options = TftOptions.None)
    {
        _tft = LargeTft.Drawing(bus, cs, dc, rotation);
        _reset = LargeTft.ResetPin(reset);
        _rotation = (byte)(rotation & 3);
        _options = options;
    }

    /// <summary>The pixels across, as the rotation turns the panel: 320, or 480 in rotations 1 and 3.</summary>
    public int Width => _tft.Width;

    /// <summary>The pixels down, as the rotation turns the panel: 480, or 320 in rotations 1 and 3.</summary>
    public int Height => _tft.Height;

    /// <summary>
    /// Resets the panel, sets it up (<see cref="InitTable"/>), turns it and switches it on. It then shows what its memory
    /// holds (noise, after power-up): <see cref="Fill(Rgb)"/> it.
    /// </summary>
    public void Open() => LargeTft.Open(_tft, _reset, InitTable, _rotation, _options);

    /// <summary>The whole screen in <paramref name="color"/> (RGB565).</summary>
    public void Fill(ushort color) => Fill(Rgb.FromRgb565(color));

    /// <summary>The whole screen in <paramref name="color"/>: a name (<c>Color.Navy</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => Rect(0, 0, Width, Height, color);

    /// <summary>
    /// A filled rectangle <paramref name="w"/> by <paramref name="h"/> pixels with its top left at <paramref name="x"/>,
    /// <paramref name="y"/>, in <paramref name="color"/> (RGB565); the part off the screen is not drawn.
    /// </summary>
    public void Rect(int x, int y, int w, int h, ushort color) => Rect(x, y, w, h, Rgb.FromRgb565(color));

    /// <summary>A filled rectangle as <see cref="Rect(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Rect(int x, int y, int w, int h, Rgb color)
    {
        var x0 = x < 0 ? 0 : x;
        var y0 = y < 0 ? 0 : y;
        var x1 = x + w > Width ? Width : x + w;
        var y1 = y + h > Height ? Height : y + h;
        if (x0 >= x1 || y0 >= y1)
        {
            return;                                                    // one with no pins has no width either
        }

        Span<byte> pixels = stackalloc byte[Chunk];
        for (var i = 0; i < Chunk; i += 3)
        {
            Put(pixels, i, color);
        }

        _tft.Start(x0, y0, x1 - 1, y1 - 1);
        var left = (x1 - x0) * (y1 - y0);
        while (left > 0)
        {
            var now = left < Chunk / 3 ? left : Chunk / 3;
            _tft.Send(pixels[..(3 * now)]);
            left -= now;
        }

        _tft.End();
    }

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/> (RGB565); nothing off the screen.</summary>
    public void Pixel(int x, int y, ushort color) => Pixel(x, y, Rgb.FromRgb565(color));

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the screen.</summary>
    public void Pixel(int x, int y, Rgb color)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height)
        {
            Span<byte> pixel = stackalloc byte[3];
            Put(pixel, 0, color);
            _tft.Start(x, y, x, y);
            _tft.Send(pixel);
            _tft.End();
        }
    }

    /// <summary>
    /// A line from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x1"/>, <paramref name="y1"/> in
    /// <paramref name="color"/> (RGB565), pixel by pixel as <see cref="Tft.Line(int, int, int, int, ushort)"/> draws it.
    /// </summary>
    public void Line(int x0, int y0, int x1, int y1, ushort color) => Line(x0, y0, x1, y1, Rgb.FromRgb565(color));

    /// <summary>A line as <see cref="Line(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Line(int x0, int y0, int x1, int y1, Rgb color)
    {
        // Bresenham's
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
    /// Writes <paramref name="text"/> with its first char's top left at <paramref name="x"/>, <paramref name="y"/>, each
    /// char a cell of 6 by 8 pixels times <paramref name="scale"/> (1 to 8; clamped), as
    /// <see cref="Tft.Write(int, int, ReadOnlySpan{char}, ushort, ushort, int)"/> does, in RGB565 colours.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, ushort color, ushort background, int scale = 1) =>
        Write(x, y, text, Rgb.FromRgb565(color), Rgb.FromRgb565(background), scale);

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, ushort color, ushort background, int scale = 1) =>
        Write(x, y, text, Rgb.FromRgb565(color), Rgb.FromRgb565(background), scale);

    /// <summary>Writes <paramref name="number"/> in decimal ('-' and its digits) as text, with no string made.</summary>
    public void Write(int x, int y, int number, ushort color, ushort background, int scale = 1) =>
        Write(x, y, number, Rgb.FromRgb565(color), Rgb.FromRgb565(background), scale);

    /// <summary>
    /// Writes <paramref name="text"/>, its glyphs in <paramref name="color"/> on <paramref name="background"/>:
    /// <c>tft.Write(400, 300, "Hi", Color.White, Color.Black)</c>. A char whose cell is not all on the screen is not drawn.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, Rgb color, Rgb background, int scale = 1)
    {
        scale = Clamp(scale);
        for (var i = 0; i < text.Length; i++)
        {
            Char(x + i * Font5x7.Advance * scale, y, text[i], color, background, scale);
        }
    }

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, Rgb color, Rgb background, int scale = 1)
    {
        scale = Clamp(scale);
        var length = text is null ? 0 : text.Length;
        for (var i = 0; i < length; i++)
        {
            Char(x + i * Font5x7.Advance * scale, y, text![i], color, background, scale);
        }
    }

    /// <summary>Writes <paramref name="number"/> in decimal as text, with no string made.</summary>
    public void Write(int x, int y, int number, Rgb color, Rgb background, int scale = 1)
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

    /// <summary>
    /// The pixels of row <paramref name="row"/> (0 to 7, from the top) of <paramref name="character"/>'s cell at
    /// <paramref name="scale"/>, into <paramref name="pixels"/>, as <see cref="Tft.TextRow"/> gives them, but three bytes a
    /// pixel: red, green, blue. Returns the bytes written, 18 × scale, or 0 when <paramref name="pixels"/> is shorter.
    /// </summary>
    public static int TextRow(char character, int row, int scale, Rgb color, Rgb background, Span<byte> pixels)
    {
        var length = 3 * Font5x7.Advance * scale;
        if (scale < 1 || pixels.Length < length)
        {
            return 0;
        }

        var at = 0;
        for (var column = 0; column < Font5x7.Advance; column++)
        {
            var dot = (uint)row < Font5x7.Height && ((Font5x7.Column(character, column) >> row) & 1) != 0;
            for (var i = 0; i < scale; i++)
            {
                Put(pixels, at, dot ? color : background);
                at += 3;
            }
        }

        return length;
    }

    /// <summary>MADCTL for <paramref name="rotation"/> (0 to 3) and <paramref name="options"/>: the axes' directions and the colours' order (5.2.30).</summary>
    public static byte MemoryAccessFor(int rotation, TftOptions options = TftOptions.None) =>
        LargeTft.MemoryAccessFor(rotation, options);

    /// <summary>
    /// The commands that set the panel up between its reset and MADCTL, each a command, the count of its values, and the
    /// values; no waits. In flash. The values of esp_lcd_ili9488 (Ili9488Settings.cs).
    /// </summary>
    public static ReadOnlySpan<byte> InitTable => Ili9488Settings.Table;

    private static int Clamp(int scale) => scale < 1 ? 1 : scale > MaxScale ? MaxScale : scale;

    /// <summary>A pixel's three bytes: the chip takes the top 6 bits of each (4.7.2.2).</summary>
    private static void Put(Span<byte> pixels, int at, Rgb color)
    {
        pixels[at] = color.Red;
        pixels[at + 1] = color.Green;
        pixels[at + 2] = color.Blue;
    }

    /// <summary>One char's cell at <paramref name="x"/>, <paramref name="y"/>, if all of it is on the screen.</summary>
    private void Char(int x, int y, char character, Rgb color, Rgb background, int scale)
    {
        var size = Font5x7.Advance * scale;
        if (x < 0 || y < 0 || x + size > Width || y + 8 * scale > Height)
        {
            return;
        }

        Span<byte> pixels = stackalloc byte[3 * Font5x7.Advance * MaxScale];
        _tft.Start(x, y, x + size - 1, y + 8 * scale - 1);
        for (var row = 0; row < 8; row++)
        {
            var length = TextRow(character, row, scale, color, background, pixels);
            for (var i = 0; i < scale; i++)
            {
                _tft.Send(pixels[..length]);
            }
        }

        _tft.End();
    }
}
