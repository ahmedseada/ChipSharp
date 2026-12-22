using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A black and white e-paper panel on an SPI bus, behind an SSD1680: the 2.13-inch (122 by 250 pixels) and the 2.9-inch
/// (128 by 296) ones. The picture stays without power; a new one takes about two seconds, with the panel flashing.
/// <see cref="Spi.Open"/> the bus, make one with its pins and panel, then <see cref="Open"/> it. Draw a whole picture with
/// <see cref="Frame"/>, black where a pixel is on, and show it:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 4_000_000, mode: 0);
/// var paper = new Ssd1680(bus: 0, cs: 17, dc: 20, reset: 21, busy: 22, Ssd1680Panel.Size122x250, rotation: 1);
/// if (paper.Open())                                  // false when BUSY never goes low: no panel
/// {
///     Span&lt;byte&gt; frame = stackalloc byte[4000];      // 250 pixels wide, 16 rows of 8: 250 x 16
///     Frame.Clear(frame);
///     Frame.Text(frame, paper.Width, 10, 20, "Hello, paper");
///     paper.Show(frame);                             // sends it, and refreshes the panel
///     paper.Sleep();
/// }
/// </code>
/// On a chip with little RAM, draw it in bands: the same drawing for every 8 rows, in a buffer of one row of bytes:
/// <code>
/// Span&lt;byte&gt; band = stackalloc byte[250];
/// for (var top = paper.FirstBand; top &lt; paper.Height; top += 8)
/// {
///     Frame.Clear(band);
///     Frame.Text(band, paper.Width, 10, 20 - top, "Hello, paper");   // what is not in the band is left out
///     paper.Write(top, band);
/// }
///
/// paper.Refresh();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Solomon Systech's datasheet has it (SSD1680, Rev 0.14, Jun 2019, "Product Preview",
/// https://cdn-learn.adafruit.com/assets/assets/000/097/631/original/SSD1680_Datasheet.pdf): chip select low, D/C low for
/// a command's byte, high for the bytes after it, most significant bit first (6.1). <see cref="Open"/> follows its figure
/// 9-1: the reset pin low 10 ms and high 10 ms, SWRESET (0x12), 10 ms, then <see cref="Init"/>'s commands. Its memory has
/// a bit for each pixel, 1 for white (0x24), written a byte of 8 columns at a time from the window's first; the panel
/// keeps showing the old picture until <see cref="Refresh"/> (0x22 with 0xF7: clock and analog on, the temperature and the
/// panel maker's waveform for it loaded from the chip, display mode 1, all off again; then 0x20). BUSY is high while the
/// chip works.
/// </para>
/// <para>
/// The panels: Waveshare's 2.13inch e-Paper V3 (Specification Rev 3.0) and Good Display's GDEY0213B74 (Rev 1.0), 122 by
/// 250; Waveshare's 2.9inch e-Paper V2 (Specification Rev 2.1), 128 by 296. Two things those documents do not say, which
/// come from the makers' own published examples instead: that bit 7 of a byte is its leftmost pixel, and that the
/// panel's columns start at the memory's first with the source outputs S8 to S167 chosen (0x21, second byte 0x80). Other
/// panels of these sizes have other chips (SSD1675, IL3820, UC8151, SSD1680 with red): look at the maker's page.
/// </para>
/// <para>
/// A panel with red on it too (its SSD1680 has a second memory) shows black and white here, with its longer refresh: the
/// red memory is taken as empty (0x21, first byte 0x40). There is no partial refresh: every new picture flashes.
/// </para>
/// <para>
/// The RAM: a whole picture is 4000 bytes for the 2.13-inch panel (3904 upright) and 4736 for the 2.9-inch one. The Pico,
/// the ESP32s, the nRF52840 and the STM32F411 and H743 have that on their stack; on the Blue Pill (20 KB of RAM, 4 KB of
/// it the stack's) keep it in a static field. The Uno, the Nano, the Pro Micro and the CH32V003 have 2 to 2.5 KB in all:
/// draw in bands there, 250 or 296 bytes each.
/// </para>
/// <para>
/// A band is as wide as the screen and 8 rows (or any number of 8 rows) high. The chip takes whole bytes, so a band must
/// start where one does: at <see cref="FirstBand"/>, then every 8 rows. That is row 0, but -6 for the 2.13-inch panel in
/// rotation 1, whose 122 rows end at a byte's end rather than start at its start: two of the first band's rows are on the
/// screen. <see cref="Write"/> refuses any other row.
/// </para>
/// <para>
/// Care, from Waveshare's specifications: refresh the panel at least once a day, put it away white, and send it to sleep
/// between pictures. SPI mode 0, at most 20 MHz (section 12). The panels take 2.2 to 3.7 V: on a 5 V board the lines
/// need a level shifter, or a module that has one.
/// </para>
/// <para>
/// A readonly struct of 7 bytes, no heap; one made with <c>default</c>, or with no BUSY pin, is no panel:
/// <see cref="Open"/> and <see cref="Refresh"/> say false. Every wait has an end, nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's commands, memory and BUSY. Not yet tried on a real panel.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/>, <see cref="Pin"/> and <see cref="Timing.DelayMilliseconds"/>: ChipSharp
/// compiles what a program calls of it with the program, and nothing of it into one that does not. <see cref="Init"/>
/// and <see cref="PixelOf"/> run on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Ssd1680
{
    /// <summary>The bytes <see cref="Init"/> writes: 5 commands, each with its count and its values.</summary>
    public const int InitLength = 18;

    // the commands (datasheet, table 7-1)
    private const byte DriverOutput = 0x01;
    private const byte DeepSleep = 0x10;
    private const byte DataEntry = 0x11;
    private const byte SoftwareReset = 0x12;
    private const byte TemperatureSensor = 0x18;
    private const byte Activate = 0x20;
    private const byte UpdateControl1 = 0x21;
    private const byte UpdateControl2 = 0x22;
    private const byte WriteBlack = 0x24;
    private const byte Border = 0x3C;
    private const byte WindowX = 0x44;
    private const byte WindowY = 0x45;
    private const byte CounterX = 0x4E;
    private const byte CounterY = 0x4F;

    private const byte WholeRefresh = 0xF7;    // 0x22's value: everything on, temperature, waveform, mode 1, everything off

    private const int ResetMilliseconds = 1_000;       // the longest wait for BUSY after a reset
    private const int RefreshMilliseconds = 30_000;    // and after a refresh: 2 to 3 s in black and white, longer with red

    private readonly byte _bus;
    private readonly byte _select;             // each pin + 1; 0 (default, or -1) is none
    private readonly byte _dc;
    private readonly byte _reset;
    private readonly byte _busy;
    private readonly Ssd1680Panel _panel;
    private readonly byte _rotation;

    /// <summary>
    /// The <paramref name="panel"/> on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip
    /// select on <paramref name="cs"/>, D/C on <paramref name="dc"/>, RES on <paramref name="reset"/> (all made outputs,
    /// high) and BUSY on <paramref name="busy"/> (made an input with the chip's pull-up, so that one not wired reads
    /// busy), turned to <paramref name="rotation"/>: 0 upright, 1 a quarter turn, 2 upside down, 3 three quarters. Sends
    /// nothing yet.
    /// </summary>
    public Ssd1680(int bus, int cs, int dc, int reset, int busy, Ssd1680Panel panel, int rotation = 0)
    {
        _bus = (byte)bus;
        _select = Stored(cs);
        _dc = Stored(dc);
        _reset = Stored(reset);
        _busy = Stored(busy);
        _panel = panel == Ssd1680Panel.Size128x296 ? panel : Ssd1680Panel.Size122x250;
        _rotation = (byte)(rotation & 3);
        High(_select);
        High(_dc);
        High(_reset);
        if (_busy != 0)
        {
            Pin.Input(_busy - 1, Pull.Up);
        }
    }

    /// <summary>The pixels across, as the rotation turns the panel: 250 for the 2.13-inch one in rotation 1.</summary>
    public int Width => (_rotation & 1) == 0 ? Sources(_panel) : Gates(_panel);

    /// <summary>The pixels down, as the rotation turns the panel.</summary>
    public int Height => (_rotation & 1) == 0 ? Gates(_panel) : Sources(_panel);

    /// <summary>
    /// The row the first band of a picture drawn in bands starts at: 0, or -6 for the 2.13-inch panel in rotation 1. Each
    /// next one starts 8 rows (or the band's height) further.
    /// </summary>
    public int FirstBand => FirstBandOf(_panel, _rotation);

    /// <summary>
    /// True while the panel works: from <see cref="Start"/> until the new picture is there. Also while it sleeps, and when
    /// BUSY is not wired.
    /// </summary>
    public bool IsBusy => _busy == 0 || Pin.Read(_busy - 1);

    /// <summary>
    /// Resets the panel, which wakes it from <see cref="Sleep"/> too, and sets it up. True when it finished; false, after
    /// a second, when BUSY stays high: no panel, or a wire missing. The picture on the panel stays, and the chip's memory
    /// has anything in it until a whole one is written.
    /// </summary>
    public bool Open()
    {
        if (_select == 0 || _dc == 0 || _busy == 0)
        {
            return false;
        }

        if (_reset != 0)
        {
            Pin.Write(_reset - 1, false);
            Timing.DelayMilliseconds(10);
            Pin.Write(_reset - 1, true);
            Timing.DelayMilliseconds(10);
        }

        if (!Wait(ResetMilliseconds))
        {
            return false;
        }

        Command(SoftwareReset);
        Timing.DelayMilliseconds(10);
        if (!Wait(ResetMilliseconds))
        {
            return false;
        }

        Span<byte> commands = stackalloc byte[InitLength];
        var length = Init(_panel, commands);
        for (var at = 0; at < length; at += 2 + commands[at + 1])
        {
            Command(commands[at], commands.Slice(at + 2, commands[at + 1]));
        }

        return true;
    }

    /// <summary>
    /// Sends <paramref name="frame"/>, a whole picture in <see cref="Frame"/>'s layout, <see cref="Width"/> bytes for each
    /// 8 rows, black where a pixel is on, and refreshes the panel with it; where it is shorter than the screen the rest is
    /// white. True when the panel finished: about 2 s, up to 30 allowed.
    /// </summary>
    public bool Show(ReadOnlySpan<byte> frame)
    {
        Send(0, frame, 0, Sources(_panel) + 7 >> 3, 0, Gates(_panel));
        return Refresh();
    }

    /// <summary>Makes the panel white: every pixel, with a refresh. True when it finished.</summary>
    public bool Clear() => Show(default);

    /// <summary>
    /// Sends a <paramref name="band"/> of a picture to the chip's memory, <see cref="Width"/> bytes for each 8 of its
    /// rows, its first row the screen's <paramref name="top"/>; rows off the screen are left out. Shows nothing:
    /// <see cref="Refresh"/> does, once every band is there. False, with nothing sent, when the band is not whole rows of
    /// bytes, or <paramref name="top"/> is not <see cref="FirstBand"/> or a multiple of 8 rows after it.
    /// </summary>
    public bool Write(int top, ReadOnlySpan<byte> band)
    {
        var rows = 0;
        for (var left = band.Length; left >= Width; left -= Width)     // no division: it is costly on the small chips
        {
            rows += 8;
        }

        var bytes = rows >> 3;
        if (bytes == 0 || bytes * Width != band.Length || ((top - FirstBand) & 7) != 0 || top < FirstBand || top >= Height)
        {
            return false;
        }

        var sources = Sources(_panel);
        var gates = Gates(_panel);
        var last = top + rows > Height ? Height : top + rows;          // past the band's last row on the screen
        switch (_rotation)
        {
            case 0:
                Send(top, band, 0, sources + 7 >> 3, top, last);
                break;
            case 1:                                                    // the rows run against the sources
                Send(top, band, sources - last >> 3, sources - top + 7 >> 3, 0, gates);
                break;
            case 2:                                                    // and against the gates
                Send(top, band, 0, sources + 7 >> 3, gates - last, gates - top);
                break;
            default:
                Send(top, band, top >> 3, last + 7 >> 3, 0, gates);
                break;
        }

        return true;
    }

    /// <summary>
    /// Shows what the chip's memory holds, and waits for it: about 2 s, with the panel flashing. True when the panel
    /// finished; false when BUSY is still high after 30 s.
    /// </summary>
    public bool Refresh()
    {
        Start();
        return Wait(RefreshMilliseconds);
    }

    /// <summary>
    /// Starts to show what the chip's memory holds and returns at once: the panel works until <see cref="IsBusy"/> is
    /// false, and takes nothing else until then.
    /// </summary>
    public void Start()
    {
        Span<byte> sequence = stackalloc byte[1];
        sequence[0] = WholeRefresh;
        Command(UpdateControl2, sequence);
        Command(Activate);
        Timing.DelayMilliseconds(1);                                   // BUSY has gone high by now
    }

    /// <summary>
    /// Sends the chip to its deepest sleep (0x10, mode 1), where it takes next to nothing and the picture stays. Only
    /// <see cref="Open"/> wakes it, through the reset pin; until then BUSY stays high.
    /// </summary>
    public void Sleep()
    {
        Span<byte> mode = stackalloc byte[1];
        mode[0] = 0x01;
        Command(DeepSleep, mode);
    }

    /// <summary>
    /// The commands that set <paramref name="panel"/> up after its reset, into <paramref name="commands"/> (at least
    /// <see cref="InitLength"/> long), each a command, the count of its values, and the values: the bytes written, or 0 for
    /// a shorter span. The panel's rows less 1 (0x01, low byte first, then 0: the rows in order from G0), the address going
    /// on to the right, then down (0x11, 3), the red memory taken as empty and the sources S8 to S167 (0x21, 0x40 0x80), the
    /// border white, by the waveform's white (0x3C, 5), the chip's own temperature sensor (0x18, 0x80). No window: each
    /// drawing sets its own. The soft start (0x0C) and the voltages stay as the chip has them after a reset, and the
    /// waveforms are the panel maker's, in the chip.
    /// </summary>
    public static int Init(Ssd1680Panel panel, Span<byte> commands)
    {
        if (commands.Length < InitLength)
        {
            return 0;
        }

        var last = Gates(panel) - 1;
        var at = 0;
        commands[at++] = DriverOutput;
        commands[at++] = 3;
        commands[at++] = (byte)last;
        commands[at++] = (byte)(last >> 8);
        commands[at++] = 0;
        commands[at++] = DataEntry;
        commands[at++] = 1;
        commands[at++] = 0x03;
        commands[at++] = UpdateControl1;
        commands[at++] = 2;
        commands[at++] = 0x40;
        commands[at++] = 0x80;
        commands[at++] = Border;
        commands[at++] = 1;
        commands[at++] = 0x05;
        commands[at++] = TemperatureSensor;
        commands[at++] = 1;
        commands[at++] = 0x80;
        return at;
    }

    /// <summary>
    /// The pixel of the screen that the panel's column <paramref name="source"/> and row <paramref name="gate"/> show, in
    /// <paramref name="rotation"/> (0 to 3): its <paramref name="x"/> and <paramref name="y"/>. A source past the panel's
    /// last (the 2.13-inch one's 122 to 127) gives a pixel off the screen.
    /// </summary>
    public static void PixelOf(int source, int gate, Ssd1680Panel panel, int rotation, out int x, out int y)
    {
        var across = (rotation & 1) == 0;
        var s = rotation is 1 or 2 ? Sources(panel) - 1 - source : source;
        var g = rotation is 2 or 3 ? Gates(panel) - 1 - gate : gate;
        x = across ? s : g;
        y = across ? g : s;
    }

    /// <summary>The row the first band of <paramref name="panel"/> starts at in <paramref name="rotation"/>: 0 or -6.</summary>
    public static int FirstBandOf(Ssd1680Panel panel, int rotation) =>
        rotation == 1 ? -(-Sources(panel) & 7) : 0;                    // the sources of the last byte that no pixel is on

    /// <summary>The panel's columns: 122 or 128.</summary>
    private static int Sources(Ssd1680Panel panel) => panel == Ssd1680Panel.Size128x296 ? 128 : 122;

    /// <summary>The panel's rows: 250 or 296.</summary>
    private static int Gates(Ssd1680Panel panel) => panel == Ssd1680Panel.Size128x296 ? 296 : 250;

    /// <summary>
    /// Writes the memory's bytes <paramref name="x0"/> up to <paramref name="x1"/> of the rows <paramref name="y0"/> up to
    /// <paramref name="y1"/> (both ends left out) from <paramref name="picture"/>, whose first row is the screen's
    /// <paramref name="top"/>: each byte is 8 pixels of a row of the panel, which is a column of the screen when it lies on
    /// its side.
    /// </summary>
    private void Send(int top, ReadOnlySpan<byte> picture, int x0, int x1, int y0, int y1)
    {
        if (_select == 0 || _dc == 0)
        {
            return;
        }

        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = (byte)x0;
        bytes[1] = (byte)(x1 - 1);
        Command(WindowX, bytes[..2]);
        Command(CounterX, bytes[..1]);
        bytes[0] = (byte)y0;
        bytes[1] = (byte)(y0 >> 8);
        bytes[2] = (byte)(y1 - 1);
        bytes[3] = (byte)((y1 - 1) >> 8);
        Command(WindowY, bytes);
        Command(CounterY, bytes[..2]);
        Command(WriteBlack);

        var width = Width;
        Pin.Write(_select - 1, false);
        for (var gate = y0; gate < y1; gate++)
        {
            for (var column = x0; column < x1; column++)
            {
                PixelOf(column << 3, gate, _panel, _rotation, out var x, out var y);
                var black = _rotation switch
                {
                    0 => Across(picture, width, x, y - top, 1),
                    1 => Down(picture, width, x, y - top - 7),         // upwards from y: the last is the first
                    2 => Across(picture, width, x, y - top, -1),
                    _ => Reversed(Down(picture, width, x, y - top)),
                };
                Spi.WriteByte(_bus, (byte)~black);
            }
        }

        Pin.Write(_select - 1, true);
    }

    /// <summary>
    /// The 8 pixels of <paramref name="picture"/> from <paramref name="x"/>, <paramref name="y"/> on to the right
    /// (<paramref name="step"/> 1) or to the left (-1), the first in bit 7; off for those outside it.
    /// </summary>
    private static int Across(ReadOnlySpan<byte> picture, int width, int x, int y, int step)
    {
        var at = (y >> 3) * width + x;
        var bit = 1 << (y & 7);
        var dots = 0;
        for (var i = 0; i < 8; i++)
        {
            dots <<= 1;
            if ((uint)x < (uint)width && (uint)at < (uint)picture.Length && (picture[at] & bit) != 0)
            {
                dots |= 1;
            }

            x += step;
            at += step;
        }

        return dots;
    }

    /// <summary>
    /// The 8 pixels of <paramref name="picture"/> from <paramref name="x"/>, <paramref name="y"/> down, the first in bit 0:
    /// what is left of one of its bytes and the start of the one under it; off for those outside it.
    /// </summary>
    private static int Down(ReadOnlySpan<byte> picture, int width, int x, int y)
    {
        var at = (y >> 3) * width + x;                                 // below 0 for a row above the picture
        var dots = (uint)at < (uint)picture.Length ? picture[at] : 0;
        var shift = y & 7;
        if (shift != 0)
        {
            at += width;
            dots |= (uint)at < (uint)picture.Length ? picture[at] << 8 : 0;
            dots >>= shift;
        }

        return dots;
    }

    /// <summary>The 8 bits the other way round.</summary>
    private static int Reversed(int bits)
    {
        bits = (bits & 0xF0) >> 4 | (bits & 0x0F) << 4;
        bits = (bits & 0xCC) >> 2 | (bits & 0x33) << 2;
        return (bits & 0xAA) >> 1 | (bits & 0x55) << 1;
    }

    /// <summary>Until BUSY is low, <paramref name="milliseconds"/> at most: false when it never was.</summary>
    private bool Wait(int milliseconds)
    {
        while (IsBusy)
        {
            if (milliseconds-- == 0)
            {
                return false;
            }

            Timing.DelayMilliseconds(1);
        }

        return true;
    }

    private void Command(byte command) => Command(command, default);

    /// <summary>One command and its values, chip select low around them: D/C low for the command, high from then on.</summary>
    private void Command(byte command, ReadOnlySpan<byte> values)
    {
        if (_select == 0 || _dc == 0)
        {
            return;
        }

        Pin.Write(_dc - 1, false);
        Pin.Write(_select - 1, false);
        Spi.WriteByte(_bus, command);
        Pin.Write(_dc - 1, true);
        if (values.Length > 0)
        {
            Spi.Write(_bus, values);
        }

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
}

/// <summary>The panels an <see cref="Ssd1680"/> drives, by their pixels upright.</summary>
public enum Ssd1680Panel : byte
{
    /// <summary>2.13-inch: 122 by 250 pixels (Waveshare's 2.13inch e-Paper V3, Good Display's GDEY0213B74).</summary>
    Size122x250,

    /// <summary>2.9-inch: 128 by 296 pixels (Waveshare's 2.9inch e-Paper V2).</summary>
    Size128x296,
}
