using System.Globalization;
using System.Text;
using Font = ChipSharp.Simulators.Devices.Font5x7Copy;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// What an OLED controller on an I2C bus shares, as tools/rp2040-sim/devices/oleds.mjs models it, for --i2c
/// &lt;bus&gt;:&lt;address&gt;=&lt;device&gt;[=&lt;file.png&gt;] (<see cref="DeviceCatalog"/>), at 0x3c or 0x3d (011110
/// and SA0): after the address a control byte, Co (bit 7: one byte, then another control byte) and D/C# (bit 6: data,
/// else commands), then the bytes (SSD1309 section 8.1.5); commands with their values; data; and the print once the
/// panel has settled (5 ms after the last write, or 50 ms after the first while writes go on, as <see cref="Lcd"/>).
/// What each prints, a line for each change:
/// <code>
/// SSD1309 0x3c on, contrast 127                 the display's state: on or off, contrast, inverse, all on
/// SSD1309 0x3c row 2: |up 5                 |   a row of text (8 pixels high, from column 0), read back from the
///                                               memory with ChipSharp's font (Font5x7Copy, ChipSharp.Components' Font5x7's table): only
///                                               rows that are text all along, with no other pixels
/// SSD1327 0x3d row 13 (grey 15): |brightest   |  the same, with the grey of its dots
/// SSD1309 0x3c command 8d is not in its command table, refused
/// </code>
/// and, with a file, the picture at the end of the run, 4 pixels a side, white (greys) on black. The models are written
/// from the datasheets by the same hand as the drivers: they show that the program and the driver work together on the
/// chip's bus, not that the datasheet was read right. Only a real panel shows that.
/// </summary>
public abstract class I2cOled : II2cDevice
{
    private const double Ms = 1e6; // nanoseconds
    private const double Settle = 5 * Ms, SettleAtMost = 50 * Ms;

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly string _label;
    private readonly string? _file;
    private readonly IReadOnlyDictionary<int, int> _values;
    private readonly HashSet<string> _said = [];
    private readonly Dictionary<int, string?> _printedRows = [];
    private readonly DeviceAlarm _settled;
    private string? _printedState;
    private double _lastWrite;
    private double? _firstWrite;
    private int? _control; // the control byte of the bytes coming; null: the next byte is one
    private Pending? _pending; // the command whose values are coming

    /// <summary>
    /// A controller named <paramref name="name"/> at <paramref name="address"/>, the values each of its commands takes
    /// after it (<paramref name="values"/>), and the file its picture goes to at the end (null: none).
    /// </summary>
    protected I2cOled(string name, int address, SimulatedChip chip, Action<string> log, string? file,
        IReadOnlyDictionary<int, int> values)
    {
        ArgumentNullException.ThrowIfNull(chip);
        Name = name;
        _label = $"{name} 0x{JsText.Hex(address)}";
        _chip = chip;
        _log = log;
        _file = file;
        _values = values;
        _settled = chip.CreateAlarm(Settled);
    }

    public string Name { get; }

    /// <summary>The panel's width in pixels.</summary>
    protected abstract int Width { get; }

    /// <summary>The panel's height in pixels.</summary>
    protected abstract int Height { get; }

    /// <summary>Whether its pixels are greys (the row's line says which).</summary>
    protected abstract bool Greys { get; }

    /// <summary>The display on (AF) or off (AE).</summary>
    protected bool On { get; set; }

    protected int Contrast { get; set; } = 0x7f;

    /// <summary>A4 the memory, A5 all on, (SSD1327: A6 all off, A7 inverse).</summary>
    protected int Mode { get; set; } = 0xa4;

    protected bool Inverse { get; set; }

    /// <summary>
    /// A transfer's start: a write is answered; a read is not (the I2C mode has none, SSD1309 section 8.1.5).
    /// </summary>
    public bool Start(bool read)
    {
        if (read)
        {
            Once("read: the I2C interface has no read, not answered");
            return false;
        }

        _control = null; // the next byte is a control byte
        return true;
    }

    public bool Write(byte value)
    {
        if (_control is not { } control)
        {
            _control = value;
            return true;
        }

        if ((control & 0x40) != 0)
        {
            Data(value);
        }
        else
        {
            Command(value);
        }

        if ((control & 0x80) != 0)
        {
            _control = null; // Co: one byte, then a control byte again
        }

        Changed();
        return true;
    }

