namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A device of Sensirion's 16-bit commands, as tools/rp2040-sim/devices/air.mjs's SensirionDevice: it hands each whole
/// command, with its words (each with its CRC), to <see cref="Command"/>, and gives the answer's words, each with its CRC,
/// once it is no longer busy. A start while it is busy, or a read with no answer, gets no answer (NACK); an answer is read
/// once; a word whose CRC is wrong is not taken, and said so.
/// </summary>
public abstract class SensirionDevice : II2cDevice
{
    /// <summary>A millisecond, in nanoseconds.</summary>
    protected const double Ms = 1e6;

    private readonly Action<string> _log;
    private List<byte> _bytes = []; // this write's bytes
    private List<byte> _reply = []; // the answer's bytes, each word's CRC after it
    private int _index;
    private bool _reading;

    protected SensirionDevice(string name, SimulatedChip chip, Action<string> log)
    {
        Name = name;
        Chip = chip;
        _log = log;
    }

    public string Name { get; }

    protected SimulatedChip Chip { get; }

    /// <summary>Until when it is busy, in simulated nanoseconds: no answer meanwhile.</summary>
    protected double BusyUntil { get; set; }

    /// <summary>Whether the reply's last CRC is sent wrong.</summary>
    protected bool Spoil { get; set; }

    public bool Start(bool read)
    {
        if (Chip.Nanoseconds < BusyUntil || (read && _reply.Count == 0))
        {
            return false;
        }

        _reading = read;
        if (read)
        {
            _index = 0;
        }
        else
        {
            _bytes = [];
        }

        return true;
    }

    public bool Write(byte value)
    {
        _bytes.Add(value);
        if (_bytes.Count == 2 && !Accepts((_bytes[0] << 8) | _bytes[1]))
        {
            _bytes = [];
            return false;
        }

        return true;
    }

    public byte Read()
    {
        var at = _index++;
        return at < _reply.Count ? _reply[at] : (byte)0xFF;
    }

    public void Stop()
    {
        if (_reading)
        {
            _reply = []; // an answer is read once
            _reading = false;
            return;
        }

        if (_bytes.Count >= 2)
        {
            var words = new List<int>();
            for (var i = 2; i + 2 < _bytes.Count; i += 3)
            {
                if (WordRegisterDevice.SensirionCrc(_bytes[i], _bytes[i + 1]) != _bytes[i + 2])
                {
                    Log($"does not take a word with a wrong CRC: {JsText.Bytes(_bytes)}");
                    _bytes = [];
                    return;
                }

                words.Add((_bytes[i] << 8) | _bytes[i + 1]);
            }

            var code = (_bytes[0] << 8) | _bytes[1];
            _bytes = [];
            _reply = [];
            Command(code, words);
        }
    }

    /// <summary>Prints a line of the device's: "SCD4x measuring every 5 s".</summary>
    protected void Log(string text) => _log($"{Name} {text}");

    /// <summary>Whether it takes the command (when its second byte comes); false: it refuses that byte.</summary>
    protected virtual bool Accepts(int code) => true;

    /// <summary>A whole command, with the words after it.</summary>
    protected abstract void Command(int code, IReadOnlyList<int> words);

    /// <summary>Answers with the words after so many milliseconds, busy meanwhile; a word missing (JavaScript's undefined) is sent as 0.</summary>
    protected void Answer(double milliseconds, params int?[] words)
    {
        BusyUntil = Chip.Nanoseconds + milliseconds * Ms;
        _reply = [];
        foreach (var word in words)
        {
            // undefined >> 8 and undefined & 0xff are 0 in JavaScript
            var high = (byte)((word ?? 0) >> 8);
            var low = (byte)((word ?? 0) & 0xFF);
            _reply.AddRange([high, low, WordRegisterDevice.SensirionCrc(high, low)]);
        }

        if (Spoil && _reply.Count > 0)
        {
            _reply[^1] ^= 0x01;
        }
    }

    /// <summary>A word of the command's as a template string writes it: the number, or "undefined" when it is not there.</summary>
    protected static string Text(IReadOnlyList<int> words, int index) =>
        index < words.Count ? JsText.Number(words[index]) : "undefined";
}

