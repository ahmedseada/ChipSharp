namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A colour TFT of 320x480 pixels behind an ILI9488 or an ST7796S on an SPI bus, its chip select, D/C and maybe its reset on
/// pins of the program's: --spi 0=ili9488@PB2,PB1,PB0=screen.png, --spi 0=st7796@PB2,PB1,PB0=screen.png
/// (<see cref="SpiParts"/>), as the datasheets describe them ("ILI9488", ILI Technology Corp., V100; "ST7796S", Sitronix,
/// V1.0, 2014/11) and tools/rp2040-sim/devices/large-tft.mjs models them:
/// <list type="bullet">
/// <item>a byte with D/C low is a command, those with D/C high after it are its values</item>
/// <item>CASET (0x2A) and RASET (0x2B) set a window, each end 16 bits, RAMWR (0x2C) fills it, to the right, then down; the
/// ILI9488 ignores pixels past its end (5.2.24), the ST7796S begins again</item>
/// <item>COLMOD (0x3A): the ILI9488 takes three bytes a pixel over SPI, the top 6 bits of each (4.7.2.2); two bytes are said
/// and lost. The ST7796S takes two or three (8.4.2.3)</item>
/// <item>MADCTL (0x36): MV swaps the program's x and y, MX and MY turn the memory's columns and rows round, BGR says that
/// the panel's blue comes first</item>
/// <item>INVON (0x21) shows each colour inverted; SLPOUT and DISPON, without which nothing is shown</item>
/// <item>times: 5 ms after a reset, SWRESET or SLPOUT nothing is taken, and SLPOUT not before 120 ms after a reset; what
/// comes too early is said and lost</item>
/// <item>the ST7796S's registers of command table 2 are open only between CSCON's (0xF0) C3, 96 and 3C, 69 (9.3.23)</item>
/// <item>SPI mode 0 (or 3); a write's clock 50 ns (ILI9488 17.4.3) or 66 ns (ST7796S 7.4.3) at least</item>
/// </list>
/// How the glass is wired is the modules', by their makers' example programs: blue first, and MADCTL 0x48 for an upright
/// picture; st7796-ips and ili9488-ips are the same with a panel that shows each colour the other way round;
/// st7796-mirrored is one with the columns the other way round too. The picture goes to the file at the end, turned as the
/// program turned it. Its lines:
/// <code>
/// SPI0 ST7796 set up: MADCTL 48, 16 bits a pixel, not inverted
/// SPI0 ST7796 on
/// SPI0 ST7796 153600 pixels in 1 windows                 (at the end)
/// </code>
/// The smaller TFTs behind an ILI9341, an ST7789 or an ST7735 are the same model with other data ("ILI9341", ILI Technology
/// Corp., V1.11; "ST7789VW", Sitronix, V1.0, 2017/09; "ST7735S", Sitronix, V1.1, 2011/11): --spi 0=ili9341@PB2,PB1,PB0=screen.png,
/// and by their 3-wire interface, with no D/C pin, --spi 0=ili9341-3wire@PB2,PB0=screen.png (<see cref="ThreeWire"/>). They
/// take two or three bytes a pixel, and begin a full window again (the ILI9341's, ST7789VW's and ST7735S's tables of the
/// address counter). Their glass is smaller than the chip's memory on some modules, and lies in it as <see cref="Panels"/>
/// says: by Adafruit's drivers (Adafruit_ILI9341, Adafruit-ST7735-Library: the offsets, the colours' order and the
/// inversion of each), not by a datasheet. The picture is the glass's own pixels. Of the ILI9341's registers EF is in no
/// section of the datasheet, so it is said.
/// </summary>
public sealed class LargeTft : ISpiDevice
{
    private const int Ramwr = 0x2C;
    private const double SettleNs = 5e6, AwakeResetNs = 120e6;

    // how many values each command takes, the least and the most ([n]: just that)
    private static readonly Dictionary<int, int[]> Common = new()
    {
        [0x00] = [0], [0x01] = [0], [0x10] = [0], [0x11] = [0], [0x13] = [0], [0x20] = [0], [0x21] = [0], [0x28] = [0], [0x29] = [0],
        [0x2A] = [4], [0x2B] = [4], [0x36] = [1], [0x38] = [0], [0x39] = [0], [0x3A] = [1],
    };