    /// <summary>
    /// Never asked: the controller answers no read (<see cref="Start"/>). oleds.mjs's models have no read at all; a
    /// read after the refused address finds the bus let go, all ones.
    /// </summary>
    public byte Read() => 0xff;

    public void Stop()
    {
    }

    /// <summary>The run ends: what has not settled is printed, and the picture goes to its file.</summary>
    public void Finish()
    {
        if (_firstWrite is not null)
        {
            _settled.Cancel();
            _firstWrite = null;
            Print();
        }

        if (_file is not null)
        {
            Picture.WritePng(_file, Width, Height, Shown, 4);
            _log($"{_label}'s picture in {_file}");
        }
    }

    /// <summary>A command with its values (none for most).</summary>
    protected abstract void Carry(int code, IReadOnlyList<int> values);

    /// <summary>A byte of the memory, at the address, which then moves on.</summary>
    protected abstract void Data(byte value);

    /// <summary>The display's state, as its line says it.</summary>
    protected abstract string State();

    /// <summary>The level of the pixel at x, y that the text is read from (0 off).</summary>
    protected abstract int Level(int x, int y);

    /// <summary>What the panel shows at x, y, as 0xRRGGBB.</summary>
    protected abstract int Shown(int x, int y);

    /// <summary>Says a line once.</summary>
    protected void Once(string text)
    {
        if (_said.Add(text))
        {
            _log($"{_label} {text}");
        }
    }

    // A command byte, or a value of the command before it.
    private void Command(byte value)
    {
        if (_pending is { Left: > 0 } pending)
        {
            pending.Bytes.Add(value);
            if (--pending.Left == 0)
            {
                Carry(pending.Code, pending.Bytes);
            }

            return;
        }

        if (!_values.TryGetValue(value, out var count))
        {
            Once($"command {JsText.Hex(value)} is not in its command table, refused");
            return;
        }

        _pending = new Pending(value, count);
        if (count == 0)
        {
            Carry(value, []);
        }
    }

    private void Changed()
    {
        var now = _chip.Nanoseconds;
        _lastWrite = now;
        if (_firstWrite is null)
        {
            _firstWrite = now;
            _settled.Schedule(Settle);
        }
    }

    private void Settled()
    {
        var now = _chip.Nanoseconds;
        if (now - _lastWrite < Settle && now - _firstWrite < SettleAtMost)
        {
            // at least a microsecond on: the clock's times are not whole nanoseconds, and an alarm due at once would
            // come round again with no time passing
            _settled.Schedule(Math.Max(1000, _lastWrite + Settle - now));
            return;
        }

        _firstWrite = null;
        Print();
    }

    // Prints what differs from what was printed last: the state, then each row of text.
    private void Print()
    {
        var state = State();
        if (state != _printedState)
        {
            _log($"{_label} {state}");
            _printedState = state;
        }

        for (var row = 0; row < Height / 8; row++)
        {
            var text = RowText(row);
            if (text is not null && text != _printedRows.GetValueOrDefault(row))
            {
                _log(string.Create(CultureInfo.InvariantCulture, $"{_label} row {row}{text}"));
            }

            _printedRows[row] = text;
        }
    }

    // The text of a row of 8 pixels from column 0, as ": |text|", when every cell of 6 columns is a glyph of the font
    // with its blank column, in one level, and the columns after the last cell blank; null otherwise, or for a blank
    // row.
    private string? RowText(int row)
    {
        var text = new StringBuilder();
        var levels = new List<int>(); // in the order first seen, as a JavaScript Set keeps them
        var cells = Width / 6;
        Span<int> columns = stackalloc int[6];
        for (var cell = 0; cell < cells; cell++)
        {
            for (var i = 0; i < 6; i++)
            {
                var bits = 0;
                for (var dot = 0; dot < 8; dot++)
                {
                    var level = Level((cell * 6) + i, (row * 8) + dot);
                    if (level != 0)
                    {
                        bits |= 1 << dot;
                        if (!levels.Contains(level))
                        {
                            levels.Add(level);
                        }
                    }
                }

                columns[i] = bits;
            }

            var c = columns[5] == 0 ? CharOf(columns[..5]) : null;
            if (c is not { } character)
            {
                return null;
            }

            text.Append(character);
        }

        for (var x = cells * 6; x < Width; x++)
        {
            for (var dot = 0; dot < 8; dot++)
            {
                if (Level(x, (row * 8) + dot) != 0)
                {
                    return null;
                }
            }
        }

        if (text.ToString().Trim().Length == 0 || levels.Count > 1)
        {
            return null;
        }

        return Greys ? string.Create(CultureInfo.InvariantCulture, $" (grey {levels[0]}): |{text}|") : $": |{text}|";
    }

