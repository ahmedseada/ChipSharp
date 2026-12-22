using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A --tm1638: the pins of STB, CLK and DIO, as the chip names them, and the buttons pressed (a number, bit 0 for S1),
/// each from a time on, in nanoseconds.
/// </summary>
public sealed record Tm1638Option(IReadOnlyList<string> Pins, IReadOnlyList<(double At, int Buttons)> Changes);

/// <summary>
/// A TM1638 LED and key board on three pins of the chip, STB, CLK and DIO, for the --tm1638 option, as Titan Micro's
/// TM1638 datasheet ("LED Driver Controller TM1638", www.titanmec.com) describes the chip, on the LED&amp;KEY board's
/// wiring (Handson Technology's user guide, MDU1093), as tools/rp2040-sim/devices/tm1638.mjs models it:
/// <code>
/// --tm1638 &lt;stb&gt;,&lt;clk&gt;,&lt;dio&gt;[=&lt;buttons&gt;[@&lt;ms&gt;ms],...]
/// e.g. --tm1638 10,11,12=0,1@500ms,0@600ms
/// </code>
/// <list type="bullet">
/// <item>STB low starts a command; its first byte is the instruction; each byte goes least significant bit first, a bit
/// read from DIO as CLK rises; STB high ends it (sections 7 and 8.1). CLK is ignored while STB is high</item>
/// <item>the data instruction 0x40 (write, the address going up), 0x44 (write, the address fixed) or 0x42 (read the
/// keys); the address instruction 0xC0 + 0 to 15, the bytes after it in the same command filling the display memory (an
/// address of 16 or more is ignored, with its data, 7.2); the display control 0x88 + 0 to 7, 0x80 off (7.3)</item>
/// <item>the keys: after 0x42 the chip drives DIO (open drain: low, or let go) from each fall of CLK, 4 bytes, least
/// significant bit first, read as CLK rises, at least 1 us (Twait) after the instruction's last rise (8.2). Byte n has
/// KS(2n + 1) in bits 0 to 2 and KS(2n + 2) in bits 4 to 6 (chart 4); the LED&amp;KEY board's buttons S1 to S8 come out
/// as its user guide reads them back: bit 0 of byte n is button n + 1, bit 4 button n + 5</item>
/// <item>the LED&amp;KEY board: the even addresses the 8 digits from the left (segments bit 0 A to bit 6 G, bit 7 the
/// point), bit 0 of the odd ones the 8 LEDs</item>
/// </list>
/// The buttons: a number, bit 0 for S1 to bit 7 for S8, 1 while pressed; a list of them changes with the simulated
/// time. DIO is open drain both ways: the program pulls it low or lets it go (its pull-up, and the board's, holding it
/// high), and the chip pulls it low to answer. What it prints, a line when the board changes, at the end of a command:
/// <code>
/// TM1638 |   -1250| LEDs *....... brightness 4      the digits as a 7-segment display draws them ('?' for a shape
///                                                   that is no char, '.' after a digit for its point), the LEDs ('*'
///                                                   lit) and the brightness (0 to 7; "off" when off)
/// TM1638 keys 01 00 00 00                           each key read, with what it sent (when not all 0)
/// </code>
/// and once each: "CLK high 250 ns: the chip wants 400 ns" (PWCLK), "read 0.4 us after the read instruction: Twait is
/// at least 1 us", "DIO driven high while the chip answered" (the program drove it, not let it go). Its three pins'
/// changes are the board's, not printed.
/// </summary>
public sealed partial class Tm1638OnPins
{
    /// <summary>STB, CLK and DIO: what <see cref="Pin"/> takes for each.</summary>
    public const int Stb = 0, Clk = 1, Dio = 2;

    /// <summary>The usage of the option (tm1638.mjs's TM1638_USAGE).</summary>
    public const string Usage = "[--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]";

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly Action<bool> _drive;
    private readonly IReadOnlyList<(double At, int Buttons)> _changes;
    private readonly byte[] _memory = new byte[16];
    private readonly HashSet<string> _said = [];
    private bool _stb = true;
    private bool _clk = true;
    private bool? _driven;           // the program's DIO: true high, false low, null let go
    private bool _chipLow;           // the chip pulls DIO low
    private bool _on;
    private int _brightness;
    private bool _auto = true;
    private bool _reading;
    private string? _printed;
    private double _clkChanged;
    private double _lastRise;
    private Command? _command;
    private int? _address;
    private int[] _keyBytes = [0, 0, 0, 0];
    private int _keyBit;

