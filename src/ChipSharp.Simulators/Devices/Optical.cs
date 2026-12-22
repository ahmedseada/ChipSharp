using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// ams's TCS34725 colour sensor (TAOS135), at 0x29, as tools/rp2040-sim/devices/optical.mjs models it: each transfer's
/// first byte is the command (bit 7 set; bits 6:5 01 for registers one after another, 00 for the same one again; bits
/// 4:0 the register); ENABLE (0x00: PON bit 0, AEN bit 1), ATIME (0x01), CONTROL (0x0F), the id (0x12, 0x44), STATUS
/// (0x13: AVALID, bit 0, once an integration of (256 - ATIME) x 2.4 ms has ended since AEN), and clear, red, green, blue
/// at 0x14 to 0x1B, least significant byte first: 2400, 1200, 600, 300 (an orange light: (127, 63, 31)). It prints
/// "TCS34725 0x29 on, 50.4 ms, gain 4x".
/// </summary>
public sealed class Tcs34725 : II2cDevice
{
    private static readonly int[] Gains = [1, 4, 16, 60];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly byte[] _registers = new byte[32];
    private int _pointer;
    private bool _increment = true;
    private bool _chosen;
    private double? _convertingSince;
    private string? _shown;

    public Tcs34725(int address, SimulatedChip chip, Action<string> log)
    {
        _address = address;
        _chip = chip;
        _log = log;
        _registers[0x12] = 0x44;
        _registers[0x01] = 0xFF;
    }

    public string Name => "TCS34725";

    public bool Start(bool read)
    {
        if (!read)
        {
            _chosen = false;
        }

        return true;
    }

    public bool Write(byte value)
    {
        if (!_chosen)
        {
            if ((value & 0x80) == 0)
            {
                return false; // not a command
            }

            _pointer = value & 0x1F;
            _increment = ((value >> 5) & 3) == 1;
            _chosen = true;
            return true;
        }

        _registers[_pointer] = value;
        if (_pointer == 0x00)
        {
            var on = (value & 0x03) == 0x03;
            _convertingSince = on ? _convertingSince ?? _chip.Nanoseconds : null;
        }

        Advance();
        return true;
    }

    public byte Read()
    {
        var value = Value(_pointer);
        Advance();
        return value;
    }

    public void Stop()
    {
        var enable = _registers[0x00];
        var shown = (enable & 0x03) == 0x03
            ? $"on, {JsText.Fixed((256 - _registers[0x01]) * 2.4, 1)} ms, gain {Gains[_registers[0x0F] & 3]}x"
            : (enable & 0x01) != 0 ? "powered, converters off" : "asleep";
        if (shown != _shown && (_shown is not null || enable != 0))
        {
            _log($"TCS34725 0x{_address:x} {shown}");
        }

        _shown = shown;
    }

    private void Advance()
    {
        if (_increment)
        {
            _pointer = (_pointer + 1) & 0x1F;
        }
    }

    private byte Value(int register)
    {
        if (register == 0x13)
        {
            var valid = _convertingSince is { } since && _chip.Nanoseconds - since >= (256 - _registers[0x01]) * 2.4e6;
            return (byte)(valid ? 0x01 : 0x00);
        }

        if (register is >= 0x14 and <= 0x1B)
        {
            var word = new[] { 2400, 1200, 600, 300 }[(register - 0x14) >> 1];
            return (byte)((register & 1) != 0 ? word >> 8 : word & 0xFF);
        }

        return _registers[register];
    }
}

