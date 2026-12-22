namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Microchip's MCP9808 temperature sensor (DS20005095B), at 0x18 to 0x1F, as tools/rp2040-sim/devices/temperature.mjs
/// models it: 16-bit registers, most significant byte first (<see cref="WordRegisterDevice"/>); CONFIG (0x01, SHDN bit
/// 8), T_A (0x05: the datasheet's figure 5-5, 0xC194: 25.25 C, 404 sixteenths, under two alert flags; its low bits
/// cleared below the resolution set; 0 until a conversion has ended, 30, 65, 130 or 250 ms after the resolution was set),
/// the manufacturer's id (0x06, 0x0054), the device id (0x07, 0x0400) and the resolution (0x08, 8 bits, 3 at power-on).
/// It prints "MCP9808 0x18 resolution 0.0625 C", "MCP9808 0x18 shut down".
/// </summary>
public sealed class Mcp9808 : WordRegisterDevice
{
    private static readonly int[] Times = [30, 65, 130, 250]; // milliseconds
    private static readonly double[] Resolutions = [0.5, 0.25, 0.125, 0.0625];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private double _since; // when it began to convert

    public Mcp9808(int address, SimulatedChip chip, Action<string> log)
        : base("MCP9808", new Dictionary<int, int> { [0x08] = 1 })
    {
        _address = address;
        _chip = chip;
        _log = log;
        Words[0x08] = 3;
    }

    protected override bool Writable(int register) => register is (>= 0x01 and <= 0x04) or 0x08;

    protected override void Written(int register, int word)
    {
        var name = $"MCP9808 0x{_address:x}";
        if (register == 0x08)
        {
            _since = _chip.Nanoseconds;
            _log($"{name} resolution {JsText.Number(Resolutions[word & 3])} C");
        }
        else if (register == 0x01)
        {
            _log($"{name} {((word & 0x0100) != 0 ? "shut down" : "converting")}");
        }
    }

    protected override int Value(int register) => register switch
    {
        0x05 => _chip.Nanoseconds - _since < Times[Words[0x08] & 3] * 1e6 ? 0 : 0xC194 & ~((1 << (3 - (Words[0x08] & 3))) - 1),
        0x06 => 0x0054,
        0x07 => 0x0400,
        _ => Words[register],
    };
}

/// <summary>
/// NXP's LM75B temperature sensor (Rev. 6.1), at 0x48 to 0x4F, as tools/rp2040-sim/devices/temperature.mjs models it: the
/// temperature (0x00, 23.125 C: 0x1720, 11 bits; the first read after power-on gives a wrong one, 0x5000, as section 7.4.1
/// warns), the configuration (0x01, 8 bits), T_hyst (0x02, 75 C) and T_os (0x03, 80 C). lm75@half: a 9-bit chip as TI's
/// LM75A (SNOS808P), at 23.0 C with its seven undefined bits 1 (0x177F). It prints "LM75 0x48 shut down".
/// </summary>
public sealed class Lm75 : WordRegisterDevice
{
    private readonly int _address;
    private readonly Action<string> _log;
    private readonly int _temperature;
    private int _reads; // the reads of the temperature so far

    public Lm75(int address, Action<string> log, string? at)
        : base("LM75", new Dictionary<int, int> { [0x01] = 1 })
    {
        _address = address;
        _log = log;
        _temperature = at == "half" ? 0x177F : 0x1720;
        Words[0x02] = 0x4B00;
        Words[0x03] = 0x5000;
    }

    public override void Stop()
    {
        if (Pointer == 0 && Index > 0)
        {
            _reads++;
            Index = 0;
        }
    }

    protected override bool Writable(int register) => register is >= 0x01 and <= 0x03;

    protected override void Written(int register, int word)
    {
        if (register == 0x01)
        {
            _log($"LM75 0x{_address:x} {((word & 0x01) != 0 ? "shut down" : "converting")}");
        }
    }

    protected override int Value(int register) => register == 0x00 ? (_reads == 0 ? 0x5000 : _temperature) : Words[register & 3];
}

/// <summary>
/// Sensirion's SHT4x temperature and humidity sensor (Version 6.4), at 0x44 (0x45, 0x46), as
/// tools/rp2040-sim/devices/temperature.mjs models it: one-byte commands; 0xFD, 0xF6 and 0xE0 measure (8.3, 4.5 and 1.6
/// ms, the datasheet's longest durations), the heater's six commands (0x39, 0x32, 0x2F, 0x24, 0x1E, 0x15) heat for 1 s or
/// 0.1 s (at the longest 1.1 s or 0.11 s) and then measure; 0x89 reads the serial number (0x1234, 0x5678); 0x94 resets.
/// Each answer is pairs of bytes with their CRC; a read before the answer is ready gets no answer (NACK), as on the chip.
/// 25.00 C (26214) and 45.00 % (26739). It prints "SHT4x 0x44 heater 200 mW for 1 s".
/// </summary>
public sealed class Sht4x : II2cDevice
{
    private static readonly Dictionary<int, double> Measure = new() { [0xFD] = 8.3, [0xF6] = 4.5, [0xE0] = 1.6 }; // milliseconds
    private static readonly Dictionary<int, (int Milliwatts, double Seconds)> Heater = new()
    {
        [0x39] = (200, 1), [0x32] = (200, 0.1), [0x2F] = (110, 1), [0x24] = (110, 0.1), [0x1E] = (20, 1), [0x15] = (20, 0.1),
    };

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private byte[] _answer = []; // the bytes a read gives
    private double _readyAt; // when they are ready, in simulated nanoseconds
    private int _index;
    private int? _command;