    // The char whose 5 columns are these in ChipSharp's font (Font5x7Copy; font5x7.mjs's charOf), the first from ' '
    // on; null for none (a space for 5 blank columns).
    private static char? CharOf(ReadOnlySpan<int> columns)
    {
        for (var character = Font.First; character <= Font.Last; character++)
        {
            var same = true;
            for (var i = 0; i < Font.Width && same; i++)
            {
                same = Font.Column(character, i) == columns[i];
            }

            if (same)
            {
                return character;
            }
        }

        return null;
    }

    // A command and the values it still takes, those it has taken.
    private sealed class Pending(int code, int left)
    {
        public int Code { get; } = code;

        public int Left { get; set; } = left;

        public List<int> Bytes { get; } = [];
    }
}

/// <summary>
/// Solomon Systech's SSD1309 (rev. 1.1, July 2011), a 128x64 monochrome OLED controller on I2C, --i2c 0:0x3c=ssd1309
/// [=&lt;file.png&gt;], as tools/rp2040-sim/devices/oleds.mjs models it (<see cref="I2cOled"/> has what it shares): the
/// commands of tables 9-1 to 9-5 with their values, any other refused ("patterns other than those given in the command
/// table are prohibited", note 1 of table 9-6) and said once: the SSD1306's charge pump, 8D, among them. The memory is
/// 128 columns by 8 pages; page addressing from reset, horizontal or vertical with the windows of 21 and 22 (table 9-3,
/// figures 10-1 to 10-4). It powers up with noise in its memory, off.
/// </summary>
public sealed class Ssd1309 : I2cOled
{
    // The values each command takes after it: tables 9-1 to 9-5 (D/C# 0 for all).
    private static readonly Dictionary<int, int> Values = MakeValues();

    private readonly byte[] _memory = new byte[128 * 8];
    private int _addressing = 2; // page addressing (RESET)
    private int _column;
    private int _page;
    private (int X0, int X1, int P0, int P1) _window = (0, 127, 0, 7);
    private bool _remap;     // A1: column 127 at SEG0
    private bool _comRemap;  // C8: COM scan from COM[N-1]

    public Ssd1309(int address, SimulatedChip chip, Action<string> log, string? file)
        : base("SSD1309", address, chip, log, file, Values)
    {
        for (var i = 0; i < _memory.Length; i++)
        {
            _memory[i] = (byte)((i * 97) + 13); // noise from power-up
        }
    }

    protected override int Width => 128;

    protected override int Height => 64;

    protected override bool Greys => false;

    protected override void Carry(int code, IReadOnlyList<int> values)
    {
        if (code == 0x81)
        {
            Contrast = values[0];
        }
        else if (code is 0xa4 or 0xa5)
        {
            Mode = code;
        }
        else if (code is 0xa6 or 0xa7)
        {
            Inverse = code == 0xa7;
        }
        else if (code is 0xae or 0xaf)
        {
            On = code == 0xaf;
        }
        else if (code == 0x20)
        {
            _addressing = values[0] & 3;
            if (_addressing == 3)
            {
                Once("memory addressing mode 3 is not valid");
            }
        }
        else if (code == 0x21)
        {
            _window.X0 = values[0] & 0x7f;
            _window.X1 = values[1] & 0x7f;
            _column = _window.X0;
        }
        else if (code == 0x22)
        {
            _window.P0 = values[0] & 7;
            _window.P1 = values[1] & 7;
            _page = _window.P0;
        }
        else if (code < 0x10)
        {
            _column = (_column & 0x70) | code;
        }
        else if (code < 0x20)
        {
            _column = (_column & 0x0f) | ((code & 7) << 4);
        }
        else if (code is >= 0xb0 and <= 0xb7)
        {
            _page = code & 7;
        }
        else if (code is 0xa0 or 0xa1)
        {
            _remap = code == 0xa1;
        }
        else if (code is 0xc0 or 0xc8)
        {
            _comRemap = code == 0xc8;
        }
    }

