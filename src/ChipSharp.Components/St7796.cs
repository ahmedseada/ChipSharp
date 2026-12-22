using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A colour TFT of 320 by 480 pixels (3.5- and 4.0-inch modules) on an SPI bus, behind an ST7796S or ST7796U, with a chip
/// select pin, a data/command (DC) pin and maybe a reset pin. Open the bus, make one with its pins, then <see cref="Open"/>
/// it; it draws as <see cref="Tft"/> does, straight on the panel, with no picture in RAM:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 15_000_000, mode: 0);
/// var tft = new St7796(bus: 0, cs: 17, dc: 20, reset: 21, rotation: 1);           // 480 across, 320 down
/// tft.Open();
/// tft.Fill(Color.Black);
/// tft.Rect(300, 100, 150, 80, Color.Orange);
/// tft.Write(10, 10, "Hello", Color.White, Color.Black, scale: 3);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The modules differ in their glass, which <see cref="TftOptions"/> says. As their makers' example programs set them:
/// LCDWIKI's MSP4020 and MSP4021 (4.0-inch) and MSP4030 and MSP4031 (4.0-inch, capacitive touch) are TN panels and take
/// <see cref="TftOptions.None"/>; LCDWIKI's MSP3525 and MSP3526 (3.5-inch, IPS) take <see cref="TftOptions.Inverted"/>;
/// Waveshare's 3.5inch Capacitive Touch LCD (IPS) takes <c>TftOptions.Inverted | TftOptions.Mirrored</c>. The panel fills the
/// chip's memory, so there are no offsets.
/// </para>
/// <para>
/// The chip takes the MIPI DCS commands the ones of <see cref="Tft"/> take ("ST7796S", Sitronix, V1.0, 2014/11,
/// http://www.lcdwiki.com/res/MSP4021/ST7796S-Sitronix.pdf, section 9.2) and 16 bits a pixel over SPI (8.4.2.3), so the
/// drawing is <see cref="Tft"/>'s own code. Its set-up is another, <see cref="InitTable"/>: the values of Adafruit's driver
/// (MIT; St7796Settings.cs says which file and what was changed), each of a register the datasheet describes. It leaves the
/// gamma curves and the panel's drive voltages as the chip has them, so a maker's own table may give a better picture on
/// its panel. <see cref="Open"/> pulses the reset pin, or sends SWRESET when there is none, waits 120 ms, sends the table,
/// MADCTL (0x36) for the rotation, INVON or INVOFF and SLPOUT, waits 120 ms, and sends DISPON.
/// </para>
/// <para>
/// SPI mode 0. The datasheet gives a write's clock 66 ns at least (7.4.3): 15 MHz. Filling the screen is 307,200 bytes,
/// 0.16 s at 15 MHz; an Uno, whose loop is slower than its bus, takes 1 s for it, so text and small rectangles suit it. An
/// <see cref="Ili9488"/> of the same size takes half as many bytes again. The chip is a 3.3 V part: the seller's page says
/// whether the module takes 5 V on its lines.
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
public readonly struct St7796
{
    private readonly Tft _tft;                 // what draws
    private readonly byte _reset;              // the pin + 1; 0: none
    private readonly byte _rotation;
    private readonly TftOptions _options;

    /// <summary>
    /// The panel on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up), its chip select on
    /// <paramref name="cs"/> (-1: tied low), DC on <paramref name="dc"/> and reset on <paramref name="reset"/> (-1: none, or
    /// tied to the board's reset), turned to <paramref name="rotation"/> (0 to 3, a quarter turn each; 1 and 3 are 480
    /// across), its glass as <paramref name="options"/> say: makes the pins outputs, high. Sends nothing yet.
    /// </summary>
    public St7796(int bus, int cs, int dc, int reset = -1, int rotation = 0, TftOptions options = TftOptions.None)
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
    public void Fill(ushort color) => _tft.Fill(color);

    /// <summary>The whole screen in <paramref name="color"/>: a name (<c>Color.Navy</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => _tft.Fill(color);

    /// <summary>
    /// A filled rectangle <paramref name="w"/> by <paramref name="h"/> pixels with its top left at <paramref name="x"/>,
    /// <paramref name="y"/>, in <paramref name="color"/> (RGB565); the part off the screen is not drawn.
    /// </summary>
    public void Rect(int x, int y, int w, int h, ushort color) => _tft.Rect(x, y, w, h, color);

    /// <summary>A filled rectangle as <see cref="Rect(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Rect(int x, int y, int w, int h, Rgb color) => _tft.Rect(x, y, w, h, color);

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/> (RGB565); nothing off the screen.</summary>
    public void Pixel(int x, int y, ushort color) => _tft.Pixel(x, y, color);

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the screen.</summary>
    public void Pixel(int x, int y, Rgb color) => _tft.Pixel(x, y, color);

    /// <summary>
    /// A line from <paramref name="x0"/>, <paramref name="y0"/> to <paramref name="x1"/>, <paramref name="y1"/> in
    /// <paramref name="color"/> (RGB565), pixel by pixel as <see cref="Tft.Line(int, int, int, int, ushort)"/> draws it.
    /// </summary>
    public void Line(int x0, int y0, int x1, int y1, ushort color) => _tft.Line(x0, y0, x1, y1, color);

    /// <summary>A line as <see cref="Line(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Line(int x0, int y0, int x1, int y1, Rgb color) => _tft.Line(x0, y0, x1, y1, color);

    /// <summary>
    /// Writes <paramref name="text"/> with its first char's top left at <paramref name="x"/>, <paramref name="y"/>, each
    /// char a cell of 6 by 8 pixels times <paramref name="scale"/> (1 to 8; clamped), as
    /// <see cref="Tft.Write(int, int, ReadOnlySpan{char}, ushort, ushort, int)"/> does, in RGB565 colours.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, ushort color, ushort background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, ushort color, ushort background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="number"/> in decimal ('-' and its digits) as text, with no string made.</summary>
    public void Write(int x, int y, int number, ushort color, ushort background, int scale = 1) =>
        _tft.Write(x, y, number, color, background, scale);

    /// <summary>
    /// Writes <paramref name="text"/>, its glyphs in <paramref name="color"/> on <paramref name="background"/>:
    /// <c>tft.Write(400, 300, "Hi", Color.White, Color.Black)</c>.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="number"/> in decimal as text, with no string made.</summary>
    public void Write(int x, int y, int number, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, number, color, background, scale);

    /// <summary>MADCTL for <paramref name="rotation"/> (0 to 3) and <paramref name="options"/>: the axes' directions and the colours' order (9.2.28).</summary>
    public static byte MemoryAccessFor(int rotation, TftOptions options = TftOptions.None) =>
        LargeTft.MemoryAccessFor(rotation, options);

    /// <summary>
    /// The commands that set the panel up between its reset and MADCTL, each a command, the count of its values, and the
    /// values; no waits. In flash. Adafruit's values (St7796Settings.cs).
    /// </summary>
    public static ReadOnlySpan<byte> InitTable => St7796Settings.Table;
}
