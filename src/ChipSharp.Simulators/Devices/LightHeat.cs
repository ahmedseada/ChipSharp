using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Melexis's MLX90614 infrared thermometer (3901090614, Rev 021), at 0x5A, as tools/rp2040-sim/devices/light-heat.mjs models
/// it: SMBus words of the RAM (0x06 T_A, 0x07 T_OBJ1), the low byte first, then the PEC of the whole transfer, its address
/// bytes included. The datasheet's example, 0x3AF7 (28.75 C), and 0x3A1C (24.37 C) of its own; 0 until 325 ms after
/// power-up. mlx90614@badpec: every second word has a wrong PEC; mlx90614@flag: the object's error flag (bit 15) is set.
/// </summary>
public sealed class Mlx90614(int address, SimulatedChip chip, string? at) : II2cDevice
{
    private int _command;
    private readonly List<int> _reply = [];
    private int _words;
    private bool _chosen;

    public string Name => "MLX90614";

    public bool Start(bool read)
    {
        if (read)
        {
            var ready = chip.Nanoseconds >= 325 * 1e6;
            var word = !ready ? 0 : _command == 0x07 ? 0x3AF7 | (at == "flag" ? 0x8000 : 0) : _command == 0x06 ? 0x3A1C : 0;
            int[] bytes = [address << 1, _command, (address << 1) | 1, word & 0xFF, word >> 8];
            _reply.Clear();
            _reply.AddRange([bytes[3], bytes[4], Pec(bytes) ^ (at == "badpec" && _words++ % 2 == 1 ? 0x10 : 0)]);
        }

        _chosen = false;
        return true;
    }

    public bool Write(byte value)
    {
        if (_chosen)
        {
            return true; // it takes no write here: the driver sends none
        }

        _command = value;
        _chosen = true;
        return true;
    }

    public byte Read()
    {
        if (_reply.Count == 0)
        {
            return 0xFF;
        }

        var value = _reply[0];
        _reply.RemoveAt(0);
        return (byte)value;
    }

    public void Stop()
    {
    }

    // The SMBus PEC: the CRC-8 of x^8 + x^2 + x + 1.
    private static int Pec(IEnumerable<int> bytes)
    {
        var crc = 0;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x07) & 0xFF : crc << 1;
            }
        }

        return crc;
    }
}

/// <summary>
/// Vishay's VEML7700 light sensor (84286, Rev. 1.8, and its application note 84323), at 0x10, as
/// tools/rp2040-sim/devices/light-heat.mjs models it: 16-bit registers, the low byte first; ALS_CONF_0 (0x00) 0x0001 at
/// power-up; ALS (0x04) and WHITE (0x05) are renewed 2.5 ms and an integration time, 30 % longer than its name, after ALS_SD
/// goes 0, and keep the last before that (0 at first); the ID (0x07) 0xC481. The light is 1658 lx unless given
/// (veml7700@&lt;lux&gt;, up to 140000): the counts are what the application note's correction makes that of, so 5581 at a
/// gain of 1/4 and 100 ms, its example; 65535 at most; WHITE is 1.5 times ALS. It prints "VEML7700 gain 1/8, 100 ms".
/// </summary>
public sealed partial class Veml7700 : WordRegisterDevice
{
    private const double Ms = 1e6;
    private static readonly double[] Gains = [1, 2, 1 / 8.0, 1 / 4.0]; // ALS_GAIN
    private static readonly Dictionary<int, int> Times = new() { [12] = 25, [8] = 50, [0] = 100, [1] = 200, [2] = 400, [3] = 800 };

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly double _lux;
    private double? _since; // when it began to measure with the settings it has
    private int[] _last = [0, 0]; // ALS, WHITE as they were before
    private int? _before;

    public Veml7700(SimulatedChip chip, Action<string> log, string? at)
        : base("VEML7700")
    {
        _chip = chip;
        _log = log;
        _lux = at is null ? 1658.35 : ParseLux(at) ?? throw new ArgumentException($"'{at}' is no light.", nameof(at));
        Words[0x00] = 0x0001;
        Words[0x07] = 0xC481;
    }