    protected override void Data(byte value)
    {
        _memory[(_page * 128) + _column] = value;
        var (x0, x1, p0, p1) = _window;
        if (_addressing == 0)
        {
            // horizontal: across the window, then the next page, and round
            _column = _column >= x1 ? x0 : _column + 1;
            if (_column == x0)
            {
                _page = _page >= p1 ? p0 : _page + 1;
            }
        }
        else if (_addressing == 1)
        {
            // vertical: down the window, then the next column
            _page = _page >= p1 ? p0 : _page + 1;
            if (_page == p0)
            {
                _column = _column >= x1 ? x0 : _column + 1;
            }
        }
        else
        {
            // page: across the page to its end, the page kept
            _column = (_column + 1) & 0x7f;
        }
    }

    protected override string State() => string.Create(CultureInfo.InvariantCulture,
        $"{(On ? "on" : "off")}, contrast {Contrast}{(Inverse ? ", inverse" : "")}{(Mode == 0xa5 ? ", all on" : "")}");

    // The level of the pixel at x, y of the memory (1 lit), as the drivers lay it out: column x, bit y % 8 of page
    // y / 8.
    protected override int Level(int x, int y) => (_memory[((y >> 3) * 128) + x] >> (y & 7)) & 1;

    // What the panel shows at x, y: the modules' panels show column x at x with A1, and row y at y with C8; the other
    // settings mirror them.
    protected override int Shown(int x, int y)
    {
        if (!On)
        {
            return 0x000000;
        }

        var lit = Mode == 0xa5 ? 1 : Level(_remap ? x : 127 - x, _comRemap ? y : 63 - y);
        return (lit ^ (Inverse ? 1 : 0)) != 0 ? 0xffffff : 0x000000;
    }

    private static Dictionary<int, int> MakeValues()
    {
        var values = new Dictionary<int, int>
        {
            [0x81] = 1, [0xa4] = 0, [0xa5] = 0, [0xa6] = 0, [0xa7] = 0, [0xae] = 0, [0xaf] = 0, [0xe3] = 0, [0xfd] = 1,
            [0x26] = 7, [0x27] = 7, [0x29] = 7, [0x2a] = 7, [0x2e] = 0, [0x2f] = 0, [0xa3] = 2, [0x2c] = 7, [0x2d] = 7,
            [0x20] = 1, [0x21] = 2, [0x22] = 2, [0xa0] = 0, [0xa1] = 0, [0xa8] = 1, [0xc0] = 0, [0xc8] = 0, [0xd3] = 1,
            [0xda] = 1, [0xdc] = 1, [0xd5] = 1, [0xd9] = 1, [0xdb] = 1,
        };
        for (var i = 0; i < 32; i++)
        {
            values[i] = 0; // 00 to 1F: the column, page addressing
        }

        for (var i = 0; i < 8; i++)
        {
            values[0xb0 + i] = 0; // B0 to B7: the page, page addressing
        }

        for (var i = 0; i < 64; i++)
        {
            values[0x40 + i] = 0; // 40 to 7F: the start line
        }

        return values;
    }
}

/// <summary>
/// Solomon Systech's SSD1327 (rev. 1.1, December 2008), a 128x128 OLED controller in 16 greys on I2C, --i2c
/// 0:0x3d=ssd1327 [=&lt;file.png&gt;], as tools/rp2040-sim/devices/oleds.mjs models it (<see cref="I2cOled"/> has what
/// it shares): the commands of table 9-1, with their values sent as commands; the memory is 128 rows of 64 bytes, two
/// pixels a byte, filled in the window of 15 (columns) and 75 (rows), across first (A0's bit 2 clear) or down. The
/// picture is drawn as the panel shows it with A0 51 (Adafruit_SSD1327's set-up, the panel its board has): the pixel at
/// x, y from byte y x 64 + x / 2, its high 4 bits for an even x; A0's column and nibble re-maps and its COM re-map are
/// followed from there (section 8.7, tables 8-6 to 8-10).
/// </summary>
public sealed class Ssd1327 : I2cOled
{
    // The values each command takes after it: table 9-1 (its values are commands too).
    private static readonly Dictionary<int, int> Values = new()
    {
        [0x15] = 2, [0x75] = 2, [0x81] = 1, [0x84] = 0, [0x85] = 0, [0x86] = 0, [0xa0] = 1, [0xa1] = 1, [0xa2] = 1,
        [0xa4] = 0, [0xa5] = 0, [0xa6] = 0, [0xa7] = 0, [0xa8] = 1, [0xab] = 1, [0xae] = 0, [0xaf] = 0, [0xb1] = 1,
        [0xb2] = 0, [0xb3] = 1, [0xb5] = 1, [0xb6] = 1, [0xb8] = 15, [0xb9] = 0, [0xbc] = 1, [0xbe] = 1, [0xd5] = 1,
        [0xe3] = 0, [0xfd] = 1, [0x26] = 7, [0x27] = 7, [0x2e] = 0, [0x2f] = 0,
    };

