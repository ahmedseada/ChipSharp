namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A black and white e-paper panel behind an SSD1680 on an SPI bus, its chip select, D/C, RES and BUSY on pins of the
/// program's: --spi 0=ssd1680-213@PB2,PB1,PB0,PD2=paper.png the 2.13-inch one (122 columns of 250 rows), ssd1680-290 the
/// 2.9-inch one (128 by 296), as Solomon Systech's datasheet (SSD1680, Rev 0.14, Jun 2019) describes the chip and
/// tools/rp2040-sim/devices/ssd1680.mjs models it:
/// <list type="bullet">
/// <item>a byte with D/C low is a command, those with D/C high after it are its values (6.1.1, table 7-1); a command it
/// does not model is said once, with its number of values</item>
/// <item>the memory is 176 columns by 296 rows, a bit each, 1 white, written a byte of 8 columns at a time (0x24; 0x26 the
/// red one), at the address counters (0x4E, 0x4F), which go on through the window (0x44, 0x45) as 0x11 says. It has noise
/// in it after power-up. Bit 7 is the lowest column: not in the datasheet, the panel makers' examples have it so</item>
/// <item>BUSY is high for 1 ms after a reset (0x12 too; the sheet gives no time), during a refresh, 2 s here, and in deep
/// sleep (0x10), which only a pulse on RES ends. What is sent while it is high is lost, and said</item>
/// <item>a refresh (0x22 with 0xF7, 0x20) shows the memory: a set bit white, else black; these two panels have no red, so
/// the red memory (0x26) does not matter (table 6-5) and is not kept. With 0x21's second byte 0x80 the panel's first
/// column is the memory's first, as the makers' examples have it; without it, the eighth (sources S8 on)</item>
/// <item>SPI mode 0 (or 3), up to 20 MHz for writes (section 12)</item>
/// </list>
/// Its lines, and at each refresh the panel in the file, upright, 2 pixels a side:
/// <code>
/// SPI0 SSD1680 set up: 250 rows, address +x +y, sources S8-S167, border 05
/// SPI0 SSD1680 wrote 4000 bytes: columns 0-127, rows 0-249
/// SPI0 SSD1680 refresh, 2000 ms
/// SPI0 SSD1680 deep sleep
/// </code>
/// </summary>
public sealed class Ssd1680 : ISpiDevice
{
    private const int Columns = 22; // bytes of 8 columns
    private const int Rows = 296;
    private const double ResetNanoseconds = 1e6, RefreshNanoseconds = 2e9;

    private static readonly Dictionary<int, int> Values = new()
    {
        [0x01] = 3, [0x10] = 1, [0x11] = 1, [0x12] = 0, [0x18] = 1, [0x20] = 0, [0x21] = 2, [0x22] = 1, [0x3C] = 1, [0x44] = 2,
        [0x45] = 4, [0x4E] = 1, [0x4F] = 2,
    };

    private readonly int _columns;
    private readonly int _rows;
    private readonly (GpioPort Port, int Bit) _dc;
    private readonly (GpioPort Port, int Bit) _busy;
    private readonly string? _file;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly byte[] _black = new byte[Columns * Rows];
    private readonly HashSet<string> _said = [];
    private readonly DeviceAlarm _alarm;
    private readonly List<int> _values = [];
    private readonly int[] _window = new int[4];
    private bool _sleeping;
    private bool _wasReset;
    private bool _wasHigh;
    private double _until; // busy until then
    private int _written;
    private int? _command;
    private int _gates;
    private int _entry;
    private int _sources;
    private int _border;
    private int _sequence;
    private int? _sensor;
    private int _x;
    private int _y;

    public Ssd1680((int Columns, int Rows) size, (GpioPort Port, int Bit) dc, (GpioPort Port, int Bit) reset, (GpioPort Port, int Bit) busy,
        string? file, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        (_columns, _rows) = size;
        _dc = dc;
        _busy = busy;
        _file = file;
        _chip = chip;
        _report = report;
        for (var i = 0; i < _black.Length; i++)
        {
            _black[i] = (byte)((i * 89) + 7);
        }

        _alarm = chip.CreateAlarm(Drive);
        Registers();
        Drive();
        DeviceCatalog.WatchLatch(chip, reset, () =>
        {
            // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
            if (_wasHigh)
            {
                _report("SSD1680 reset");
                _sleeping = false;
                _wasReset = true;
                Registers();
                Work(ResetNanoseconds);
            }

            _wasHigh = true;
        });
    }

