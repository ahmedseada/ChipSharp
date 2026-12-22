using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Holtek's HT16K33 LED driver with key scan (rev. 1.10, May 2011) on an I2C bus, at 0x70 to 0x77 (1110 A2 A1 A0), for
/// --i2c &lt;bus&gt;:&lt;address&gt;=ht16k33[@&lt;view and keys&gt;] (<see cref="DeviceCatalog"/>), as
/// tools/rp2040-sim/devices/ht16k33.mjs models it:
/// <list type="bullet">
/// <item>each write's first byte is a command ("Command Summary"): 0 to 15 the display memory's address, the bytes
/// after it filling the memory from there (16 bytes, round to 0 after 15); 0x20 + S the system setup (the oscillator);
/// 0x80 + B1 B0 D the display setup (blink, on); 0xA0 to 0xA3 the ROW/INT setup; 0xE0 + 0 to 15 the dimming; 0x40 to
/// 0x45 the key memory's address and 0x60 the interrupt flag's, read after it. Any other byte is said once ("If
/// programmed command data is not defined, the function will not be affected")</item>
/// <item>the display memory: two bytes for each of COM0 to COM7, ROW0 to ROW7 then ROW8 to ROW15, bit 0 the first
/// ("Display Memory - RAM Structure"); it keeps what it had from power-up (zeros here)</item>
/// <item>the keys: a held key is in the key memory (6 bytes from 0x40: KS0's K1 to K8, then K9 to K13, then KS1's,
/// KS2's) two key scans (2 frames of 9.504 ms) after the oscillator starts, and the interrupt flag (0x60) reads 0xFF; a
/// read of the key memory to its end clears it and the flag, and a key still held is not reported again ("Key Data
/// Memory - RAM Structure"). Read from 0x40 only, in one go: a read from elsewhere is said once</item>
/// </list>
/// What follows '@', any of these joined by '-': rows (the default: each COM line's 16 bits, as the memory has them),
/// matrix (8 rows of 8 pixels, as an 8x8 matrix backpack shows them: Adafruit_LEDBackpack's 8x8, ROW (x + 7) % 8 the
/// pixel at x, '#' on and '.' off), digits (4 digits and the colon, as a 4-digit 7-segment backpack shows them:
/// Adafruit_7segment, COM0, COM1, COM3, COM4 and the colon in COM2's bit 1), and k&lt;line&gt;:&lt;key&gt; a key held
/// from the start (k0:1 for K1 on KS0). What it prints, a line when it changes, at the end of a transfer:
/// <code>
/// HT16K33 0x70 on, 16/16, blink off           the display's state (standby: the oscillator off; display off)
/// HT16K33 0x70 COM 0000 0066 00ff ...          the memory (rows)
/// HT16K33 0x71 ........ .##..##. ########...   the 8 rows of the matrix (matrix)
/// HT16K33 0x70 "12:34"                         the digits, as a 7-segment display draws them ('?' for a shape not a
///                                              char, '.' after a digit for its point; digits)
/// </code>
/// </summary>
public sealed partial class Ht16k33 : II2cDevice
{
    private const double FrameNanoseconds = 9.504e6; // a frame: 1056 us x 9 (the 1/9 duty's waveforms)

    private static readonly string[] Blinks = ["off", "2 Hz", "1 Hz", "0.5 Hz"];

    // The segments of the chars a 7-segment display draws (SevenSegment.Pattern's shapes), to read the digits back.
    private static readonly Dictionary<int, char> Shapes = new()
    {
        [0x3f] = '0', [0x06] = '1', [0x5b] = '2', [0x4f] = '3', [0x66] = '4', [0x6d] = '5', [0x7d] = '6', [0x07] = '7',
        [0x7f] = '8', [0x6f] = '9', [0x77] = 'A', [0x7c] = 'b', [0x39] = 'C', [0x5e] = 'd', [0x79] = 'E', [0x71] = 'F',
        [0x40] = '-', [0x08] = '_', [0x00] = ' ',
    };

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly string _label;
    private readonly string _view;
    private readonly IReadOnlyList<(int Line, int Key)> _held;
    private readonly byte[] _memory = new byte[16];
    private readonly byte[] _keys = new byte[6];
    private readonly HashSet<string> _said = [];
    private bool _flag;
    private bool _reported;   // the held keys are in the key memory once, after the oscillator starts
    private bool _oscillator;
    private double _started;  // when the oscillator started
    private bool _display;
    private int _blink;
    private int _dimming = 15;
    private int _pointer;
    private bool _first;
    private bool _dataWrite;
    private string? _printedState;
    private string? _printedMemory;