    private static readonly Dictionary<int, string> Modes = new()
    {
        [0xa4] = "", [0xa5] = ", all on", [0xa6] = ", all off", [0xa7] = ", inverse",
    };

    private readonly byte[] _memory = new byte[128 * 64];
    private (int X0, int X1, int Y0, int Y1) _window = (0, 63, 0, 127);
    private int _column;
    private int _row;
    private int _remap; // A0's value (RESET 0)

    public Ssd1327(int address, SimulatedChip chip, Action<string> log, string? file)
        : base("SSD1327", address, chip, log, file, Values)
    {
        for (var i = 0; i < _memory.Length; i++)
        {
            _memory[i] = (byte)((i * 131) + 7); // noise from power-up
        }
    }

    protected override int Width => 128;

    protected override int Height => 128;

    protected override bool Greys => true;

    protected override void Carry(int code, IReadOnlyList<int> values)
    {
        if (code == 0x81)
        {
            Contrast = values[0];
        }
        else if (code is >= 0xa4 and <= 0xa7)
        {
            Mode = code;
        }
        else if (code is 0xae or 0xaf)
        {
            On = code == 0xaf;
        }
        else if (code == 0x15)
        {
            _window.X0 = values[0] & 0x3f;
            _window.X1 = values[1] & 0x3f;
            _column = _window.X0;
        }
        else if (code == 0x75)
        {
            _window.Y0 = values[0] & 0x7f;
            _window.Y1 = values[1] & 0x7f;
            _row = _window.Y0;
        }
        else if (code == 0xa0)
        {
            _remap = values[0];
        }
        else if (code == 0xab && (values[0] & 1) == 0)
        {
            Once("the internal VDD regulator off (AB 00): the modules have no VDD of their own");
        }
    }

    protected override void Data(byte value)
    {
        _memory[(_row * 64) + _column] = value;
        var (x0, x1, y0, y1) = _window;
        if ((_remap & 4) == 0)
        {
            // horizontal address increment: across the window, then the next row
            _column = _column >= x1 ? x0 : _column + 1;
            if (_column == x0)
            {
                _row = _row >= y1 ? y0 : _row + 1;
            }
        }
        else
        {
            _row = _row >= y1 ? y0 : _row + 1;
            if (_row == y0)
            {
                _column = _column >= x1 ? x0 : _column + 1;
            }
        }
    }

    protected override string State() => string.Create(CultureInfo.InvariantCulture,
        $"{(On ? "on" : "off")}, contrast {Contrast}{Modes[Mode]}") +
        (_remap != 0x51 ? $", re-map {JsText.Hex(_remap)} (drawn as the panel shows 51)" : "");

    // The grey (0 to 15) of the pixel at x, y as the panel shows it, from the memory: with A0 51 the byte at y x
    // 64 + x / 2, its high 4 bits for an even x. A column re-map (bit 0) and a nibble re-map (bit 1) other than 51's
    // move the pixels across as tables 8-6 to 8-8 do, a COM re-map (bit 4) other than 51's turns the rows over.
    protected override int Level(int x, int y)
    {
        // the segment the panel's pixel x is on: x = 127 - SEG, as with 51 the high nibble of column 0 is SEG127
        var seg = 127 - x;
        var pixel = (_remap & 1) != 0 ? 127 - seg : seg; // the pixel of the memory's row, 0 = column 0's first
        var column = pixel >> 1;
        var high = ((pixel & 1) != 0) != ((_remap & 3) is 1 or 2);
        var row = (_remap & 0x10) != 0 ? y : 127 - y;
        var value = _memory[(row * 64) + column];
        return high ? value >> 4 : value & 0x0f;
    }

    protected override int Shown(int x, int y)
    {
        if (!On || Mode == 0xa6)
        {
            return 0x000000;
        }

        var grey = Mode == 0xa5 ? 15 : Mode == 0xa7 ? 15 - Level(x, y) : Level(x, y);
        return grey * 0x111111;
    }
}