/// <summary>
/// Sensirion's SCD4x CO2 sensor (Version 1.7, April 2025), at 0x62, as tools/rp2040-sim/devices/air.mjs models it: 16-bit
/// commands, each 16-bit word with its CRC. It answers 30 ms after power-up (table 7) and 500 ms after
/// stop_periodic_measurement; an answer is there 1 ms after its command (table 9). Measuring (0x21B1 every 5 s, 0x21AC
/// every 30 s) it takes only the commands table 9 allows then. get_data_ready_status (0xE4B8) reads 0x8000 with nothing
/// new and 0x8006 with a measurement; read_measurement (0xEC05) empties the buffer, and gets no answer from an empty one
/// (3.6.2). The datasheet's example: 500 ppm, 25 C (0x6667), 37 % (0x5EB9). perform_forced_recalibration (0x362F) gives,
/// 400 ms later, target - 500 + 0x8000, and measures the target from then on, or 0xFFFF when it has not measured for 3
/// minutes (3.8.1). scd4x@fast: its 5 s are 0.1 s, its 30 s 0.6 s and its 3 minutes 3.6 s; scd4x@badcrc: every second
/// measurement has a CRC that is wrong. It prints "SCD4x measuring every 5 s", "SCD4x altitude 1950 m".
/// </summary>
public sealed class Scd4x : SensirionDevice
{
    private static readonly int[] WhileMeasuring = [0xEC05, 0x3F86, 0xE000, 0xE4B8];

    private readonly string? _option;
    private readonly double _scale;
    private double _period; // measuring this often, in nanoseconds; 0: idle
    private double _since;
    private double _taken; // the measurements read, as their number since the start
    private double _ranFor; // how long the last run was
    private int? _ppm = 500; // null: what a recalibration without its word leaves (JavaScript's undefined)
    private int _reads;

    public Scd4x(SimulatedChip chip, Action<string> log, string? at)
        : base("SCD4x", chip, log)
    {
        _option = at;
        _scale = at == "fast" ? 50 : 1;
        BusyUntil = 30 * Ms;
    }

    protected override bool Accepts(int code)
    {
        if (_period != 0 && !WhileMeasuring.Contains(code))
        {
            Log($"does not take {JsText.Hex(code, 1)} while it measures");
            return false;
        }

        return code != 0xEC05 || Waiting();
    }

    // Whether the newest measurement since the start has not been read.
    private bool Waiting()
    {
        var newest = _period == 0 ? 0 : Math.Floor((Chip.Nanoseconds - _since) / _period);
        return newest > _taken;
    }

    protected override void Command(int code, IReadOnlyList<int> words)
    {
        switch (code)
        {
            case 0x21B1:
                Run(5);
                break;
            case 0x21AC:
                Run(30);
                break;
            case 0x3F86:
                if (_period != 0)
                {
                    _ranFor = Chip.Nanoseconds - _since;
                    Log("stopped");
                }

                _period = 0;
                BusyUntil = Chip.Nanoseconds + 500 * Ms;
                break;
            case 0xE4B8:
                Answer(1, Waiting() ? 0x8006 : 0x8000);
                break;
            case 0xEC05:
                _taken = Math.Floor((Chip.Nanoseconds - _since) / _period);
                Spoil = _option == "badcrc" && _reads++ % 2 == 1;
                Answer(1, _ppm, 0x6667, 0x5EB9);
                Spoil = false;
                break;
            case 0x3682:
                Answer(1, 0xF896, 0x9F07, 0x3BBE);
                break;
            case 0x241D:
                Setting(words, word => $"temperature offset {JsText.Fixed(word * 175 / 65535.0, 2)} C");
                break;
            case 0x2427:
                Setting(words, word => $"altitude {JsText.Number(word)} m");
                break;
            case 0xE000:
                Setting(words, word => $"pressure {JsText.Number(word * 100)} Pa");
                break;
            case 0x2416:
                Setting(words, word => $"self-calibration {(word == 1 ? "on" : "off")}");
                break;
            case 0x362F:
                if (_ranFor < 180 * 1e9 / _scale)
                {
                    Log($"a recalibration to {Text(words, 0)} ppm fails: it has not measured for 3 minutes");
                    Answer(400, 0xFFFF);
                }
                else
                {
                    Log($"recalibrated to {Text(words, 0)} ppm");
                    // (undefined - 500 + 0x8000) & 0xffff is 0, as is anything with an undefined in it
                    Answer(400, words.Count > 0 && _ppm is { } ppm ? (words[0] - ppm + 0x8000) & 0xFFFF : 0);
                    _ppm = words.Count > 0 ? words[0] : null;
                }

                break;
            default:
                Log($"command {JsText.Hex(code, 1)} is not modelled");
                break;
        }
    }