    /// <summary>
    /// The driver at <paramref name="address"/>, with what its option gave after '@' (<paramref name="at"/>; null:
    /// rows).
    /// </summary>
    public Ht16k33(int address, SimulatedChip chip, Action<string> log, string? at)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _chip = chip;
        _log = log;
        _label = $"HT16K33 0x{JsText.Hex(address)}";
        var (view, keys) = Parse(at) ??
            throw new ArgumentException($"not an HT16K33's view and keys: '{at}'", nameof(at));
        _view = view;
        _held = keys;
    }

    public string Name => "HT16K33";

    /// <summary>
    /// The view and the held keys an '@' gives, e.g. "digits-k0:1" (null: the default, rows); null when it is not valid
    /// (ht16k33.mjs's parseHt16k33).
    /// </summary>
    public static (string View, IReadOnlyList<(int Line, int Key)> Keys)? Parse(string? text)
    {
        var view = "rows";
        var keys = new List<(int, int)>();
        foreach (var part in (text ?? "rows").Split('-'))
        {
            var key = KeyPattern().Match(part);
            if (key.Success && int.Parse(key.Groups[2].Value, CultureInfo.InvariantCulture) is >= 1 and <= 13)
            {
                keys.Add((key.Groups[1].Value[0] - '0', int.Parse(key.Groups[2].Value, CultureInfo.InvariantCulture)));
            }
            else if (part is "rows" or "matrix" or "digits")
            {
                view = part;
            }
            else
            {
                return null;
            }
        }

        return (view, keys);
    }

    /// <summary>
    /// The digits a 7-segment display shows for its segment bytes (bit 7 the point): "12:34", "-1.5", "?" for a shape
    /// that is no char; after the digit at <paramref name="colonAfter"/>, ':' when <paramref name="colon"/>, else a
    /// space (ht16k33.mjs's digitsText).
    /// </summary>
    public static string DigitsText(IReadOnlyList<byte> bytes, int colonAfter = -1, bool colon = false)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var text = new StringBuilder();
        for (var i = 0; i < bytes.Count; i++)
        {
            var value = bytes[i];
            text.Append(Shapes.TryGetValue(value & 0x7f, out var shape) ? shape : '?');
            if ((value & 0x80) != 0)
            {
                text.Append('.');
            }

            if (i == colonAfter)
            {
                text.Append(colon ? ':' : ' ');
            }
        }

        return text.ToString();
    }

    public bool Start(bool read)
    {
        _first = !read;
        _dataWrite = false;
        Scan();
        return true;
    }

    public bool Write(byte value)
    {
        if (!_first)
        {
            if (_dataWrite)
            {
                _memory[_pointer] = value;
                _pointer = (_pointer + 1) & 0x0f;
            }

            return true;
        }

        _first = false;
        if (value < 0x10)
        {
            _pointer = value;
            _dataWrite = true;
        }
        else if ((value & 0xf0) == 0x20)
        {
            var on = (value & 1) != 0;
            if (on && !_oscillator)
            {
                _started = _chip.Nanoseconds;
            }

            _oscillator = on;
        }
        else if ((value & 0xf0) == 0x80)
        {
            _display = (value & 1) != 0;
            _blink = (value >> 1) & 3;
        }
        else if ((value & 0xf0) == 0xa0)
        {
            if ((value & 1) != 0)
            {
                Once($"ROW/INT {JsText.Hex(value)}: the shared pin an interrupt output, not a row");
            }
        }
        else if ((value & 0xf0) == 0xe0)
        {
            _dimming = value & 0x0f;
        }
        else if (value is >= 0x40 and <= 0x45 or 0x60)
        {
            _pointer = value;
            if (value is not (0x40 or 0x60))
            {
                Once($"key memory read from {JsText.Hex(value)}: the datasheet asks for 0x40, in one go");
            }
        }
        else
        {
            Once($"command {JsText.Hex(value)} is not in the command summary");
        }

        return true;
    }

    public byte Read()
    {
        if (_pointer == 0x60)
        {
            return (byte)(_flag ? 0xff : 0x00);
        }

        if (_pointer is >= 0x40 and <= 0x45)
        {
            var key = _keys[_pointer - 0x40];
            if (_pointer == 0x45)
            {
                Array.Clear(_keys); // read to its end: cleared, and the flag with it
                _flag = false;
                _pointer = 0x40;
            }
            else
            {
                _pointer++;
            }

            return key;
        }

        var value = _memory[_pointer];
        _pointer = (_pointer + 1) & 0x0f;
        return value;
    }

    public void Stop()
    {
        var state = !_oscillator ? "standby" : !_display ? "display off"
            : string.Create(CultureInfo.InvariantCulture, $"on, {_dimming + 1}/16, blink {Blinks[_blink]}");
        if (state != _printedState)
        {
            _log($"{_label} {state}");
            _printedState = state;
        }

        var shown = Shown();
        if (shown != _printedMemory)
        {
            _log($"{_label} {shown}");
            _printedMemory = shown;
        }
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _log($"{_label} {text}");
        }
    }

    // The keys held come into the key memory two key scans after the oscillator starts.
    private void Scan()
    {
        if (!_reported && _oscillator && _held.Count > 0 && _chip.Nanoseconds - _started >= 2 * FrameNanoseconds)
        {
            foreach (var (line, key) in _held)
            {
                _keys[(2 * line) + ((key - 1) >> 3)] |= (byte)(1 << ((key - 1) & 7));
            }

            _flag = true;
            _reported = true;
        }
    }

    // The memory as the view shows it.
    private string Shown()
    {
        if (_view == "matrix")
        {
            return string.Join(' ', Enumerable.Range(0, 8).Select(y => string.Concat(Enumerable.Range(0, 8)
                .Select(x => ((_memory[2 * y] >> ((x + 7) & 7)) & 1) != 0 ? '#' : '.'))));
        }

        if (_view == "digits")
        {
            byte[] digits = [_memory[0], _memory[2], _memory[6], _memory[8]];
            return $"\"{DigitsText(digits, 1, (_memory[4] & 0x02) != 0)}\"";
        }

        return "COM " + string.Join(' ', Enumerable.Range(0, 8)
            .Select(com => JsText.Hex(_memory[2 * com] | (_memory[(2 * com) + 1] << 8), 4)));
    }

    // a key held: k<line 0 to 2>:<1 or 2 digits>, ASCII digits only (as JavaScript's \d), to the very end
    [GeneratedRegex(@"^k([0-2]):([0-9]{1,2})\z")]
    private static partial Regex KeyPattern();
}