    public Sht4x(int address, SimulatedChip chip, Action<string> log)
    {
        _address = address;
        _chip = chip;
        _log = log;
    }

    public string Name => "SHT4x";

    public bool Start(bool read)
    {
        if (!read)
        {
            _command = null;
            return true;
        }

        // no answer while measuring
        if (_chip.Nanoseconds < _readyAt)
        {
            return false;
        }

        _index = 0;
        return true;
    }

    public bool Write(byte value)
    {
        if (_command is not null)
        {
            return false; // one byte a command
        }

        _command = value;
        if (Measure.TryGetValue(value, out var milliseconds))
        {
            _answer = Words(26214, 26739);
            _readyAt = _chip.Nanoseconds + (milliseconds * 1e6);
        }
        else if (Heater.TryGetValue(value, out var heat))
        {
            _log($"SHT4x 0x{_address:x} heater {heat.Milliwatts} mW for {JsText.Number(heat.Seconds)} s");
            _answer = Words(26214, 26739);
            _readyAt = _chip.Nanoseconds + (((heat.Seconds * 1100) + 8.3) * 1e6);
        }
        else if (value == 0x89)
        {
            _answer = Words(0x1234, 0x5678);
            _readyAt = _chip.Nanoseconds;
        }
        else if (value == 0x94)
        {
            _answer = [];
            _readyAt = _chip.Nanoseconds + 1e6;
        }
        else
        {
            return false; // not a command it has
        }

        return true;
    }

    public byte Read()
    {
        var value = _index < _answer.Length ? _answer[_index] : (byte)0xFF;
        _index++;
        return value;
    }

    public void Stop()
    {
        // an answer is read once
        if (_index > 0)
        {
            _answer = [];
            _index = 0;
        }
    }

    private static byte[] Words(int a, int b)
    {
        byte[] first = [(byte)(a >> 8), (byte)a];
        byte[] second = [(byte)(b >> 8), (byte)b];
        return [first[0], first[1], WordRegisterDevice.SensirionCrc(first), second[0], second[1], WordRegisterDevice.SensirionCrc(second)];
    }
}

/// <summary>
/// Bosch's BMP180 pressure and temperature sensor (BST-BMP180-DS000-09), at 0x77, as
/// tools/rp2040-sim/devices/temperature.mjs models it: the chip id (0xD0) 0x55; the data sheet's example calibration
/// (section 3.5: AC1 408 ... MD 2868) from 0xAA, most significant byte first; the control register (0xF4: 0x2E a
/// temperature, 0x34 + oss x 64 a pressure; SCO, bit 5, reads 1 until it is done) and the result (0xF6 to 0xF8). The
/// example's readings: UT 27898 and UP 23843 shifted left by oss (15.0 C and 69964 Pa at oss 0), ready after 4.5, 7.5,
/// 13.5 or 25.5 ms. It prints "BMP180 0x77 pressure, oss 1".
/// </summary>
public sealed class Bmp180 : RegisterDevice
{
    /// <summary>The data sheet's example (section 3.5): AC1, AC2, AC3, AC4, AC5, AC6, B1, B2, MB, MC, MD.</summary>
    public static IReadOnlyList<int> CalibrationWords { get; } = [408, -72, -14383, 32741, 32757, 23153, 6190, 4, -32768, -8711, 2868];

    private static readonly double[] Waits = [4.5, 7.5, 13.5, 25.5];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private (int Result, double ReadyAt)? _pending;

    public Bmp180(int address, SimulatedChip chip, Action<string> log)
        : base("BMP180")
    {
        _address = address;
        _chip = chip;
        _log = log;
        Reset();
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0xE0 && value == 0xB6)
        {
            Reset();
        }
        else if (register == 0xF4)
        {
            if (value == 0x2E)
            {
                _pending = (27898 << 8, _chip.Nanoseconds + 4.5e6);
            }
            else if ((value & 0x3F) == 0x34)
            {
                var oss = value >> 6;
                _log($"BMP180 0x{_address:x} pressure, oss {oss}");
                _pending = ((23843 << oss) << (8 - oss), _chip.Nanoseconds + (Waits[oss] * 1e6));
            }
        }
    }

    protected override byte Value(int register)
    {
        var done = _pending is { } pending && _chip.Nanoseconds >= pending.ReadyAt;
        if (register == 0xF4)
        {
            return (byte)((Registers[0xF4] & ~0x20) | (_pending is not null && !done ? 0x20 : 0));
        }

        if (register is >= 0xF6 and <= 0xF8)
        {
            var result = done ? _pending!.Value.Result : 0x800000;
            return (byte)(result >> (8 * (0xF8 - register)));
        }

        return Registers[register];
    }

    private void Reset()
    {
        Array.Clear(Registers);
        Registers[0xD0] = 0x55;
        for (var index = 0; index < CalibrationWords.Count; index++)
        {
            SetBigEndian(Registers, 0xAA + (2 * index), CalibrationWords[index] & 0xFFFF);
        }

        _pending = null;
    }
}