    private static readonly Dictionary<string, Model> Chips = new(StringComparer.Ordinal)
    {
        ["ILI9488"] = new((320, 480), 50, new() { [6] = 3 }, false, null, With(new()
        {
            [0xB0] = [1], [0xB1] = [1, 2], [0xB4] = [1], [0xB5] = [4], [0xB6] = [3], [0xB7] = [1], [0xC0] = [2], [0xC1] = [1], [0xC2] = [1],
            [0xC5] = [3, 4], [0xE0] = [15], [0xE1] = [15], [0xE9] = [1], [0xF7] = [4],
        })),
        ["ST7796"] = new((320, 480), 66, new() { [5] = 2, [6] = 3 }, true, [0xB0, 0xB1, 0xB4, 0xB5, 0xB6, 0xB7, 0xC0, 0xC1, 0xC2, 0xC5, 0xE0, 0xE1, 0xE8],
            With(new()
            {
                [0xB0] = [1], [0xB1] = [2], [0xB4] = [1], [0xB5] = [4], [0xB6] = [3], [0xB7] = [1], [0xC0] = [2], [0xC1] = [1], [0xC2] = [1],
                [0xC5] = [1], [0xE0] = [14], [0xE1] = [14], [0xE8] = [8], [0xF0] = [1],
            })),
        ["ILI9341"] = new((240, 320), 100, new() { [5] = 2, [6] = 3 }, true, null, With(new() // 18.3.3, 18.3.4; 8.3 and 8.4
        {
            [0x26] = [1], [0x37] = [2], [0xB1] = [2], [0xB6] = [3, 4], [0xC0] = [1], [0xC1] = [1], [0xC5] = [2], [0xC7] = [1], [0xCB] = [5],
            [0xCF] = [3], [0xE0] = [15], [0xE1] = [15], [0xE8] = [3], [0xEA] = [2], [0xED] = [4], [0xF2] = [1], [0xF7] = [1],
        })),
        ["ST7789"] = new((240, 320), 16, new() { [5] = 2, [6] = 3 }, true, null, With(new())), // 7.4.2, 7.4.3
        ["ST7735"] = new((132, 162), 66, new() { [5] = 2, [6] = 3 }, true, null, With(new() // 8.3, 8.4; 10.2
        {
            [0xB1] = [3], [0xB2] = [3], [0xB3] = [6], [0xB4] = [1], [0xC0] = [3], [0xC1] = [1], [0xC2] = [2], [0xC3] = [2], [0xC4] = [2],
            [0xC5] = [1], [0xE0] = [16], [0xE1] = [16],
        })),
    };

    /// <summary>
    /// The panels of the smaller chips, by option name (large-tft.mjs's PANELS): the chip, and its glass (see
    /// <see cref="TftGlass"/>).
    /// </summary>
    internal static IReadOnlyList<(string Name, string Chip, TftGlass Glass)> Panels { get; } =
    [
        ("ili9341", "ILI9341", new()),
        ("st7789", "ST7789", new(Inverted: true, RedFirst: true, Turned: true)),
        ("st7789-square", "ST7789", new(Inverted: true, RedFirst: true, Turned: true, At: (0, 0, 240, 240))),
        ("st7789-small", "ST7789", new(Inverted: true, RedFirst: true, Turned: true, At: (52, 40, 135, 240))),
        ("st7735", "ST7735", new(Turned: true, Size: (128, 160))),
        ("st7735-black", "ST7735", new(RedFirst: true, Turned: true, Size: (128, 160))),
        ("st7735-green", "ST7735", new(Turned: true, At: (2, 1, 128, 160))),
        ("st7735-square", "ST7735", new(Turned: true, Size: (132, 132), At: (2, 1, 128, 128))),
        ("st7735-mini", "ST7735", new(RedFirst: true, Turned: true, Size: (128, 160), At: (24, 0, 80, 160))),
        ("st7735-mini-plugin", "ST7735", new(Inverted: true, Turned: true, At: (26, 1, 80, 160))),
    ];

