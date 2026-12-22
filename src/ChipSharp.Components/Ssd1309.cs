using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A monochrome OLED of 128 by 64 pixels behind an SSD1309, on an I2C bus: the 2.42-inch and 1.54-inch modules (strapped
/// for I2C), at address 60 (61 with its SA0 pin high). The SSD1309 is the SSD1306's sibling for panels with a supply of
/// their own: the same memory, addressing and commands, without the charge pump. So it draws as <see cref="Ssd1306"/>
/// does, with the same text, pictures and <see cref="Frame"/>; only its set-up differs. <see cref="I2c.Open"/> the bus,
/// make one, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var oled = new Ssd1309(bus: 0, reset: 6);          // SA0 low (Ssd1306Address.Sa0Low); RES on GPIO 6 (-1: not wired)
/// if (oled.Open())                                   // false when nothing answers
/// {
///     oled.Line(0, "Hello, SSD1309");
///     oled.Write(0, 2, 42);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The set-up, from Solomon Systech's SSD1309 datasheet (rev. 1.1, July 2011): each I2C write is the address, the
/// control byte (0 for commands, 64 for data), then the bytes (section 8.1.5); the address is 0111100 or 0111101 by SA0
/// (the D/C# pin), as the SSD1306's. <see cref="Init"/> is the control byte, then: AE display off; D5 70 the clock (its
/// reset value, table 9-5, rev. 1.1's correction); A8 3F 64 rows; D3 00 no offset; 40 start line 0; 20 00 horizontal
/// addressing (table 9-3), which the SSD1306's drawing uses; A1 column 127 at the left and C8 the rows from the bottom,
/// as on the SSD1306's modules, so the picture is the right way up; DA 12 the alternative COM pins; 81 7F the contrast
/// (its reset value); D9 22 the pre-charge and DB 34 VCOMH (their reset values); A4 show the memory; A6 not inverted; 2E
/// no scrolling. Unlike the SSD1306's set-up there is no 8D (the charge pump): the SSD1309's table has no such command,
/// and "patterns other than those given in the command table are prohibited" (table 9-6, note 1); the modules make
/// the panel's VCC themselves. <see cref="Open"/> sends it in one write, clears the memory (it powers up with noise),
/// then turns the panel on (AF, section 8.8: the rows and columns on 100 ms after it).
/// </para>
/// <para>
/// RES: the datasheet asks for RES# low for at least 3 us after VDD is up (section 8.8, the power-on sequence), and the
/// modules bring it out with no reset circuit of their own, so <see cref="Open"/> pulses it, when the module is made
/// with its pin, low for 1 ms, then waits 1 ms. A module whose RES is wired to the board's reset needs none.
/// </para>
/// <para>
/// Drawing is <see cref="Ssd1306"/>'s (a struct of it is inside): text from flash with no buffer (21 chars on each of 8
/// rows, <see cref="Font5x7"/>), a whole picture from a buffer of the program's (1024 bytes, <see cref="Frame"/>'s page
/// layout) with <see cref="Show"/>, the contrast, inverse and on and off. Nothing allocates, nothing waits but the bus
/// (and <see cref="Open"/>'s reset pulse), and nothing stops the program: a missing panel makes <see cref="Open"/> say
/// false, and the others send to nobody. A readonly struct of 7 bytes (an <see cref="Ssd1306"/>, the bus, the address and
/// the RES pin); <c>default</c> is no panel, which does nothing.
/// </para>
/// <para>
/// The modules take 3.3 V to 5 V (a regulator for the logic and a boost converter for the panel on the board); a module
/// sold for SPI is moved to I2C by resistors on its back, as its seller's page shows, and its CS then goes to GND.
/// </para>
/// <para>
/// How far it is proven: <see cref="Init"/> runs on .NET too; the whole driver runs on the simulated Pico with a model of
/// the chip written from the datasheet (tools/rp2040-sim/devices/oleds.mjs: <c>--i2c 0:0x3c=ssd1309=screen.png</c>),
/// which refuses commands outside the SSD1309's table and draws what the panel shows into a PNG file. It has not been
/// tried with a real panel.
/// </para>
/// </remarks>
public readonly struct Ssd1309
{
    /// <summary>The columns of pixels: 128.</summary>
    public const int Width = Ssd1306.Width;

    /// <summary>The rows of pixels: 64.</summary>
    public const int Height = 64;

    /// <summary>The chars in a row of text: 21 (6 pixels each).</summary>
    public const int Columns = Ssd1306.Columns;

    /// <summary>The rows of text, the pages: 8.</summary>
    public const int Rows = 8;

    /// <summary>The bytes of <see cref="Init"/>: the control byte and 23 commands and values.</summary>
    public const int InitLength = 24;

    private const byte DisplayOn = 0xAF;

    private readonly Ssd1306 _panel;
    private readonly byte _bus;
    private readonly byte _address;
    private readonly byte _reset;              // the RES pin + 1; 0: not wired

    /// <summary>
    /// The panel at <paramref name="address"/> on <paramref name="bus"/> (which <see cref="I2c.Open"/> sets up), its RES
    /// pin on <paramref name="reset"/> (-1 when it is not wired). Sends nothing yet.
    /// </summary>
    public Ssd1309(int bus, int address = (int)Ssd1306Address.Sa0Low, int reset = -1)
    {
        _panel = new Ssd1306(bus, address);
        _bus = (byte)bus;
        _address = (byte)address;
        _reset = (uint)reset < 255 ? (byte)(reset + 1) : (byte)0;
    }

    /// <summary>
    /// The panel on <paramref name="bus"/> whose SA0 pin is wired as <paramref name="address"/> says (the SSD1306's
    /// rule, which the SSD1309 has too): <c>new Ssd1309(bus: 0, Ssd1306Address.Sa0High)</c>. Sends nothing yet.
    /// </summary>
    public Ssd1309(int bus, Ssd1306Address address, int reset = -1)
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
            Timing.DelayMilliseconds(1);       // RES# low: at least 3 us (section 8.8)
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(1);
        }

        Span<byte> commands = stackalloc byte[InitLength];
        Init(commands);
        if (!I2c.Write(_bus, _address, commands))
        {
            return false;
        }

        return _panel.Show(default) && Command(DisplayOn);
    }

    /// <summary>Clears the panel: every pixel off.</summary>
    public void Clear() => _panel.Clear();

    /// <summary>The brightness, 0 to 255 (127 after <see cref="Open"/>, the SSD1309's reset value); clamped.</summary>
    public void Contrast(int value) => _panel.Contrast(value);

    /// <summary>Shows every pixel the other way round (true), or as it is.</summary>
    public void Invert(bool on) => _panel.Invert(on);

    /// <summary>Turns the panel on or off (it keeps what it shows).</summary>
    public void On(bool on) => _panel.On(on);

    /// <summary>Writes <paramref name="text"/> from <paramref name="column"/> (0 to 20) on, in <paramref name="row"/> (0 to 7), as <see cref="Ssd1306.Write(int, int, string)"/> does.</summary>
    public void Write(int column, int row, string text) => _panel.Write(column, row, text);

    /// <summary>Writes the chars of <paramref name="text"/> from <paramref name="column"/> on, in <paramref name="row"/>.</summary>
    public void Write(int column, int row, ReadOnlySpan<char> text) => _panel.Write(column, row, text);

    /// <summary>Writes <paramref name="number"/> in decimal from <paramref name="column"/> on, in <paramref name="row"/>, with no string made.</summary>
    public void Write(int column, int row, int number) => _panel.Write(column, row, number);

    /// <summary>Writes <paramref name="text"/> as the whole of <paramref name="row"/>, then blank to its end (a status line).</summary>
    public void Line(int row, string text) => _panel.Line(row, text);

    /// <summary>Writes the chars of <paramref name="text"/> as the whole of <paramref name="row"/>, then blank to its end.</summary>
    public void Line(int row, ReadOnlySpan<char> text) => _panel.Line(row, text);

    /// <summary>
    /// Shows <paramref name="frame"/>, a picture of 128 bytes a page (<see cref="Frame"/>'s layout), over the whole
    /// panel; where it is shorter the rest is cleared. True when the panel took every byte.
    /// </summary>
    public bool Show(ReadOnlySpan<byte> frame) => _panel.Show(frame);

    /// <summary>
    /// The write that sets the panel up, into <paramref name="commands"/> (at least <see cref="InitLength"/> long): its
    /// length, <see cref="InitLength"/>, or 0 for a shorter span. The control byte 0x00, then AE, D5 70, A8 3F, D3 00,
    /// 40, 20 00, A1, C8, DA 12, 81 7F, D9 22, DB 34, A4, A6, 2E (the remarks above say each).
    /// </summary>
    public static int Init(Span<byte> commands)
    {
        if (commands.Length < InitLength)
        {
            return 0;
        }

        var setup = Setup;
        for (var i = 0; i < InitLength; i++)
        {
            commands[i] = setup[i];
        }

        return InitLength;
    }

    /// <summary>The write of <see cref="Init"/>, in flash: SSD1309 datasheet rev. 1.1, tables 9-1 to 9-5.</summary>
    private static ReadOnlySpan<byte> Setup =>
    [
        Ssd1306.Commands, 0xAE, 0xD5, 0x70, 0xA8, 0x3F, 0xD3, 0x00, 0x40, 0x20, 0x00, 0xA1, 0xC8, 0xDA, 0x12, 0x81, 0x7F,
        0xD9, 0x22, 0xDB, 0x34, 0xA4, 0xA6, 0x2E,
    ];

    /// <summary>One command with no value; true when the panel took it.</summary>
    private bool Command(byte command)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = Ssd1306.Commands;
        bytes[1] = command;
        return I2c.Write(_bus, _address, bytes);
    }
}