/// <summary>
/// Broadcom's APDS-9960 colour, proximity and gesture sensor (AV02-4191EN), at 0x39, as
/// tools/rp2040-sim/devices/optical.mjs models it: the id (0x92, 0xAB); ENABLE (0x80); STATUS (0x93: AVALID and PVALID
/// once PON and AEN, PEN are on and a cycle of (256 - ATIME) x 2.78 ms has ended); clear, red, green, blue at 0x94 to
/// 0x9B, least significant byte first: the same 2400, 1200, 600, 300; the proximity (0x9C) 42. Reading the counts clears
/// AVALID, reading the proximity PVALID, until the next cycle ends. apds9960@up, @down, @left or @right: a hand that
/// swipes over it that way once a second, 0.5 s after GEN is on, for 0.3 s, as the datasheet's figure 11 draws it (the
/// photodiode opposite to the motion sees more of it as it enters, less as it leaves; 8 counts with nothing there). PDATA
/// is then the four together / 2; GMODE (0xAB bit 0) is set when it reaches GPENTH (0xA0), a dataset (U, D, L, R from
/// 0xFC) goes into the FIFO every 1.4 ms + GWTIME (0xA3), GFLVL (0xAE) counts them, 32 at most (the newest are lost), and
/// GMODE is clear again once all four are below GEXTH (0xA1) as often as GEXPERS (0xA2) says. No swipe unless one is
/// given: GFLVL reads 0. It prints "APDS-9960 0x39 colour, proximity, wait".
/// </summary>
public sealed class Apds9960 : RegisterDevice
{
    private static readonly double[] Waits = [0, 2.8, 5.6, 8.4, 14, 22.4, 30.8, 39.2]; // GWTIME, milliseconds
    private static readonly int[] Exits = [1, 2, 4, 7]; // GEXPERS

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly string? _swipe;
    private readonly List<int[]> _fifo = []; // datasets of four bytes
    private bool _gestureMode;
    private int _below; // the datasets below GEXTH running
    private double _lookedAt; // the time up to which the gesture engine has run
    private double _colourRead; // the cycles ended when the counts, or the proximity, were last read
    private double _proximityRead;
    private double? _since;

    public Apds9960(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("APDS-9960")
    {
        _swipe = at is null ? null : ParseSwipe(at);
        _address = address;
        _chip = chip;
        _log = log;
        Registers[0x81] = 0xFF;
        Registers[0x90] = 0x01;
    }

    /// <summary>Which way a hand swipes, for apds9960@&lt;way&gt;: up, down, left or right; null for anything else.</summary>
    public static string? ParseSwipe(string text) => text is "up" or "down" or "left" or "right" ? text : null;

    public override byte Read()
    {
        RunGestures();
        if (Pointer < 0xFC)
        {
            return base.Read();
        }

        // the FIFO's oldest dataset, gone once its last byte is read; then its first byte again
        var value = _fifo.Count > 0 ? (byte)_fifo[0][Pointer - 0xFC] : (byte)0;
        if (Pointer == 0xFF && _fifo.Count > 0)
        {
            _fifo.RemoveAt(0);
        }

        Pointer = Pointer == 0xFF ? 0xFC : Pointer + 1;
        return value;
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0xAB)
        {
            if ((value & 0x04) != 0)
            {
                _fifo.Clear();
                Registers[0xAB] &= unchecked((byte)~0x04);
            }

            _gestureMode = (value & 0x01) != 0;
        }

        if (register != 0x80)
        {
            return;
        }

        _colourRead = 0;
        _proximityRead = 0;
        _lookedAt = _chip.Nanoseconds;
        var names = new[] { (0x02, "colour"), (0x04, "proximity"), (0x08, "wait"), (0x40, "gestures") }
            .Where(entry => (value & 0x01) != 0 && (value & entry.Item1) != 0).Select(entry => entry.Item2).ToList();
        _since = (value & 0x01) != 0 ? _chip.Nanoseconds : null;
        _log($"APDS-9960 0x{_address:x} {(names.Count > 0 ? string.Join(", ", names) : "off")}");
    }