    public string Name => "SSD1680";

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 20e6)
        {
            Once($"clock {hertz} Hz, above its 20 MHz");
        }

        if (IsBusy())
        {
            Once($"sent {JsText.Hex(value)} while {(_sleeping ? "asleep" : "busy")}: lost");
            return null;
        }

        if (!_wasReset)
        {
            Once("used before a reset");
        }

        if (!SpiParts.Level(_dc))
        {
            End();
            _command = value;
            _values.Clear();
            if (Values.TryGetValue(value, out var count) && count == 0)
            {
                Run();
            }
        }
        else if (_command is 0x24 or 0x26)
        {
            WriteByte(value);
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

    /// <summary>The run ends: the picture's bytes of the last write are counted.</summary>
    public void Finish() => End();

    private void Registers()
    {
        _command = null;
        _values.Clear();
        _gates = 296;
        _entry = 3;
        _sources = 0;
        _border = 0xC0;
        _sequence = 0xFF;
        _x = 0;
        _y = 0;
        _window[0] = 0;
        _window[1] = Columns - 1;
        _window[2] = 0;
        _window[3] = Rows - 1;
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report($"SSD1680 {text}");
        }
    }

    private bool IsBusy() => _sleeping || _chip.Nanoseconds < _until;

    private void Drive() => SpiParts.Drive(_busy, IsBusy());

    private void Work(double nanoseconds)
    {
        _until = _chip.Nanoseconds + nanoseconds;
        Drive();
        _alarm.Schedule(nanoseconds);
    }

    // The end of what a command was given: the picture's bytes counted, the values of an unknown one.
    private void End()
    {
        if (_written > 0)
        {
            var (x0, x1, y0, y1) = (_window[0], _window[1], _window[2], _window[3]);
            var whole = (x1 - x0 + 1) * (Math.Abs(y1 - y0) + 1);
            _report($"SSD1680 wrote {_written} bytes{(_written == whole ? "" : $" of the window's {whole}")}: columns " +
                $"{8 * x0}-{(8 * x1) + 7}, rows {y0}-{y1}");
            _written = 0;
        }
        else if (_command is { } command && !Values.ContainsKey(command) && command is not (0x24 or 0x26))
        {
            Once($"command {JsText.Hex(command)}, {_values.Count} values: not modelled");
        }
        else if (_command is { } known && Values.TryGetValue(known, out var needed) && _values.Count < needed)
        {
            Once($"command {JsText.Hex(known)} with {_values.Count} values, not {needed}");
        }

        _command = null;
        _values.Clear();
    }

    private void WriteByte(int value)
    {
        if (_command == 0x24 && _y < Rows && _x < Columns)
        {
            _black[(_y * Columns) + _x] = (byte)value;
        }

        _written++;
        var (x0, x1, y0, y1) = (_window[0], _window[1], _window[2], _window[3]);
        // only what 0x11's reset value and the driver use: the counter goes along x first, each way up
        if ((_entry & 4) != 0 || (_entry & 3) != 3)
        {
            Once($"data entry {_entry}: only 3 is modelled");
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

    private void Run()
    {
        var v = _values.ToArray();
        switch (_command)
        {
            case 0x01:
                _gates = (v[0] | ((v[1] & 1) << 8)) + 1;
                if (_gates != _rows)
                {
                    _report($"SSD1680 driver output for {_gates} rows, and the panel has {_rows}");
                }

                break;
            case 0x10:
                _sleeping = (v[0] & 3) != 0;
                _report("SSD1680 deep sleep");
                Drive();
                break;
            case 0x11:
                _entry = v[0] & 7;
                break;
            case 0x12:
                _report("SSD1680 software reset");
                Registers();
                Work(ResetNanoseconds);
                break;
            case 0x18:
                _sensor = v[0];
                break;
            case 0x20:
                Refresh();
                break;
            case 0x21:
                _sources = v[1] >> 7;
                break;
            case 0x22:
                _sequence = v[0];
                break;
            case 0x3C:
                _border = v[0];
                break;
            case 0x44:
                _window[0] = v[0] & 0x1F;
                _window[1] = v[1] & 0x1F;
                break;
            case 0x45:
                _window[2] = v[0] | ((v[1] & 1) << 8);
                _window[3] = v[2] | ((v[3] & 1) << 8);
                break;
            case 0x4E:
                _x = v[0] & 0x1F;
                break;
            case 0x4F:
                _y = v[0] | ((v[1] & 1) << 8);
                break;
        }
    }

    private void Refresh()
    {
        Once($"set up: {_gates} rows, address {((_entry & 1) != 0 ? '+' : '-')}x {((_entry & 2) != 0 ? '+' : '-')}y, " +
            $"sources {(_sources != 0 ? "S8-S167" : "S0-S175")}, border {JsText.Hex(_border)}, " +
            $"sensor {(_sensor == 0x80 ? "inside" : "outside")}");
        if (_sequence != 0xF7)
        {
            _report($"SSD1680 update sequence {_sequence:x}: only f7, a whole refresh, is modelled");
            return;
        }

        _report($"SSD1680 refresh, {JsText.Number(RefreshNanoseconds / 1e6)} ms");
        Work(RefreshNanoseconds);
        if (_file is not null)
        {
            var first = _sources != 0 ? 0 : 8;
            Picture.WritePng(_file, _columns, _rows, (x, y) =>
            {
                var at = x + first;
                return (_black[(y * Columns) + (at >> 3)] & (0x80 >> (at & 7))) != 0 ? 0xE6E4DA : 0x202020;
            }, 2);
        }
    }
}