    private readonly string _name;
    private readonly Model _model;
    private readonly int _columns; // the memory's
    private readonly int _rows;
    private readonly TftGlass _glass;
    private readonly (int Left, int Top, int Columns, int Rows) _at; // the glass's place in the memory
    private readonly Func<bool> _dc;
    private readonly string? _file;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _line;
    private readonly uint[] _memory;
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private readonly List<int> _values = [];
    private readonly List<int> _bytes = [];
    private readonly int[] _window = new int[4];
    private int _pixels;
    private int _windows;
    private double _deaf; // takes nothing until then
    private double _asleep; // takes no SLPOUT until then
    private bool _wasHigh;
    private int? _command;
    private int _access;
    private int _format;
    private bool _inverted;
    private bool _awake;
    private bool _on;
    private int _flips;
    private int _unlocked;
    private int _x;
    private int _y;
    private bool _full;

    /// <summary>
    /// The panel behind chip <paramref name="name"/> (ILI9488, ST7796, ILI9341, ST7789 or ST7735) with its
    /// <paramref name="glass"/>; <paramref name="dc"/> tells whether D/C is high (a pin of the chip's, or the first bit of a
    /// 3-wire frame), maybe its reset on a pin of the chip's, and the file for its picture.
    /// </summary>
    public LargeTft(string name, TftGlass glass, Func<bool> dc, (GpioPort Port, int Bit)? reset, string? file, SimulatedChip chip,
        Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(glass);
        ArgumentNullException.ThrowIfNull(dc);
        ArgumentNullException.ThrowIfNull(chip);
        _name = name;
        _model = Chips[name];
        (_columns, _rows) = glass.Size ?? _model.Size;
        _glass = glass;
        _at = glass.At ?? (0, 0, _columns, _rows);
        _dc = dc;
        _file = file;
        _chip = chip;
        _line = report;
        _memory = new uint[_columns * _rows];
        for (var i = 0; i < _memory.Length; i++)
        {
            _memory[i] = (uint)(((long)i * 2654435) & 0xFCFCFC);
        }

        Registers();
        if (reset is { } pin)
        {
            DeviceCatalog.WatchLatch(chip, pin, () =>
            {
                // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
                if (_wasHigh)
                {
                    Report("reset");
                    Restart();
                }

                _wasHigh = true;
            });
        }
    }

