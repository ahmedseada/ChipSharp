using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A round colour TFT of 240 by 240 pixels (the 1.28-inch modules) on an SPI bus, behind a GC9A01 (GC9A01A), with a chip
/// select pin, a data/command (DC) pin and maybe a reset pin. Open the bus, make one with its pins, then
/// <see cref="Open"/> it; it draws as <see cref="Tft"/> does, straight on the panel, with no picture in RAM:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 20_000_000, mode: 0);
/// var dial = new Gc9a01(bus: 0, cs: 17, dc: 20, reset: 21);
/// dial.Open();
/// dial.Fill(Color.Black);
/// dial.Line(120, 120, 120, 20, Color.Red);            // a hand from the middle up
/// dial.Write(84, 170, "12:30", Color.White, Color.Black, scale: 2);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip takes the MIPI DCS commands the ones of <see cref="Tft"/> take ("GC9A01 DataSheet", Rev. 1.0 Preliminary,
/// https://files.waveshare.com/upload/5/5e/GC9A01A.pdf, section 6.2), so the drawing is <see cref="Tft"/>'s own code; its
/// set-up is another, <see cref="InitTable"/>. <see cref="Open"/> pulses the reset pin when there is one (low 1 ms, then
/// 120 ms), sends the table, then MADCTL (0x36) for the rotation, INVON (0x21), as the panel shows every colour the other
/// way round without it, SLPOUT (0x11), 120 ms, and DISPON (0x29).
/// </para>
/// <para>
/// <b>Most of the set-up is not documented.</b> The table's values are the panel maker's, in the maker's order, as the
/// example code of Waveshare's 1.28inch LCD Module has them (https://files.waveshare.com/upload/8/8d/LCD_Module_code.zip);
/// Zephyr's driver of the chip has the same, Adafruit's leaves 0x70 out, Espressif's has other values for seven. Of its
/// registers the datasheet describes 0xFE, 0xEF, 0xB6, 0x3A, 0xC3, 0xC4, 0xC9, 0xE8 and 0xF0 to 0xF3, though not why these
/// values; it does not mention 0xEB, 0x84 to 0x90, 0xBD, 0xBC, 0xFF, 0xBE, 0xE1, 0xDF, 0xED, 0xAE, 0xCD, 0x70, 0x62 to
/// 0x64, 0x66, 0x67, 0x74 and 0x98, so nobody can say from it what they do. The table marks each line.
/// </para>
/// <para>
/// The screen is a circle: the pixels of the square's corners are in the chip and on no glass. A row <c>y</c> pixels from
/// the middle shows about the square root of 120² - y² pixels to each side of it. The colours are RGB565 numbers
/// (<see cref="Tft.Rgb565"/>, <see cref="Tft.White"/>), or a <see cref="Color"/>, an <see cref="Rgb"/> or an
/// <see cref="Hsv"/>.
/// </para>
/// <para>
/// SPI mode 0; the datasheet lets the clock's period go down to 10 ns for writes (7.3.4, table 48), so 20 MHz and more
/// are fine on short wires. Filling the screen is 115,200 bytes, 46 ms at 20 MHz. The chip is a 3.3 V part; the modules
/// have a regulator, and some take 5 V on their lines too: the seller's page says.
/// </para>
/// <para>
/// A readonly struct of 14 bytes, no heap; one made with <c>default</c> has no pins, and does nothing. The chip is never
/// read, so a missing one goes unnoticed. Nothing waits but the bus and <see cref="Open"/> (a quarter of a second),
/// nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the documented commands and the chip's memory. Not yet tried on a real board, so
/// the undocumented values rest on their published use alone.
/// </para>
/// <para>
/// Plain C# over <see cref="Tft"/>, <see cref="Spi"/>, <see cref="Pin"/> and <see cref="Timing.DelayMilliseconds"/>:
/// ChipSharp compiles what a program calls of it with the program, and nothing of it into one that does not.
/// <see cref="InitTable"/> and <see cref="MemoryAccessFor"/> run on .NET too; the rest reaches ChipSharp.Hardware, which
/// throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Gc9a01
{
    /// <summary>The pixels across, in every rotation: 240.</summary>
    public const int Width = 240;

    /// <summary>The pixels down, in every rotation: 240.</summary>
    public const int Height = 240;

    // the commands (datasheet, 6.2)
    private const byte SleepOut = 0x11;
    private const byte InvertOn = 0x21;
    private const byte DisplayOn = 0x29;
    private const byte MemoryAccess = 0x36;

    // MADCTL's bits (6.2.18): the rows from the bottom, the columns from the right, rows and columns swapped, BGR
    private const byte MY = 0x80;
    private const byte MX = 0x40;
    private const byte MV = 0x20;
    private const byte Bgr = 0x08;

    private readonly Tft _tft;                 // what draws
    private readonly byte _reset;              // the pin + 1; 0: none
    private readonly byte _rotation;

    /// <summary>
    /// The panel on <paramref name="bus"/> (which <see cref="Spi.Open"/> sets up), its chip select on
    /// <paramref name="cs"/>, DC on <paramref name="dc"/> and reset on <paramref name="reset"/> (-1: none, or tied to the
    /// board's reset), turned to <paramref name="rotation"/> (0 to 3, a quarter turn each): makes the pins outputs, high.
    /// Sends nothing yet.
    /// </summary>
    public Gc9a01(int bus, int cs, int dc, int reset = -1, int rotation = 0)
    {
        _tft = (uint)dc < 255 ? new Tft(bus, cs, dc, Width, Height) : default;
        _reset = (uint)reset < 255 ? (byte)(reset + 1) : (byte)0;
        _rotation = (byte)(rotation & 3);
        if (_reset != 0)
        {
            Pin.Write(reset, true);
            Pin.Output(reset);
        }
    }

    /// <summary>
    /// Resets the panel (with its reset pin, if it has one), sets it up (<see cref="InitTable"/>), turns it and switches it
    /// on. It then shows what its memory holds (noise, after power-up): <see cref="Fill(Rgb)"/> it.
    /// </summary>
    public void Open()
    {
        if (_tft.Width == 0)
        {
            return;                                                    // made with default, or with no DC
        }

        if (_reset != 0)
        {
            Pin.Write(_reset - 1, false);
            Timing.DelayMilliseconds(1);
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(120);
        }

        var table = InitTable;
        for (var at = 0; at < table.Length; at += 2 + table[at + 1])
        {
            _tft.Command(table[at], table.Slice(at + 2, table[at + 1]));
        }

        Span<byte> access = stackalloc byte[1];
        access[0] = MemoryAccessFor(_rotation);
        _tft.Command(MemoryAccess, access);
        _tft.Command(InvertOn, default);
        _tft.Command(SleepOut, default);
        Timing.DelayMilliseconds(120);                                 // 5 ms by 6.2.4; the maker's example waits 120
        _tft.Command(DisplayOn, default);
    }

    /// <summary>The whole screen in <paramref name="color"/> (RGB565).</summary>
    public void Fill(ushort color) => _tft.Fill(color);

    /// <summary>The whole screen in <paramref name="color"/>: a name (<c>Color.Navy</c>), an <see cref="Rgb"/> or an <see cref="Hsv"/>.</summary>
    public void Fill(Rgb color) => _tft.Fill(color);

    /// <summary>
    /// A filled rectangle <paramref name="w"/> by <paramref name="h"/> pixels with its top left at <paramref name="x"/>,
    /// <paramref name="y"/>, in <paramref name="color"/> (RGB565); the part off the square is not drawn.
    /// </summary>
    public void Rect(int x, int y, int w, int h, ushort color) => _tft.Rect(x, y, w, h, color);

    /// <summary>A filled rectangle as <see cref="Rect(int, int, int, int, ushort)"/> draws it, in <paramref name="color"/>.</summary>
    public void Rect(int x, int y, int w, int h, Rgb color) => _tft.Rect(x, y, w, h, color);

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/> (RGB565); nothing off the square.</summary>
    public void Pixel(int x, int y, ushort color) => _tft.Pixel(x, y, color);

    /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> in <paramref name="color"/>; nothing off the square.</summary>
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
    /// <c>dial.Write(90, 110, "Hi", Color.White, Color.Black)</c>.
    /// </summary>
    public void Write(int x, int y, ReadOnlySpan<char> text, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="text"/> as the span overload does; nothing for null.</summary>
    public void Write(int x, int y, string text, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, text, color, background, scale);

    /// <summary>Writes <paramref name="number"/> in decimal as text, with no string made.</summary>
    public void Write(int x, int y, int number, Rgb color, Rgb background, int scale = 1) =>
        _tft.Write(x, y, number, color, background, scale);

    /// <summary>
    /// MADCTL for <paramref name="rotation"/> (0 to 3): the axes' directions, with the colours in BGR (6.2.18). The panel's
    /// columns already run from the left, as the table turns the chip's outputs round (0xB6, SS); a driver that leaves them
    /// sets MX instead, for the same picture.
    /// </summary>
    public static byte MemoryAccessFor(int rotation) => (rotation & 3) switch
    {
        0 => Bgr,
        1 => MX | MV | Bgr,
        2 => MX | MY | Bgr,
        _ => MY | MV | Bgr,
    };

    /// <summary>
    /// The commands that set the panel up between its reset and MADCTL, each a command, the count of its values, and the
    /// values; no waits. In flash. A line with a section has its register in the datasheet there; the others' are not in it
    /// at all.
    /// </summary>
    public static ReadOnlySpan<byte> InitTable =>
    [
        0xFE, 0,                                                       // inter register enable 1 (6.4.8), then 2 (6.4.9): the
        0xEF, 0,                                                       // registers after them take values
        0xEB, 1, 0x14,                                                 // not documented
        0x84, 1, 0x40,                                                 // not documented
        0x85, 1, 0xFF,                                                 // not documented
        0x86, 1, 0xFF,                                                 // not documented
        0x87, 1, 0xFF,                                                 // not documented
        0x88, 1, 0x0A,                                                 // not documented
        0x89, 1, 0x21,                                                 // not documented
        0x8A, 1, 0x00,                                                 // not documented
        0x8B, 1, 0x80,                                                 // not documented
        0x8C, 1, 0x01,                                                 // not documented
        0x8D, 1, 0x01,                                                 // not documented
        0x8E, 1, 0xFF,                                                 // not documented
        0x8F, 1, 0xFF,                                                 // not documented
        0xB6, 2, 0x00, 0x20,                                           // display function (6.3.3): SS, from source S360 on
        0x3A, 1, 0x55,                                                 // COLMOD (6.2.22): 16 bits a pixel
        0x90, 4, 0x08, 0x08, 0x08, 0x08,                               // not documented
        0xBD, 1, 0x06,                                                 // not documented
        0xBC, 1, 0x00,                                                 // not documented
        0xFF, 3, 0x60, 0x01, 0x04,                                     // not documented
        0xC3, 1, 0x13,                                                 // power 2 (6.4.4): VREG1's voltages
        0xC4, 1, 0x13,                                                 // power 3 (6.4.5): VREG2's
        0xC9, 1, 0x22,                                                 // power 4 (6.4.6): both
        0xBE, 1, 0x11,                                                 // not documented
        0xE1, 2, 0x10, 0x0E,                                           // not documented
        0xDF, 3, 0x21, 0x0C, 0x02,                                     // not documented
        0xF0, 6, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A,                   // gamma 1 to 4 (6.4.10 to 6.4.13)
        0xF1, 6, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F,
        0xF2, 6, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A,
        0xF3, 6, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F,
        0xED, 2, 0x1B, 0x0B,                                           // not documented
        0xAE, 1, 0x77,                                                 // not documented
        0xCD, 1, 0x63,                                                 // not documented
        0x70, 9, 0x07, 0x07, 0x04, 0x0E, 0x0F, 0x09, 0x07, 0x08, 0x03, // not documented
        0xE8, 1, 0x34,                                                 // frame rate (6.4.1): 4-dot inversion
        0x62, 12, 0x18, 0x0D, 0x71, 0xED, 0x70, 0x70, 0x18, 0x0F, 0x71, 0xEF, 0x70, 0x70, // not documented
        0x63, 12, 0x18, 0x11, 0x71, 0xF1, 0x70, 0x70, 0x18, 0x13, 0x71, 0xF3, 0x70, 0x70, // not documented
        0x64, 7, 0x28, 0x29, 0xF1, 0x01, 0xF1, 0x00, 0x07,             // not documented
        0x66, 10, 0x3C, 0x00, 0xCD, 0x67, 0x45, 0x45, 0x10, 0x00, 0x00, 0x00, // not documented
        0x67, 10, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x54, 0x10, 0x32, 0x98, // not documented
        0x74, 7, 0x10, 0x85, 0x80, 0x00, 0x00, 0x4E, 0x00,             // not documented
        0x98, 2, 0x3E, 0x07,                                           // not documented
    ];
}
