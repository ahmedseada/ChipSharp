namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A round 240x240 colour TFT behind a GC9A01 on an SPI bus, its chip select, D/C and maybe its reset on pins of the
/// program's: --spi 0=gc9a01@PB2,PB1,PB0=dial.png (<see cref="SpiParts"/>), as the datasheet ("GC9A01 DataSheet", Rev. 1.0
/// Preliminary) describes the commands it has and tools/rp2040-sim/devices/gc9a01.mjs models them:
/// <list type="bullet">
/// <item>a byte with D/C low is a command, those with D/C high after it are its values</item>
/// <item>CASET (0x2A) and RASET (0x2B) set a window, RAMWR (0x2C) fills it, to the right, then down, over again at its
/// end; COLMOD (0x3A) 0x55 is 16 bits a pixel, the high byte first, the only one modelled</item>
/// <item>MADCTL (0x36): MV swaps the program's x and y, MX and MY turn the memory's columns and rows round, BGR says that
/// the panel's red and blue are the other way round, as they are on these modules (6.2.18); SS (0xB6) turns the chip's
/// outputs round, which on them makes the memory's first column the left one: with SS 0 the picture is mirrored
/// (6.3.3)</item>
/// <item>INVON (0x21) shows each colour inverted, which these panels undo: without it a picture is a negative</item>
/// <item>SLPOUT and DISPON, without which nothing is shown; the registers that need the inter register enable (0xFE, then
/// 0xEF: 6.4) and get values without it are said</item>
/// <item>registers that are not in the datasheet are counted, their values not judged: this model cannot say whether
/// they are right</item>
/// <item>SPI mode 0 (or 3), up to 100 MHz (7.3.4)</item>
/// </list>
/// How the panel is wired (BGR, inverted, SS) is from the maker's example code, not from the datasheet. The picture goes
/// to the file at the end, the square's corners, which no glass shows, dark. Its lines:
/// <code>
/// SPI0 GC9A01 set up: MADCTL 08, 16 bits a pixel, inverted, SS 1; 27 registers not in the datasheet
/// SPI0 GC9A01 on
/// SPI0 GC9A01 57600 pixels in 1 windows                 (at the end)
/// </code>
/// </summary>
public sealed class Gc9a01 : ISpiDevice
{
    private const int Size = 240, Ramwr = 0x2C;

    private static readonly Dictionary<int, int> Values = new()
    {
        [0x01] = 0, [0x10] = 0, [0x11] = 0, [0x13] = 0, [0x20] = 0, [0x21] = 0, [0x28] = 0, [0x29] = 0, [0x2A] = 4, [0x2B] = 4,
        [0x35] = 1, [0x36] = 1, [0x3A] = 1, [0xB6] = 2, [0xC1] = 1, [0xC3] = 1, [0xC4] = 1, [0xC9] = 1, [0xA7] = 1, [0xE8] = 1,
        [0xE9] = 1, [0xF0] = 6, [0xF1] = 6, [0xF2] = 6, [0xF3] = 6, [0xFE] = 0, [0xEF] = 0,
    };

    private static readonly HashSet<int> Inter = [0xB6, 0xC1, 0xC3, 0xC4, 0xC9, 0xA7, 0xE8, 0xE9, 0xF0, 0xF1, 0xF2, 0xF3];

    private readonly (GpioPort Port, int Bit) _dc;
    private readonly string? _file;
    private readonly Action<string> _report;
    private readonly ushort[] _memory = new ushort[Size * Size];
    private readonly HashSet<string> _said = [];
    private readonly HashSet<int> _unknown = [];
    private readonly List<int> _values = [];
    private readonly int[] _window = new int[4];
    private int _pixels;
    private int _windows;
    private bool _wasHigh;
    private int? _command;
    private int _access;
    private int _format;
    private bool _inverted;
    private bool _awake;
    private bool _on;
    private int _ss;
    private int _enabled;
    private int _x;
    private int _y;
    private int? _high;

    public Gc9a01((GpioPort Port, int Bit) dc, (GpioPort Port, int Bit)? reset, string? file, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _dc = dc;
        _file = file;
        _report = report;
        for (var i = 0; i < _memory.Length; i++)
        {
            _memory[i] = (ushort)(i * 40503);
        }

        Registers();
        if (reset is { } pin)
        {
            DeviceCatalog.WatchLatch(chip, pin, () =>
            {
                // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
                if (_wasHigh)
                {
                    _report("GC9A01 reset");
                    Registers();
                }

                _wasHigh = true;
            });
        }
    }