    public string Name => _name;

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 1e9 / _model.Fastest)
        {
            Once($"clock {hertz} Hz, above the {JsText.Fixed(1000.0 / _model.Fastest, 1)} MHz of its datasheet");
        }

        var command = !_dc();
        if (_chip.Nanoseconds < _deaf)
        {
            Once($"sent {JsText.Hex(value)} within 5 ms of a reset or SLPOUT: lost");
            _command = null;
            return null;
        }

        if (command)
        {
            End();
            _command = value;
            _values.Clear();
            if (value == Ramwr)
            {
                _x = _window[0];
                _y = _window[2];
                _full = false;
                _bytes.Clear();
                _windows++;
            }
            else if (_model.Values.TryGetValue(value, out var takes) && takes[^1] == 0)
            {
                Run();
            }
        }
        else if (_command == Ramwr)
        {
            WritePixel(value);
        }
        else if (_command is { } current)
        {
            _values.Add(value);
            if (_model.Values.TryGetValue(current, out var takes) && _values.Count == takes[0])
            {
                Run();
            }
        }

        return null;
    }

    public void Finish()
    {
        Report($"{_pixels} pixels in {_windows} windows");
        if (_file is not null)
        {
            var swapped = (_access & 0x20) != 0;
            var turned = ((_access & 0x80) != 0) != (((_flips & 0x40) != 0) != _glass.Turned);
            var (_, _, columns, rows) = _at;
            var (width, height) = swapped ? (rows, columns) : (columns, rows);
            Picture.WritePng(_file, width, height, (x, y) =>
            {
                var (across, down) = turned ? (width - 1 - x, height - 1 - y) : (x, y);
                return swapped ? Shows(columns - 1 - down, across) : Shows(across, down);
            });
            _line($"{_name}'s picture in {_file}");
        }
    }

    private static Dictionary<int, int[]> With(Dictionary<int, int[]> own)
    {
        var all = new Dictionary<int, int[]>(Common);
        foreach (var (command, takes) in own)
        {
            all[command] = takes;
        }

        return all;
    }

    private void Report(string text) => _line($"{_name} {text}");

    private void Registers()
    {
        _command = null;
        _values.Clear();
        _access = 0;
        _format = 0x66;
        _inverted = false;
        _awake = false;
        _on = false;
        _flips = 0x02;
        _unlocked = 0;
        _window[0] = 0;
        _window[1] = _columns - 1;
        _window[2] = 0;
        _window[3] = _rows - 1;
        _x = 0;
        _y = 0;
        _full = false;
        _bytes.Clear();
    }

    // A reset of either kind: whether the panel was awake is not looked at, as a program without its history cannot know.
    private void Restart()
    {
        Registers();
        _deaf = _chip.Nanoseconds + SettleNs;
        _asleep = _chip.Nanoseconds + AwakeResetNs;
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            Report(text);
        }
    }

    // The end of a command: one that is not in the datasheet, or with too few or too many values.
    private void End()
    {
        if (_command is not { } command || command == Ramwr)
        {
            return;
        }

        if (!_model.Values.TryGetValue(command, out var takes))
        {
            Once($"command {JsText.Hex(command)}, which this model does not know");
        }
        else if (_values.Count < takes[0] || _values.Count > takes[^1])
        {
            Once($"command {JsText.Hex(command)} with {_values.Count} values, not {string.Join(" to ", takes)}");
        }
    }

    private void Run()
    {
        var command = _command!.Value;
        var v = _values;
        if (_model.Locked is { } locked && locked.Contains(command) && _unlocked != 2)
        {
            Once($"register {JsText.Hex(command)} without command table 2 open (f0: c3, 96): lost");
            return;
        }

        switch (command)
        {
            case 0x01:
                Restart();
                break;
            case 0x10:
                _awake = false;
                break;
            case 0x11:
                if (_chip.Nanoseconds < _asleep)
                {
                    Once("SLPOUT within 120 ms of a reset: lost");
                    break;
                }

                _awake = true;
                _deaf = _chip.Nanoseconds + SettleNs;
                break;
            case 0x20 or 0x21:
                _inverted = command == 0x21;
                break;
            case 0x28 or 0x29:
                _on = command == 0x29;
                if (_on)
                {
                    var bits = (_format & 7) switch { 1 => "3", 5 => "16", 6 => "18", 7 => "24", _ => "?" };
                    Report($"set up: MADCTL {JsText.Hex(_access)}, {bits} bits a pixel, {(_inverted ? "inverted" : "not inverted")}");
                }

                Report($"{(_on ? "on" : "off")}{(_on && !_awake ? ", but asleep" : "")}");
                break;
            case 0x2A or 0x2B:
            {
                var (from, to) = ((v[0] << 8) | v[1], (v[2] << 8) | v[3]);
                var most = (command == 0x2A) == ((_access & 0x20) == 0) ? _columns - 1 : _rows - 1;
                if (from > to || to > most)
                {
                    Once($"{(command == 0x2A ? "columns" : "rows")} {from} to {to}, where the last one is {most}");
                }

                var at = command == 0x2A ? 0 : 2;
                _window[at] = from;
                _window[at + 1] = to;
                break;
            }

            case 0x36:
                _access = v[0];
                break;
            case 0x3A:
                _format = v[0];
                break;
            case 0xB6:
                _flips = v[1];
                break;
            case 0xF0:
                _unlocked = v[0] == 0xC3 ? 1 : v[0] == 0x96 && _unlocked == 1 ? 2 : 0;
                break;
        }
    }

    private void WritePixel(int value)
    {
        if (!_model.Bits.TryGetValue(_format & 7, out var size))
        {
            Once($"pixels with COLMOD {JsText.Hex(_format)}, which it does not take over SPI: lost");
            return;
        }

        _bytes.Add(value);
        if (_bytes.Count < size)
        {
            return;
        }

        // to 6 bits a colour: 5 bits get their top one again (the entry mode's other ways differ in that bit alone)
        var (a, b, c) = (_bytes[0], _bytes[1], size == 3 ? _bytes[2] : 0);
        _bytes.Clear();
        var (red, green, blue) = size == 3 ? (a >> 2, b >> 2, c >> 2)
            : (((a >> 3) << 1) | (a >> 7), ((a & 7) << 3) | (b >> 5), ((b & 31) << 1) | ((b >> 4) & 1));
        var (x0, x1, y0, y1) = (_window[0], _window[1], _window[2], _window[3]);
        if (_full)
        {
            Once("pixels past the end of their window");
            return;
        }

        var swapped = (_access & 0x20) != 0;
        var (column, row) = swapped ? (_y, _x) : (_x, _y);
        if (column < _columns && row < _rows)
        {
            column = (_access & 0x40) != 0 ? _columns - 1 - column : column;
            row = (_access & 0x80) != 0 ? _rows - 1 - row : row;
            _memory[(row * _columns) + column] = (uint)((red << 18) | (green << 10) | (blue << 2));
            _pixels++;
        }

        if (_x == x1)
        {
            _x = x0;
            if (_y == y1)
            {
                _y = y0;
                _full = !_model.Wraps;
            }
            else
            {
                _y++;
            }
        }
        else
        {
            _x++;
        }
    }

    // What the glass shows at x, y from its top left when it stands upright (0xRRGGBB): the chip's sources and gates run as
    // SS and GS (B6) say, the glass's columns from the right unless it is mirrored, its rows from the bottom if it is turned,
    // and its colours in the order MADCTL's BGR says, the other way round if its red comes first.
    private int Shows(int x, int y)
    {
        if (!_on || !_awake)
        {
            return 0;
        }

        var (left, top, columns, rows) = _at;
        var column = left + (((_flips & 0x20) != 0) == _glass.Mirrored ? columns - 1 - x : x);
        var row = top + (((_flips & 0x40) != 0) != _glass.Turned ? rows - 1 - y : y);
        var color = (int)_memory[(row * _columns) + column];
        color = _inverted == _glass.Inverted ? color : color ^ 0xFCFCFC;
        static int Wide(int bits) => (bits & 0xFC) | ((bits & 0xFC) >> 6);
        var (red, green, blue) = (Wide(color >> 16), Wide(color >> 8), Wide(color));
        return ((_access & 0x08) != 0) != _glass.RedFirst ? (red << 16) | (green << 8) | blue : (blue << 16) | (green << 8) | red;
    }

    /// <summary>A chip: its memory's columns and rows, its fastest clock's period in ns, the bytes a pixel by COLMOD's low bits, whether a full window begins again, the registers locked behind CSCON, the values each command takes.</summary>
    private sealed record Model((int Columns, int Rows) Size, int Fastest, Dictionary<int, int> Bits, bool Wraps, int[]? Locked,
        Dictionary<int, int[]> Values);
}

/// <summary>
/// How a TFT's glass is wired to its chip (large-tft.mjs's glass): <paramref name="Inverted"/>, a panel that shows each
/// colour the other way round (an IPS panel); <paramref name="Mirrored"/>, one whose columns run the other way;
/// <paramref name="RedFirst"/>, one whose red comes first (MADCTL's BGR 0 is right); <paramref name="Turned"/>, one whose
/// first row is the memory's last; <paramref name="Size"/>, the memory's columns and rows where the glass's GM pins choose
/// them (ST7735S 6.3, 9.9), else the chip's; <paramref name="At"/>, where in the memory the glass's columns and rows begin
/// and how many there are (all of the memory when not said).
/// </summary>
public sealed record TftGlass(bool Inverted = false, bool Mirrored = false, bool RedFirst = false, bool Turned = false,
    (int Columns, int Rows)? Size = null, (int Left, int Top, int Columns, int Rows)? At = null);