    protected override byte Value(int register)
    {
        var enable = Registers[0x80];
        var cycles = Cycles();
        var cycled = cycles > 0;
        switch (register)
        {
            case 0x92:
                return 0xAB;
            case 0x93:
                return (byte)(((enable & 0x02) != 0 && cycles > _colourRead ? 0x01 : 0) |
                    ((enable & 0x04) != 0 && cycles > _proximityRead ? 0x02 : 0));
            case 0x9C:
                _proximityRead = cycles;
                return (byte)(cycled && (enable & 0x04) != 0 ? ProximityAt(_chip.Nanoseconds) : 0);
            case 0xAB:
                return (byte)((Registers[0xAB] & 0xFE) | (_gestureMode ? 1 : 0));
            case 0xAE:
                return (byte)_fifo.Count;
            case 0xAF:
                return (byte)(_fifo.Count > 0 ? 1 : 0);
            default:
                if (register is >= 0x94 and <= 0x9B)
                {
                    _colourRead = cycles;
                    if (!cycled || (enable & 0x02) == 0)
                    {
                        return 0;
                    }

                    var word = new[] { 2400, 1200, 600, 300 }[(register - 0x94) >> 1];
                    return (byte)((register & 1) != 0 ? word >> 8 : word & 0xFF);
                }

                return Registers[register];
        }
    }

    // The four photodiodes' counts at a time, with a hand coming by or nothing there.
    private int[] Photodiodes(double nanoseconds)
    {
        var seconds = _since is { } since ? ((nanoseconds - since) / 1e9) - 0.5 : 0;
        var place = seconds < 0 ? -9 : (seconds % 1 / 0.3 * 4) - 2; // the hand's place along its way: -2 to 2 over the sensor
        int Sees(double centre)
        {
            var distance = (place - centre) / 0.8;
            return (int)JsText.Round(8 + (90 * Math.Exp(-(distance * distance))));
        }

        var (first, last, side) = (Sees(-0.25), Sees(0.25), Sees(0));
        return _swipe switch
        {
            "down" => [first, last, side, side],
            "up" => [last, first, side, side],
            "right" => [side, side, first, last],
            "left" => [side, side, last, first],
            _ => [8, 8, 8, 8],
        };
    }

    private int ProximityAt(double nanoseconds) => _swipe is null ? 42 : Math.Min(Photodiodes(nanoseconds).Sum() >> 1, 255);

    // Runs the gesture engine up to now, a dataset at a time.
    private void RunGestures()
    {
        if (_swipe is null || _since is null || (Registers[0x80] & 0x44) != 0x44)
        {
            _lookedAt = _chip.Nanoseconds;
            return;
        }

        var step = (1.4 + Waits[Registers[0xA3] & 7]) * 1e6;
        for (; _lookedAt + step <= _chip.Nanoseconds; _lookedAt += step)
        {
            var counts = Photodiodes(_lookedAt + step);
            if (!_gestureMode)
            {
                _gestureMode = ProximityAt(_lookedAt + step) >= Registers[0xA0];
                _below = 0;
                continue;
            }

            if (_fifo.Count < 32)
            {
                _fifo.Add(counts);
            }

            _below = counts.All(count => count < Registers[0xA1]) ? _below + 1 : 0;
            _gestureMode = _below < Exits[Registers[0xA2] & 3];
        }
    }

    // The colour and proximity cycles ended since the chip was turned on.
    private double Cycles() => _since is not { } since ? 0
        : Math.Floor((_chip.Nanoseconds - since - 7e6) / (((256 - Registers[0x81]) * 2.78e6) + 3.5e6));
}

