namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The Nokia 5110's LCD, a PCD8544 of 84x48, on an SPI bus, its chip select, D/C and RES on pins of the program's:
/// --spi 0=pcd8544@PB2,PB1,PB0=screen.png (<see cref="SpiParts"/>), as Philips' datasheet (PCD8544, Product
/// specification, 1999 Apr 12) describes it and tools/rp2040-sim/devices/pcd8544.mjs models it:
/// <list type="bullet">
/// <item>a byte with D/C low is a command (table 1), with D/C high a byte of the memory, at the address, which goes on to
/// the right and then to the next bank, or down first with V 1 (figures 5 and 6), and starts over at the end. D/C is read
/// with the byte's last bit</item>
/// <item>after a reset pulse: power-down, blank, basic commands, address 0, VOP 0 (8.2); the memory keeps what it had, and
/// has noise in it from power-up on. A command before the first reset is said once: the chip needs one (8.1)</item>
/// <item>H 1: temperature coefficient, bias and VOP, VLCD = 3.06 V + 0.06 V x VOP (8.9); H 0: display control and
/// address</item>
/// <item>SPI mode 0 (or 3), up to 4 MHz (section 12)</item>
/// </list>
/// A change of what the display does is a line; the picture goes to the file, 4 pixels a side, at the end, black where the
/// glass would be dark (the contrast is not drawn):
/// <code>
/// SPI0 PCD8544 reset
/// SPI0 PCD8544 normal, VLCD 6.42 V, bias 1/8, TC 0
/// SPI0 PCD8544 504 bytes of the picture from x 0, bank 0
/// </code>
/// </summary>
public sealed class Pcd8544 : ISpiDevice
{
    private const int Width = 84, Banks = 6;

    private static readonly string[] ModeNames = ["blank", "all black", "normal", "inverse"];

    private readonly (GpioPort Port, int Bit) _dc;
    private readonly string? _file;
    private readonly Action<string> _report;
    private readonly byte[] _memory = new byte[Width * Banks];
    private readonly HashSet<string> _said = [];
    private bool _wasReset;
    private bool _wasHigh;
    private string _showing = "";
    private (int X, int Y, int Count)? _data; // the picture's bytes of this select: where from, and how many
    private bool _powerDown;
    private bool _vertical;
    private bool _extended;
    private int _mode;
    private int _x;
    private int _y;
    private int _vop;
    private int _bias;
    private int _tc;

    public Pcd8544((GpioPort Port, int Bit) dc, (GpioPort Port, int Bit)? reset, string? file, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _dc = dc;
        _file = file;
        _report = report;
        for (var i = 0; i < _memory.Length; i++)
        {
            _memory[i] = (byte)(i * 73);
        }

        _wasReset = reset is null; // with no pin, RES is taken as the board's own reset
        Reset();
        if (reset is { } pin)
        {
            DeviceCatalog.WatchLatch(chip, pin, () =>
            {
                // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
                if (_wasHigh)
                {
                    _report("PCD8544 reset");
                    _wasReset = true;
                    Reset();
                }

                _wasHigh = true;
            });
        }
    }

    public string Name => "PCD8544";

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 4e6)
        {
            Once($"clock {hertz} Hz, above its 4 MHz");
        }

        if (!_wasReset)
        {
            Once("written to before a reset pulse: its registers are undefined");
        }

        if (SpiParts.Level(_dc))
        {
            var (x, y, count) = _data ?? (_x, _y, 0);
            _data = (x, y, count + 1);
            _memory[(_y * Width) + _x] = value;
            Advance();
        }
        else
        {
            Command(value);
        }

        return null;
    }

    public void Deselect()
    {
        if (_data is { } data)
        {
            if (data.Count >= Width)
            {
                _report($"PCD8544 {data.Count} bytes of the picture from x {data.X}, bank {data.Y}");
            }

            _data = null;
        }

        var showing = _powerDown ? "power-down" : $"{ModeNames[_mode]}, " +
            $"VLCD {(_vop == 0 ? "off" : $"{JsText.Fixed(3.06 + (0.06 * _vop), 2)} V")}, bias 1/{11 - _bias}, TC {_tc}";
        if (showing != _showing)
        {
            _showing = showing;
            _report($"PCD8544 {showing}");
        }
    }

    public void Finish()
    {
        if (_file is null)
        {
            return;
        }

        bool Dark(int x, int y) => ((_memory[((y >> 3) * Width) + x] >> (y & 7)) & 1) != 0;
        Func<int, int, bool> shown = _powerDown || _mode == 0 ? (_, _) => false : _mode == 1 ? (_, _) => true
            : _mode == 2 ? Dark : (x, y) => !Dark(x, y);
        Picture.WritePng(_file, Width, Banks * 8, (x, y) => shown(x, y) ? 0x1C2818 : 0xA9B89A, 4);
        _report($"PCD8544's picture in {_file}");
    }

    private void Reset()
    {
        _powerDown = true;
        _vertical = false;
        _extended = false;
        _mode = 0;
        _x = 0;
        _y = 0;
        _vop = 0;
        _bias = 0;
        _tc = 0;
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _report($"PCD8544 {text}");
        }
    }

    private void Advance()
    {
        if (_vertical)
        {
            _y = (_y + 1) % Banks;
            _x = _y == 0 ? (_x + 1) % Width : _x;
        }
        else
        {
            _x = (_x + 1) % Width;
            _y = _x == 0 ? (_y + 1) % Banks : _y;
        }
    }

    private void Command(int value)
    {
        if ((value & 0xF8) == 0x20)
        {
            _powerDown = (value & 4) != 0;
            _vertical = (value & 2) != 0;
            _extended = (value & 1) != 0;
        }
        else if (value == 0)
        {
            // NOP
        }
        else if (_extended && (value & 0x80) != 0)
        {
            _vop = value & 0x7F;
        }
        else if (_extended && (value & 0xF8) == 0x10)
        {
            _bias = value & 7;
        }
        else if (_extended && (value & 0xFC) == 0x04)
        {
            _tc = value & 3;
        }
        else if (!_extended && (value & 0x80) != 0 && (value & 0x7F) < Width)
        {
            _x = value & 0x7F;
        }
        else if (!_extended && (value & 0xF8) == 0x40 && (value & 7) < Banks)
        {
            _y = value & 7;
        }
        else if (!_extended && (value & 0xFA) == 0x08)
        {
            _mode = ((value >> 1) & 2) | (value & 1);
        }
        else
        {
            Once($"command {JsText.Hex(value)} (H {(_extended ? 1 : 0)}) is not in table 1");
        }
    }
}