    /// <summary>
    /// The board of <paramref name="option"/>: <paramref name="drive"/>(high) sets the level the chip's DIO pin reads
    /// from outside, low when the chip answers 0, else what the pull-up gives (it is called once at once, high).
    /// </summary>
    public Tm1638OnPins(Tm1638Option option, SimulatedChip chip, Action<string> log, Action<bool> drive)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(drive);
        _changes = option.Changes;
        _chip = chip;
        _log = log;
        _drive = drive;
        _drive(true);
    }

    // What DIO reads: low when the program or the chip pulls it low, else high (the pull-ups).
    private bool High => _driven != false && !_chipLow;

    /// <summary>
    /// What a --tm1638 value names, e.g. "10,11,12=0,1@500ms", for a chip whose pin <paramref name="pinOf"/>(text)
    /// gives (as a name or number of its own, the same for the same pin; null when it has none); a
    /// <see cref="UsageException"/> with tm1638.mjs's message when it is not valid (parseTm1638Option).
    /// </summary>
    public static Tm1638Option Parse(string? value, Func<string, string?> pinOf)
    {
        ArgumentNullException.ThrowIfNull(pinOf);
        var match = OptionPattern().Match(value ?? "");
        var pins = match.Success
            ? new[] { match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value }.Select(pinOf).ToList()
            : [];
        var changes = match.Success
            ? Timeline.Parse(match.Groups[4].Success ? match.Groups[4].Value : "0",
                text => ButtonsPattern().IsMatch(text) && double.Parse(text, CultureInfo.InvariantCulture) <= 255
                    ? text : null)
            : null;
        if (!match.Success || pins.Contains(null) || pins.Distinct().Count() != 3 || changes is null)
        {
            throw Wrong(value ?? "undefined");
        }

        return new Tm1638Option(pins!,
            [.. changes.Select(change => (change.At, int.Parse(change.Value, CultureInfo.InvariantCulture)))]);
    }

    /// <summary>
    /// What a --tm1638 value names on a chip whose pins have names (PA3, GPIO18): each pin as the chip names it, upper
    /// case.
    /// </summary>
    public static Tm1638Option Parse(string value) =>
        Parse(value, text => PinPattern().IsMatch(text) ? text.ToUpperInvariant() : null);

    /// <summary>
    /// Puts the board of <paramref name="option"/> (none: nothing) on its pins of <paramref name="chip"/>, a chip whose
    /// ports have registers of their own (<see cref="GpioPort.StateChanged"/>): each pin's state goes to the board, not
    /// printed, and DIO's level from outside is the board's (<see cref="GpioPort.DriveFromOutside"/>). Returns what the
    /// run calls at its end.
    /// </summary>
    public static Action Attach(SimulatedChip chip, Tm1638Option? option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(pin);
        if (option is null)
        {
            return () => { };
        }

        var pins = option.Pins.Select(pin).ToList();
        if (pins.Distinct().Count() != pins.Count)
        {
            throw Wrong(string.Join(',', option.Pins));
        }

        foreach (var (port, bit) in pins)
        {
            port.Quiet |= (byte)(1 << bit);
        }

        var (dioPort, dioBit) = pins[Dio];
        var board = new Tm1638OnPins(option, chip, chip.Print, high => dioPort.DriveFromOutside(dioBit, high));
        for (var role = 0; role < pins.Count; role++)
        {
            var (port, bit) = pins[role];
            var which = role;
            port.StateChanged += (changedBit, state) =>
            {
                if (changedBit == bit)
                {
                    board.Pin(which, state);
                }
            };
        }

        return board.Finish;
    }

    /// <summary>
    /// A pin's state changed (<see cref="Stb"/>, <see cref="Clk"/> or <see cref="Dio"/>): driven high or low, or let go
    /// (an input, maybe with its pull-up).
    /// </summary>
    public void Pin(int role, PinState state)
    {
        var now = _chip.Nanoseconds;
        if (role == Dio)
        {
            _driven = state == PinState.High ? true : state == PinState.Low ? false : null;
            if (_driven == true && _chipLow)
            {
                Once("DIO driven high while the chip answered: let it go (open drain)");
            }

            Level();
            return;
        }

        // STB and CLK: low only when driven low; let go, the board's pull-ups hold them high (the datasheet's
        // application circuits pull STB, CLK and DIO up with 10 kOhm)
        var high = state != PinState.Low;
        if (role == Stb)
        {
            if (high == _stb)
            {
                return;
            }

            _stb = high;
            if (!high)
            {
                _command = new Command();
                _address = null; // each command sets its own address
            }
            else
            {
                EndCommand();
            }

            return;
        }

        if (high == _clk)
        {
            return;
        }

        var width = now - _clkChanged;
        if (!_stb && width < 400)
        {
            Once($"CLK {(_clk ? "high" : "low")} {JsText.Number(JsText.Round(width))} ns: the chip wants 400 ns " +
                "(PWCLK)");
        }

        _clkChanged = now;
        _clk = high;
        if (_stb)
        {
            return; // CLK is ignored while STB is high
        }

        if (high)
        {
            Rise(now);
        }
        else
        {
            Fall(now);
        }
    }

    /// <summary>The run ends: the board has nothing left to print.</summary>
    public void Finish()
    {
    }

    private static UsageException Wrong(string value) =>
        new("--tm1638 takes the pins of STB, CLK and DIO, all different, and maybe the buttons pressed as a number " +
            $"(bit 0 for S1), each from a time on, e.g. 10,11,12=0,1@500ms,0@600ms, not '{value}'.");

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            _log($"TM1638 {text}");
        }
    }

    private void Level() => _drive(High);

    private void Rise(double now)
    {
        if (_reading)
        {
            return; // the program reads the chip's bit now
        }

        var c = _command!;
        c.Value |= (High ? 1 : 0) << c.Bits;
        if (++c.Bits == 8)
        {
            c.Bytes.Add(c.Value);
            Byte(c.Value, c.Bytes.Count == 1);
            c.Bits = 0;
            c.Value = 0;
            _lastRise = now;
        }
    }

    private void Fall(double now)
    {
        if (!_reading)
        {
            return;
        }

        // the chip's next bit of the keys, from this fall on
        if (_keyBit == 0 && now - _lastRise < 1000)
        {
            Once($"read {JsText.Fixed((now - _lastRise) / 1000, 1)} us after the read instruction: Twait is at least " +
                "1 us");
        }

        if (_keyBit < 32)
        {
            var value = _keyBytes[_keyBit >> 3];
            _chipLow = ((value >> (_keyBit & 7)) & 1) == 0;
            _keyBit++;
        }
        else
        {
            _chipLow = false;
        }

        Level();
    }

    // A byte of the command: its first the instruction.
    private void Byte(int value, bool first)
    {
        if (first)
        {
            if ((value & 0xc0) == 0x40)
            {
                _auto = (value & 0x04) == 0;
                if ((value & 0x03) == 0x02)
                {
                    StartRead();
                }
                else if ((value & 0x03) != 0)
                {
                    var hex = value.ToString("x", CultureInfo.InvariantCulture);
                    Once($"data instruction {hex}: B1 B0 cannot be 01 or 11 (7.1)");
                }
            }
            else if ((value & 0xc0) == 0x80)
            {
                _on = (value & 0x08) != 0;
                _brightness = value & 0x07;
            }
            else if ((value & 0xc0) == 0xc0)
            {
                _address = value & 0x3f;
            }
            else
            {
                Once($"instruction {value.ToString("x", CultureInfo.InvariantCulture)} is none of the datasheet's");
            }

            return;
        }

        if (_address is not { } address || address >= 16)
        {
            return; // data with no address, or past the memory: ignored
        }

        _memory[address] = (byte)value;
        if (_auto)
        {
            _address = address + 1;
        }
    }

    // The keys at this time, as the chip sends them: the LED&KEY board's buttons, bit 0 of byte n S(n + 1), bit 4
    // S(n + 5).
    private void StartRead()
    {
        var buttons = Timeline.ValueAt(_changes, _chip.Nanoseconds);
        _keyBytes = [.. Enumerable.Range(0, 4).Select(n => ((buttons >> n) & 1) | (((buttons >> (n + 4)) & 1) << 4))];
        _keyBit = 0;
        _reading = true;
    }

    private void EndCommand()
    {
        var command = _command;
        _command = null;
        if (_reading)
        {
            _reading = false;
            _chipLow = false;
            Level();
            if (_keyBytes.Any(value => value != 0))
            {
                _log($"TM1638 keys {string.Join(' ', _keyBytes.Select(value => JsText.Hex(value)))}");
            }

            return;
        }

        if (command is not null && command.Bits != 0)
        {
            Once(string.Create(CultureInfo.InvariantCulture, $"STB high after {command.Bits} bits of a byte"));
        }

        var digits = Enumerable.Range(0, 8).Select(i => _memory[2 * i]).ToArray();
        var leds = string.Concat(Enumerable.Range(0, 8).Select(i => (_memory[(2 * i) + 1] & 1) != 0 ? '*' : '.'));
        var shown = $"|{Ht16k33.DigitsText(digits)}| LEDs {leds} " +
            (_on ? string.Create(CultureInfo.InvariantCulture, $"brightness {_brightness}") : "off");
        if (shown != _printed)
        {
            _log($"TM1638 {shown}");
            _printed = shown;
        }
    }

    // The bytes of a command so far, and the bits of the byte going on.
    private sealed class Command
    {
        public List<int> Bytes { get; } = [];

        public int Bits { get; set; }

        public int Value { get; set; }
    }

    // tm1638.mjs's /^([A-Za-z0-9]+),([A-Za-z0-9]+),([A-Za-z0-9]+)(?:=(.+))?$/: its '.' any char but JavaScript's line
    // terminators, its '$' the very end
    [GeneratedRegex(@"^([A-Za-z0-9]+),([A-Za-z0-9]+),([A-Za-z0-9]+)(?:=([^\n\r\u2028\u2029]+))?\z")]
    private static partial Regex OptionPattern();

    // a number of buttons: ASCII digits (JavaScript's \d), to the very end
    [GeneratedRegex(@"^[0-9]+\z")]
    private static partial Regex ButtonsPattern();

    [GeneratedRegex(@"^[A-Za-z]*[0-9]+\z")]
    private static partial Regex PinPattern();
}