/// <summary>
/// Maxim's MAX30102 pulse oximeter (19-7740), at 0x57, as tools/rp2040-sim/devices/optical.mjs models it: the part id
/// (0xFF, 0x15); MODE (0x09: RESET bit 6, which clears itself; MODE bits 2:0); the FIFO's pointers (0x04 to 0x06) and
/// data (0x07, which does not move the register pointer: six bytes a sample in SpO2 mode, the red LED's then the
/// infrared's, 18 bits each); the sample rate (0x0A's SPO2_SR) / the samples averaged (0x08's SMP_AVE) samples a second,
/// 32 kept: a full FIFO loses the new ones, which the overflow counter counts until a sample is read (without rollover),
/// or goes on round over the oldest (with it: the pointers of a full one are an empty one's); a finger with a pulse:
/// infrared 120000 - 1500 sin(2 pi f t), red 90000 - 1000 sin(...), f the pulse's rate (max30102@&lt;beats a minute&gt;, 72
/// unless given); the die temperature (0x1F, 0x20) -3.75 C (-4 and 4 sixteenths), ready 29 ms after 0x21's TEMP_EN is
/// written, which then reads 0 again. It prints "MAX30102 0x57 SpO2, 100 samples a second, 7.0 mA".
/// </summary>
public sealed partial class Max30102 : RegisterDevice
{
    private static readonly int[] Rates = [50, 100, 200, 400, 800, 1000, 1600, 3200];
    private static readonly int[] Averages = [1, 2, 4, 8, 16, 32, 32, 32];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly int _bpm;
    private double _produced; // the samples made since _baseNanoseconds
    private double _baseNanoseconds;
    private long _putIn; // the samples put in the FIFO so far
    private long _takenOut; // the samples taken out
    private int _overflow;
    private int _byteOfSample;
    private int[] _sampleBytes = [];
    private double? _temperatureAt; // when the die's temperature will be ready

    public Max30102(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("MAX30102")
    {
        _address = address;
        _chip = chip;
        _log = log;
        _bpm = at is null ? 72 : ParseRate(at) ?? throw new ArgumentException($"'{at}' is no pulse.", nameof(at));
        Reset();
    }

    /// <summary>What follows '@' in --i2c 0:0x57=max30102@&lt;this&gt;: beats a minute, 30 to 240; null for anything else.</summary>
    public static int? ParseRate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return DigitsPattern().IsMatch(text) && text.TrimStart('0').Length <= 3 && int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) is var rate &&
            rate is >= 30 and <= 240 ? rate : null;
    }

    public override bool Write(byte value)
    {
        if (Chosen)
        {
            CatchUp();
        }

        return base.Write(value);
    }

    public override byte Read()
    {
        CatchUp();
        if (_temperatureAt is { } at && _chip.Nanoseconds >= at)
        {
            _temperatureAt = null;
            Registers[0x1F] = 0xFC;
            Registers[0x20] = 4;
            Registers[0x21] = 0;
            Registers[0x01] |= 0x02;
        }

        if (Pointer != 0x07)
        {
            var value = Value(Pointer);
            if (Pointer == 0x01)
            {
                Registers[0x01] = 0; // read clears the interrupt status
            }

            Pointer = (Pointer + 1) & 0xFF;
            return value;
        }

        // FIFO_DATA: the pointer stays; six bytes a sample
        if (_byteOfSample == 0)
        {
            if (_putIn == _takenOut)
            {
                return 0;
            }

            var (red, infrared) = Sample(_takenOut);
            _sampleBytes = [red >> 16, (red >> 8) & 0xFF, red & 0xFF, infrared >> 16, (infrared >> 8) & 0xFF, infrared & 0xFF];
        }

        var data = (byte)_sampleBytes[_byteOfSample];
        _byteOfSample++;
        if (_byteOfSample == 6)
        {
            _byteOfSample = 0;
            _takenOut++;
            _overflow = 0; // a sample read out resets it
        }

        return data;
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x09)
        {
            if ((value & 0x40) != 0)
            {
                Reset();
                return;
            }

            _baseNanoseconds = _chip.Nanoseconds;
            _produced = 0;
        }
        else if (register is >= 0x04 and <= 0x06)
        {
            // the pointers written (0 by a program): the FIFO empty from now on
            _putIn = Registers[0x04];
            _takenOut = Registers[0x06];
            _overflow = Registers[0x05];
            _baseNanoseconds = _chip.Nanoseconds;
            _produced = 0;
            _byteOfSample = 0;
        }
        else if (register == 0x21 && (value & 0x01) != 0)
        {
            _temperatureAt = _chip.Nanoseconds + 29e6;
        }
        else if (register == 0x0D)
        {
            var rate = Rate();
            _log($"MAX30102 0x{_address:x} {((Registers[0x09] & 7) == 3 ? "SpO2" : "heart rate")}, {JsText.Number(rate)} samples a second, " +
                $"{JsText.Fixed(Registers[0x0C] * 0.2, 1)} mA");
        }
    }

    protected override byte Value(int register) => register switch
    {
        0x04 => (byte)(_putIn & 31),
        0x05 => (byte)_overflow,
        0x06 => (byte)(_takenOut & 31),
        0x09 => (byte)(Registers[0x09] & ~0x40),
        _ => Registers[register],
    };

    private void Reset()
    {
        Array.Clear(Registers);
        Registers[0xFE] = 0x03;
        Registers[0xFF] = 0x15;
        _produced = 0;
        _baseNanoseconds = _chip.Nanoseconds;
        _putIn = 0;
        _takenOut = 0;
        _overflow = 0;
        _byteOfSample = 0;
        _sampleBytes = [];
        _temperatureAt = null;
    }

    // The samples a second the FIFO gets, 0 unless in SpO2 or heart-rate mode.
    private double Rate()
    {
        var mode = Registers[0x09] & 0x07;
        if ((Registers[0x09] & 0x80) != 0 || (mode != 2 && mode != 3))
        {
            return 0;
        }

        return Rates[(Registers[0x0A] >> 2) & 7] / (double)Averages[Registers[0x08] >> 5];
    }

    // Puts in the FIFO the samples made since the last look.
    private void CatchUp()
    {
        var rate = Rate();
        if (rate == 0)
        {
            _baseNanoseconds = _chip.Nanoseconds;
            _produced = 0;
            return;
        }

        var due = Math.Floor((_chip.Nanoseconds - _baseNanoseconds) * rate / 1e9);
        for (; _produced < due; _produced++)
        {
            if (_putIn - _takenOut >= 32)
            {
                if ((Registers[0x08] & 0x10) != 0)
                {
                    _takenOut++; // rollover: the oldest goes
                }
                else
                {
                    _overflow = Math.Min(_overflow + 1, 31);
                    continue;
                }
            }

            _putIn++;
        }
    }

    // The red and infrared of sample n, from the start of sampling.
    private (int Red, int Infrared) Sample(long n)
    {
        var rate = Rate() is var r && r != 0 ? r : 100;
        var phase = 2 * Math.PI * (_bpm / 60.0) * (n / rate);
        return ((int)JsText.Round(90000 - (1000 * Math.Sin(phase))), (int)JsText.Round(120000 - (1500 * Math.Sin(phase))));
    }

    [GeneratedRegex(@"^\d+\z")]
    private static partial Regex DigitsPattern();
}