    private void Run(int seconds)
    {
        _period = seconds * 1e9 / _scale;
        _since = Chip.Nanoseconds;
        _taken = 0;
        Log($"measuring every {seconds} s");
    }

    private void Setting(IReadOnlyList<int> words, Func<int, string> text)
    {
        if (words.Count == 1)
        {
            BusyUntil = Chip.Nanoseconds + 1 * Ms;
            Log(text(words[0]));
        }
    }
}

/// <summary>
/// Sensirion's SGP30 air quality sensor (Version 1.0, May 2020, D1), at 0x58, as tools/rp2040-sim/devices/air.mjs models it:
/// 16-bit commands and words with their CRC. Busy after each command for table 10's longest time (12 ms for
/// sgp30_measure_iaq, 10 ms for most), no answer meanwhile. 400 ppm and 0 ppb for 15 s after sgp30_iaq_init (6.3), then
/// 462 ppm and 125 ppb. The baseline 0x8A12 (CO2eq) and 0x8F34 (TVOC), or what a program put there, read in that order,
/// written in the other. Feature set 0x0022. sgp30@badcrc: every second measurement has a CRC that is wrong. It prints
/// "SGP30 humidity 2940 / 256 g/m3".
/// </summary>
public sealed class Sgp30 : SensirionDevice
{
    private readonly string? _option;
    private double? _since; // when sgp30_iaq_init was sent
    private int[] _baseline = [0x8A12, 0x8F34]; // CO2eq, TVOC
    private int _reads;

    public Sgp30(SimulatedChip chip, Action<string> log, string? at)
        : base("SGP30", chip, log)
    {
        _option = at;
        BusyUntil = 0.6 * Ms;
    }

    protected override void Command(int code, IReadOnlyList<int> words)
    {
        switch (code)
        {
            case 0x3682:
                Answer(0.5, 0x0000, 0x0123, 0x4567);
                break;
            case 0x202F:
                Answer(10, 0x0022);
                break;
            case 0x2003:
                _since = Chip.Nanoseconds;
                BusyUntil = Chip.Nanoseconds + 10 * Ms;
                Log("air quality started");
                break;
            case 0x2008:
            {
                var settled = _since is { } since && Chip.Nanoseconds - since >= 15e9;
                Spoil = _option == "badcrc" && settled && _reads++ % 2 == 1;
                if (settled)
                {
                    Answer(12, 462, 125);
                }
                else
                {
                    Answer(12, 400, 0);
                }

                Spoil = false;
                break;
            }

            case 0x2015:
                Answer(10, _baseline[0], _baseline[1]);
                break;
            case 0x201E:
                if (words.Count == 2)
                {
                    _baseline = [words[1], words[0]];
                    BusyUntil = Chip.Nanoseconds + 10 * Ms;
                    Log($"baseline CO2eq {words[1]}, TVOC {words[0]}");
                }

                break;
            case 0x2061:
                BusyUntil = Chip.Nanoseconds + 10 * Ms;
                Log($"humidity {Text(words, 0)} / 256 g/m3");
                break;
            default:
                Log($"command {JsText.Hex(code, 1)} is not modelled");
                break;
        }
    }
}

/// <summary>
/// ScioSense's ENS160 air quality sensor (Version 1.3, SC-001224-DS-9), at 0x52 or 0x53, as tools/rp2040-sim/devices/air.mjs
/// models it: PART_ID (0x00) 0x0160, OPMODE (0x10), TEMP_IN and RH_IN (0x13, 0x15), DEVICE_STATUS (0x20: STATAS bit 7, the
/// validity bits 3:2, NEWDAT bit 1), DATA_AQI (0x21), DATA_TVOC (0x22), DATA_ECO2 (0x24), DATA_T and DATA_RH (0x30, 0x32),
/// DATA_MISR (0x38: each byte read from 0x20 to 0x37 goes into it, 16.2.14). It answers 20 ms after power-up. In OPMODE 2
/// it has new data every second: AQI 2, 120 ppb, 650 ppm; reading any of them clears NEWDAT. Its validity is 1 for 3
/// minutes from OPMODE 2 on, with AQI 1, 0 ppb and 400 ppm meanwhile. ens160@warm: running since long before the program
/// started (validity 0); @new: validity 2; @invalid: validity 3; @nomisr: warm, with a DATA_MISR that stays 0; @noise:
/// warm, and a bit of every second reading changes on its way. It prints "ENS160 0x53 measuring".
/// </summary>
public sealed class Ens160 : II2cDevice
{
    private const double Ms = 1e6;

    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly string? _option;
    private readonly byte[] _registers = new byte[256];
    private double? _since; // when it began to measure
    private double _read1; // the last second whose data were read
    private double? _newest;
    private int _misr;
    private int _pointer;
    private bool _chosen;
    private int _reads;