    /// <summary>A light in lux as veml7700@ takes it, 0 to 140000; null for anything else (light-heat.mjs's parseLux).</summary>
    public static int? ParseLux(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return LuxPattern().IsMatch(text) && int.Parse(text, CultureInfo.InvariantCulture) <= 140_000
            ? int.Parse(text, CultureInfo.InvariantCulture) : null;
    }

    private int Time => Times.TryGetValue((Words[0x00] >> 6) & 15, out var time) ? time : 100;

    // Its bytes go the other way round than the other word devices': the low one first.
    public override byte Read()
    {
        var word = Value(Pointer);
        return (byte)(Index++ % 2 == 0 ? word & 0xFF : word >> 8);
    }

    protected override bool Writable(int register)
    {
        _before = Words[register];
        return register <= 0x03;
    }

    protected override void Written(int register, int word)
    {
        var swapped = ((word & 0xFF) << 8) | (word >> 8);
        Words[register] = (ushort)(_before ?? 0); // the settings the data were measured with, for Value below
        if (register == 0x00)
        {
            _last = [Value(0x04), Value(0x05)];
            _since = (swapped & 1) == 0 ? _chip.Nanoseconds : null;
            Words[0x00] = (ushort)swapped;
            _log($"VEML7700 {((swapped & 1) != 0 ? "shut down" : $"gain {(new[] { "1", "2", "1/8", "1/4" })[(swapped >> 11) & 3]}, {Time} ms")}");
        }
        else
        {
            Words[register] = (ushort)swapped;
        }
    }

    protected override int Value(int register)
    {
        if (register is not 0x04 and not 0x05)
        {
            return Words[register];
        }

        if (_since is not { } since || _chip.Nanoseconds - since < (2.5 + Time * 1.3) * Ms)
        {
            return _last[register - 0x04];
        }

        var gain = Gains[(Words[0x00] >> 11) & 3];
        var step = 0.0042 * 2 * 800 / gain / Time;
        var seen = gain < 1 ? Uncorrected(_lux) : _lux;
        return (int)Math.Min(65_535, JsText.Round(seen / step * (register == 0x05 ? 1.5 : 1)));
    }

    // The application note's correction of a light beyond 1000 lx (Fig. 9), and the sensor's own value for a true one. V8's
    // x ** 2 is x * x; its x ** 3 and x ** 4 (fdlibm's pow) and .NET's Math.Pow differ in the last bit now and then, which
    // moves Uncorrected's last bit for about 6 % of the lux values, but no count: every veml7700@<lux> (0 to 140000) and
    // the default, at both gains below 1 and every integration time, gives the same ALS and WHITE as light-heat.mjs.
    private static double Corrected(double x) =>
        6.0135e-13 * Math.Pow(x, 4) - 9.3924e-9 * Math.Pow(x, 3) + 8.1488e-5 * (x * x) + 1.0023 * x;

    internal static double Uncorrected(double lux)
    {
        var low = 0.0;
        var high = 24_100.0;
        for (var i = 0; i < 60; i++)
        {
            var middle = (low + high) / 2;
            (low, high) = Corrected(middle) < lux ? (middle, high) : (low, middle);
        }

        return low;
    }

    [GeneratedRegex(@"^[0-9]{1,6}\z")]
    private static partial Regex LuxPattern();
}