/// <summary>
/// ST's VL53L0X distance sensor, at 0x29, as ST's API uses its registers and tools/rp2040-sim/devices/optical.mjs models
/// it: its pages (0xFF chooses one; each its own registers); the model id (0xC0) 0xEE; the stop variable (0x91 on page 1)
/// 0x3C; the SPAD information on page 7 (0x83 reads 0x10 once written 0, 0x92 reads 0x85: five aperture SPADs) and the
/// SPAD map at 0xB0 (all set); SYSRANGE_START (0x00 on page 0: bit 0 starts a measurement and reads 0 again at once);
/// RESULT_INTERRUPT_STATUS (0x13: 0x04 once a measurement has ended, 1 ms for a calibration (SYSTEM_SEQUENCE_CONFIG 0x01
/// or 0x02), 33 ms for a range; SYSTEM_INTERRUPT_CLEAR, 0x0B, clears it); the result (0x14: range status 11 shifted left
/// 3; 0x1E and 0x1F the range, most significant byte first): vl53l0x@&lt;mm&gt; (291 unless given), or vl53l0x@none (8190 mm,
/// status 4). It prints "VL53L0X 0x29 range: sequence e8, final range timeout 02 90" (what ST's API works out for 33 ms).
/// </summary>
public sealed partial class Vl53l0x : II2cDevice
{
    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly (int Millimeters, int Status) _range;
    private readonly Dictionary<int, byte[]> _pages = [];
    private int _page;
    private int _pointer;
    private bool _chosen;
    private double? _doneAt;
    private int _interrupt;
    private bool _strobed;