    public Ens160(int address, SimulatedChip chip, Action<string> log, string? at)
    {
        _chip = chip;
        _log = text => log($"ENS160 0x{JsText.Hex(address, 1)} {text}");
        _option = at;
        var warm = at is "warm" or "nomisr" or "noise";
        _registers[0x00] = 0x60;
        _registers[0x01] = 0x01;
        _registers[0x10] = (byte)(warm ? 0x02 : 0x01);
        _registers[0x30] = 0x8A; // DATA_T 25 C, DATA_RH 50 %
        _registers[0x31] = 0x4A;
        _registers[0x32] = 0x00;
        _registers[0x33] = 0x64;
        _since = warm ? -200e9 : null;
    }

    public string Name => "ENS160";

    // The seconds it has measured for, whole ones: a new reading each.
    private double Second => _since is { } since ? Math.Floor((_chip.Nanoseconds - since) / 1e9) : 0;

    private int Validity => _option == "invalid" ? 3 : _option == "new" ? 2 : Second < 180 ? 1 : 0;

    public bool Start(bool read)
    {
        if (_chip.Nanoseconds < 20 * Ms)
        {
            return false;
        }

        if (!read)
        {
            _chosen = false;
        }
        else if (_pointer == 0x20 && Second > _read1)
        {
            _reads++; // a new reading is fetched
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

        _registers[_pointer] = value;
        if (_pointer == 0x10)
        {
            _since = value == 0x02 ? _chip.Nanoseconds : null;
            _log(value == 0x02 ? "measuring" : $"operating mode {value}");
        }
        else if (_pointer == 0x14)
        {
            var kelvin = ((value << 8) | _registers[0x13]) / 64.0;
            _registers[0x30] = _registers[0x13];
            _registers[0x31] = value;
            _log($"temperature {JsText.Fixed(kelvin - 273.15, 2)} C");
        }
        else if (_pointer == 0x16)
        {
            _registers[0x32] = _registers[0x15];
            _registers[0x33] = value;
            _log($"humidity {JsText.Fixed(((value << 8) | _registers[0x15]) / 512.0, 2)} %");
        }

        _pointer = (_pointer + 1) & 0xFF;
        return true;
    }

    public byte Read()
    {
        var register = _pointer;
        _pointer = (_pointer + 1) & 0xFF;
        var good = Validity == 0;
        int[] data = [good ? 2 : 1, good ? 120 : 0, 0, (good ? 650 : 400) & 0xFF, (good ? 650 : 400) >> 8];
        int value = _registers[register];
        if (register == 0x20)
        {
            value = (_since is not null ? 0x80 : 0) | (Validity << 2) | (Second > _read1 ? 0x02 : 0);
        }
        else if (register is >= 0x21 and <= 0x25)
        {
            value = data[register - 0x21];
            _newest = Second;
        }
        else if (register == 0x38)
        {
            value = _option == "nomisr" ? 0 : _misr;
        }

        if (register is >= 0x20 and <= 0x37)
        {
            _misr = ((_misr << 1) ^ value ^ ((_misr & 0x80) != 0 ? 0x1D : 0)) & 0xFF;
            if (_option == "noise" && register == 0x22 && _reads % 2 == 0)
            {
                return (byte)(value ^ 0x40); // changed on the way
            }
        }

        return (byte)value;
    }

    public void Stop()
    {
        if (_newest is { } newest)
        {
            _read1 = newest;
            _newest = null;
        }
    }
}

/// <summary>The three air sensors of tools/rp2040-sim/devices/air.mjs: <see cref="Scd4x"/>, <see cref="Sgp30"/>, <see cref="Ens160"/>.</summary>
public static class Air
{
    /// <summary>What may follow '@' for each (air.mjs's AIR_OPTIONS).</summary>
    public static IReadOnlyDictionary<string, string[]> Options { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["scd4x"] = ["fast", "badcrc"],
        ["sgp30"] = ["badcrc"],
        ["ens160"] = ["warm", "new", "invalid", "nomisr", "noise"],
    };
}