    public string Name => "GC9A01";

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 100e6)
        {
            Once($"clock {hertz} Hz, above its 100 MHz");
        }

        if (!SpiParts.Level(_dc))
        {
            End();
            _command = value;
            _values.Clear();
            if (value == Ramwr)
            {
                _x = _window[0];
                _y = _window[2];
                _high = null;
                _windows++;
            }
            else if (Values.TryGetValue(value, out var count) && count == 0)
            {
                Run();
            }
        }
        else if (_command == Ramwr)
        {
            WritePixel(value);
        }
        else
        {
            _values.Add(value);
            if (_command is { } command && Values.TryGetValue(command, out var count) && _values.Count == count)
            {
                Run();
            }
        }

        return null;
    }

    public void Finish()
    {
        _report($"GC9A01 {_pixels} pixels in {_windows} windows");
        if (_file is not null)
        {
            Picture.WritePng(_file, Size, Size, Shows, 2);
            _report($"GC9A01's picture in {_file}");
        }
    }

    private void Registers()
    {
        _command = null;
        _values.Clear();
        _access = 0;
        _format = 0x66;
        _inverted = false;
        _awake = false;
        _on = false;
        _ss = 0;
        _enabled = 0;
        _window[0] = 0;
        _window[1] = Size - 1;
        _window[2] = 0;
        _window[3] = Size - 1;
        _x = 0;
        _y = 0;
        _high = null;
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report($"GC9A01 {text}");
        }
    }

    // The end of a command: too few values for one that is known, and one that is not.
    private void End()
    {
        if (_command is not { } command || command == Ramwr)
        {
            return;
        }

        if (!Values.TryGetValue(command, out var needed))
        {
            _unknown.Add(command);
        }
        else if (_values.Count != needed && command != 0x35)
        {
            Once($"command {command:x} with {_values.Count} values, not {needed}");
        }
    }

    private void Run()
    {
        var command = _command!.Value;
        var v = _values;
        if (Inter.Contains(command) && _enabled != 2)
        {
            Once($"register {command:x} without the inter register enable (fe, ef): lost");
            return;
        }

        switch (command)
        {
            case 0x01:
                Registers();
                break;
            case 0x10 or 0x11:
                _awake = command == 0x11;
                break;
            case 0x20 or 0x21:
                _inverted = command == 0x21;
                break;
            case 0x28 or 0x29:
                _on = command == 0x29;
                if (_on)
                {
                    _report($"GC9A01 set up: MADCTL {JsText.Hex(_access)}, " +
                        $"{(_format == 0x55 ? "16 bits a pixel" : $"COLMOD {_format:x}")}, " +
                        $"{(_inverted ? "inverted" : "not inverted")}, SS {_ss}; {_unknown.Count} registers not in the datasheet");
                }

                _report($"GC9A01 {(_on ? "on" : "off")}{(_on && !_awake ? ", but asleep" : "")}");
                break;
            case 0x2A:
                _window[0] = (v[0] << 8) | v[1];
                _window[1] = (v[2] << 8) | v[3];
                break;
            case 0x2B:
                _window[2] = (v[0] << 8) | v[1];
                _window[3] = (v[2] << 8) | v[3];
                break;
            case 0x36:
                _access = v[0];
                break;
            case 0x3A:
                _format = v[0];
                break;
            case 0xB6:
                _ss = (v[1] >> 5) & 1;
                break;
            case 0xFE:
                _enabled = _enabled == 2 ? 2 : 1;
                break;
            case 0xEF:
                _enabled = _enabled == 0 ? 0 : 2;
                break;
        }
    }

    private void WritePixel(int value)
    {
        if (_format != 0x55)
        {
            Once($"pixels with COLMOD {_format:x}: only 55 is modelled");
            return;
        }

        if (_high is not { } high)
        {
            _high = value;
            return;
        }

        var color = (ushort)((high << 8) | value);
        _high = null;
        var (x0, x1, y0, y1) = (_window[0], _window[1], _window[2], _window[3]);
        if (_x < Size && _y < Size)
        {
            var (column, row) = (_access & 0x20) != 0 ? (_y, _x) : (_x, _y);
            column = (_access & 0x40) != 0 ? Size - 1 - column : column;
            row = (_access & 0x80) != 0 ? Size - 1 - row : row;
            _memory[(row * Size) + column] = color;
            _pixels++;
        }
        else
        {
            Once($"a window to {x1}, {y1}, past its memory");
        }

        if (_x == x1)
        {
            _x = x0;
            _y = _y == y1 ? y0 : _y + 1;
        }
        else
        {
            _x++;
        }
    }

    // What the glass shows at x, y from the viewer's top left, 0xRRGGBB.
    private int Shows(int x, int y)
    {
        if (((x - 119.5) * (x - 119.5)) + ((y - 119.5) * (y - 119.5)) > 120 * 120)
        {
            return 0x303030;
        }

        if (!_on || !_awake)
        {
            return 0;
        }

        int color = _memory[(y * Size) + (_ss != 0 ? x : Size - 1 - x)];
        color = _inverted ? color : color ^ 0xFFFF;
        static int Wide(int bits, int n) => (int)JsText.Round(bits * 255.0 / ((1 << n) - 1));
        var (first, green, last) = (Wide(color >> 11, 5), Wide((color >> 5) & 63, 6), Wide(color & 31, 5));
        return (_access & 0x08) != 0 ? (first << 16) | (green << 8) | last : (last << 16) | (green << 8) | first;
    }
}