/// <summary>
/// Lite-On's LTR-390UV light and UV sensor (DS86-2015-0004, V1.1), at 0x53, as tools/rp2040-sim/devices/light-heat.mjs
/// models it: MAIN_CTRL (0x00), the rate and resolution (0x04), the gain (0x05), PART_ID (0x06) 0xB2, MAIN_STATUS (0x07: bit
/// 5 after power-up, bit 3 with new data; reading it clears both), the light at 0x0D and the UV at 0x10, 20 bits, the low
/// byte first. A measurement begins 10 ms after MAIN_CTRL turns the sensor on and takes its conversion time, a fifth
/// longer; the next begins a period after it did. Turned off, it ends the one that runs and has its data then (section
/// 8.1). A light of 200 lx and a UV index of 5.5, or ltr390@&lt;lux&gt;:&lt;UV index in hundredths&gt;. It prints
/// "LTR390 0x53 UV, 20 bits, gain 18".
/// </summary>
public sealed partial class Ltr390 : RegisterDevice
{
    private const double Ms = 1e6;
    private static readonly int[] LtrGains = [1, 3, 6, 9, 18];
    private static readonly int[] LtrBits = [20, 19, 18, 17, 16, 13];
    private static readonly double[] LtrConversions = [400, 200, 100, 50, 25, 12.5]; // milliseconds
    private static readonly int[] LtrPeriods = [25, 50, 100, 200, 500, 1000, 2000, 2000];

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly (double Lux, double Uvi) _sun;
    private int _status = 0x20;
    private Measurement? _running; // the measurement that runs

    public Ltr390(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("LTR390")
    {
        _chip = chip;
        _log = text => log($"LTR390 0x{JsText.Hex(address, 1)} {text}");
        _sun = at is null ? (200, 5.5) : ParseSun(at) ?? throw new ArgumentException($"'{at}' is no light.", nameof(at));
        Registers[0x04] = 0x22;
        Registers[0x05] = 0x01;
        Registers[0x06] = 0xB2;
    }

    /// <summary>"200:550": a light in lux and a UV index in hundredths, as ltr390@ takes them; null for anything else (parseSun).</summary>
    public static (double Lux, double Uvi)? ParseSun(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = SunPattern().Match(text);
        return match.Success
            ? (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) / 100.0)
            : null;
    }

    private int Resolution => Math.Min(5, (Registers[0x04] >> 4) & 7);

    private int Gain => LtrGains[Math.Min(4, Registers[0x05] & 7)];

    private void Begin(double at)
    {
        var uv = (Registers[0x00] & 0x08) != 0;
        var resolution = Resolution;
        var gain = Gain;
        var factor = Math.Pow(2, LtrBits[resolution] - 18); // the counts double with each bit, as the integration time does
        var counts = uv ? _sun.Uvi * 2300 * gain * factor / 18 / 4 : _sun.Lux * gain * factor / 0.6;
        var conversion = LtrConversions[resolution] * 1.2;
        var period = Math.Max(LtrPeriods[Registers[0x04] & 7], conversion);
        _running = new Measurement(uv, at, at + conversion * Ms, at + period * Ms,
            (int)Math.Min(Math.Pow(2, LtrBits[resolution]) - 1, JsText.Round(counts)));
    }

    // Ends every measurement whose time has come.
    private void Update()
    {
        while (_running is { } running && _chip.Nanoseconds >= running.Ends)
        {
            var at = running.Uv ? 0x10 : 0x0D;
            Registers[at] = (byte)(running.Counts & 0xFF);
            Registers[at + 1] = (byte)((running.Counts >> 8) & 0xFF);
            Registers[at + 2] = (byte)(running.Counts >> 16);
            _status |= 0x08;
            _running = null;
            if ((Registers[0x00] & 0x02) != 0)
            {
                Begin(running.Next);
            }
        }
    }

    public override bool Start(bool read)
    {
        Update();
        return base.Start(read);
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x00)
        {
            if ((value & 0x02) != 0)
            {
                Begin(_chip.Nanoseconds + 10 * Ms);
                _log($"{((value & 0x08) != 0 ? "UV" : "light")}, {LtrBits[Resolution]} bits, gain {Gain}");
            }
            else if (_running is { } running && running.Begins > _chip.Nanoseconds)
            {
                _running = null; // it had not begun yet
            }
        }
    }

    protected override byte Value(int register)
    {
        if (register == 0x07)
        {
            var status = _status;
            _status = 0;
            return (byte)status;
        }

        return Registers[register];
    }

    private sealed record Measurement(bool Uv, double Begins, double Ends, double Next, int Counts);

    [GeneratedRegex(@"^([0-9]{1,6}):([0-9]{1,4})\z")]
    private static partial Regex SunPattern();
}
