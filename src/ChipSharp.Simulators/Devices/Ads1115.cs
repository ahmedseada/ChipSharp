namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The Texas Instruments ADS1115 16-bit analog-to-digital converter on an I2C bus, at 0x48 to 0x4B (its ADDR pin to GND,
/// VDD, SDA or SCL), as its datasheet (SBAS444D, section 9) describes it and tools/rp2040-sim/devices/ads1115.mjs models
/// it:
/// <list type="bullet">
/// <item>four registers, chosen by the pointer register (the first byte of a write): the conversion register (0), the
/// config register (1), Lo_thresh (2) and Hi_thresh (3); 16 bits each, most significant byte first, a write's two bytes
/// after the pointer, a read's from the pointer last written (9.6.1)</item>
/// <item>config (9.6.3), 0x8583 at reset: OS (bit 15; written 1 in power-down, starts a single-shot conversion; read 0
/// while converting, 1 when not), MUX (14-12: AIN0-AIN1, AIN0-AIN3, AIN1-AIN3, AIN2-AIN3, then AIN0 to AIN3 against GND),
/// PGA (11-9: +-6.144, 4.096, 2.048, 1.024, 0.512, 0.256 V, and 0.256 V for 6 and 7), MODE (8: 1 single-shot and
/// power-down, 0 continuous), DR (7-5: 8, 16, 32, 64, 128, 250, 475, 860 samples a second), and the comparator's bits
/// (4-0), kept but not modelled (the ALERT/RDY pin is not either)</item>
/// <item>a conversion takes 1 / DR (the datasheet allows 10 % either way: 7.5); single-shot converts once, then powers
/// down (OS reads 1 again); continuous converts again every 1 / DR, the conversion register holding the latest, OS
/// reading 0 (always converting) (9.4.2)</item>
/// <item>the result (9.3.3, table 3): the input's voltage over the range's full scale, times 32768, rounded down, from
/// -32768 to 32767 (0x8000 to 0x7FFF): one step is FS / 32768, 125 uV at +-4.096 V</item>
/// </list>
/// The inputs' voltages come from --adc options, by the device's address and the channel: --adc 0x48:A0=1.25V, from the
/// start or from a time on (--adc 0x48:A1=0.6V@100ms, printed as it changes); 0 V unless given. A device beside it can
/// drive an input instead (<see cref="Source"/>: a programmer's supply measured through a divider), and the voltage is
/// then taken at each conversion's end. It prints a line of its own when a write changes what it converts, and when a
/// conversion is started while one is under way (the datasheet: OS then has no effect):
/// <code>
/// ADS1115 0x48 AIN0 against GND, +-4.096 V, 860 a second, single-shot
/// ADS1115 0x48 a conversion started while one was under way: no effect
/// </code>
/// </summary>
public sealed class Ads1115 : II2cDevice
{
    private const int ResetConfig = 0x8583, Os = 0x8000, SingleShot = 0x0100;

    private static readonly int[] Rates = [8, 16, 32, 64, 128, 250, 475, 860];
    private static readonly double[] Ranges = [6.144, 4.096, 2.048, 1.024, 0.512, 0.256, 0.256, 0.256];
    private static readonly (int Positive, int? Negative)[] Inputs =
        [(0, 1), (0, 3), (1, 3), (2, 3), (0, null), (1, null), (2, null), (3, null)];

    private readonly int _address;
    private readonly Action<string> _log;
    private readonly double[] _inputs = new double[4];
    private readonly Func<double>?[] _sources = new Func<double>?[4];
    private readonly int[] _registers = [0, ResetConfig, 0x8000, 0x7FFF];
    private readonly DeviceAlarm _alarm;
    private readonly List<byte> _bytes = []; // this write's bytes after its pointer
    private int _pointer;
    private bool _pointerTaken; // this write's pointer byte has come
    private bool _readHigh = true; // the next byte read is a register's high byte
    private bool _converting;
    private bool _continuous;
    private string? _shown;

    /// <summary>The converter at <paramref name="address"/>, its inputs those of <paramref name="analog"/> at that address.</summary>
    public Ads1115(int address, SimulatedChip chip, Action<string> log, IEnumerable<DeviceAnalogInput> analog)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(analog);
        _address = address;
        _log = log;
        // the conversions' alarm: not an input from outside, so it does not keep a program that has finished running
        _alarm = chip.CreateAlarm(Converted);
        _alarm.Signal = true;
        foreach (var option in analog.Where(option => option.Address == address))
        {
            if (option.AtMilliseconds is not { } at)
            {
                _inputs[option.Channel] = option.Volts;
                continue;
            }

            chip.CreateAlarm(() =>
            {
                _log($"input: ADS1115 0x{address:x} A{option.Channel} {JsText.Fixed(option.Volts, 3)} V");
                _inputs[option.Channel] = option.Volts;
            }).Schedule(at * 1e6);
        }
    }

    public string Name => "ADS1115";

    /// <summary>Has an input read what <paramref name="volts"/> gives at each conversion's end: a device beside it drives it.</summary>
    public void Source(int channel, Func<double> volts) => _sources[channel] = volts;

    /// <summary>A start (or a repeated start) addressed to it: it always answers.</summary>
    public bool Start(bool read)
    {
        _bytes.Clear();
        _readHigh = true;
        if (!read)
        {
            _pointerTaken = false; // a write's first byte is the pointer
        }

        return true;
    }

    public bool Write(byte value)
    {
        if (_bytes.Count == 0 && !_pointerTaken)
        {
            _pointer = value & 3;
            _pointerTaken = true;
            return true;
        }

        _bytes.Add(value);
        if (_bytes.Count == 2)
        {
            Store(_pointer, (_bytes[0] << 8) | _bytes[1]);
            _bytes.Clear();
        }

        return true;
    }

    public byte Read()
    {
        var value = Value(_pointer);
        var result = (byte)(_readHigh ? value >> 8 : value & 0xFF);
        _readHigh = !_readHigh;
        return result;
    }

    public void Stop()
    {
    }

    // OS reads 0 while a conversion is under way (always, in continuous mode)
    private int Value(int register) =>
        register != 1 ? _registers[register] : (_registers[1] & ~Os) | (_converting ? 0 : Os);

    private void Store(int register, int value)
    {
        if (register != 1)
        {
            if (register != 0)
            {
                _registers[register] = value; // the thresholds (the conversion register is read-only)
            }

            return;
        }

        _registers[1] = value & ~Os;
        var (positive, negative) = Inputs[(value >> 12) & 7];
        var single = (value & SingleShot) != 0;
        var shown = $"AIN{positive} against {(negative is { } other ? $"AIN{other}" : "GND")}, " +
            $"+-{JsText.Number(Ranges[(value >> 9) & 7])} V, {Rates[(value >> 5) & 7]} a second, " +
            $"{(single ? "single-shot" : "continuous")}";
        if (shown != _shown)
        {
            _log($"ADS1115 0x{_address:x} {shown}");
            _shown = shown;
        }

        if (!single)
        {
            // continuous: converting from now on, a result each period
            _continuous = true;
            _converting = true;
            _alarm.Cancel();
            _alarm.Schedule(Period());
        }
        else if (_continuous)
        {
            // back to single-shot: the conversion under way ends, then it powers down
            _continuous = false;
        }
        else if ((value & Os) != 0)
        {
            if (_converting)
            {
                _log($"ADS1115 0x{_address:x} a conversion started while one was under way: no effect");
            }
            else
            {
                _converting = true;
                _alarm.Schedule(Period());
            }
        }
    }

    private double Period() => 1e9 / Rates[(_registers[1] >> 5) & 7];

    private double Input(int channel) => _sources[channel]?.Invoke() ?? _inputs[channel];

    // A conversion ends: the result of what config says now.
    private void Converted()
    {
        var config = _registers[1];
        var (positive, negative) = Inputs[(config >> 12) & 7];
        var volts = Input(positive) - (negative is { } other ? Input(other) : 0);
        var code = Math.Floor((volts * 32768 / Ranges[(config >> 9) & 7]) + 1e-9);
        _registers[0] = (int)Math.Max(-32768, Math.Min(32767, code)) & 0xFFFF;
        if (_continuous)
        {
            _alarm.Schedule(Period());
        }
        else
        {
            _converting = false;
        }
    }
}