    public Vl53l0x(int address, SimulatedChip chip, Action<string> log, string? at)
    {
        _address = address;
        _chip = chip;
        _log = log;
        _range = at is null ? (291, 11) : ParseRange(at) ?? throw new ArgumentException($"'{at}' is no range.", nameof(at));
        RegistersOf(0).AsSpan(0xB0, 6).Fill(0xFF);
        RegistersOf(0)[0xC0] = 0xEE;
        RegistersOf(1)[0x91] = 0x3C;
    }

    public string Name => "VL53L0X";

    /// <summary>What follows '@' in --i2c 0:0x29=vl53l0x@&lt;this&gt;: millimetres (0 to 2000), or none; null for anything else.</summary>
    public static (int Millimeters, int Status)? ParseRange(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == "none")
        {
            return (8190, 4);
        }

        return DigitsPattern().IsMatch(text) && text.TrimStart('0').Length <= 4 && int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) is var millimeters &&
            millimeters <= 2000 ? (millimeters, 11) : null;
    }

    public bool Start(bool read)
    {
        if (!read)
        {
            _chosen = false;
        }

        return true;
    }

    public bool Write(byte value)
    {
        if (!_chosen)
        {
            _pointer = value;
            _chosen = true;
            return true;
        }

        var register = _pointer;
        _pointer = (_pointer + 1) & 0xFF;
        if (register == 0xFF)
        {
            _page = value;
            return true;
        }

        RegistersOf(_page)[register] = value;
        if (_page == 7 && register == 0x83)
        {
            _strobed = value == 0;
        }
        else if (_page == 0 && register == 0x00 && (value & 0x01) != 0)
        {
            var page0 = RegistersOf(0);
            var sequence = page0[0x01];
            var calibration = sequence is 0x01 or 0x02;
            if (!calibration)
            {
                _log($"VL53L0X 0x{_address:x} range: sequence {JsText.Hex(sequence)}, final range timeout {JsText.Hex(page0[0x71])} " +
                    JsText.Hex(page0[0x72]));
            }

            _doneAt = _chip.Nanoseconds + (calibration ? 1e6 : 33e6);
        }
        else if (_page == 0 && register == 0x0B && (value & 0x01) != 0)
        {
            _interrupt = 0;
            _doneAt = null;
        }

        return true;
    }

    public byte Read()
    {
        var register = _pointer;
        _pointer = (_pointer + 1) & 0xFF;
        if (register == 0xFF)
        {
            return (byte)_page;
        }

        if (_page == 7 && register == 0x83)
        {
            return _strobed ? (byte)0x10 : RegistersOf(7)[0x83];
        }

        if (_page == 7 && register == 0x92)
        {
            return 0x85;
        }

        if (_page != 0)
        {
            return RegistersOf(_page)[register];
        }

        var registers = RegistersOf(0);
        if (_doneAt is { } done && _chip.Nanoseconds >= done)
        {
            _interrupt = 0x04;
        }

        return register switch
        {
            0x00 => (byte)(registers[0x00] & ~0x01),
            0x13 => (byte)_interrupt,
            0x14 => (byte)(_range.Status << 3),
            0x1E => (byte)(_range.Millimeters >> 8),
            0x1F => (byte)_range.Millimeters,
            _ => registers[register],
        };
    }

    public void Stop()
    {
    }

    private byte[] RegistersOf(int page)
    {
        if (!_pages.TryGetValue(page, out var registers))
        {
            _pages[page] = registers = new byte[256];
        }

        return registers;
    }

    [GeneratedRegex(@"^\d+\z")]
    private static partial Regex DigitsPattern();
}
