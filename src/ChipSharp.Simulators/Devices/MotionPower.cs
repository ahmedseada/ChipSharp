namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Analog Devices' ADXL345 accelerometer (Rev. G), at 0x53 (0x1D with ALT ADDRESS high), as
/// tools/rp2040-sim/devices/motion-power.mjs models it: DEVID (0x00) 0xE5; BW_RATE (0x2C), POWER_CTL (0x2D: Measure, bit
/// 3), DATA_FORMAT (0x31: FULL_RES bit 3, Range bits 1:0); X, Y, Z at 0x32 to 0x37, least significant byte first. The
/// board tilted: 0.5 g along X, -0.25 g along Y, 0.867 g along Z, which full resolution gives as 128, -64 and 222 (256 a
/// g) in every range, and 10-bit resolution as that shifted right by the range; zeros until the first sample, a period of
/// the output rate and 1.1 ms after Measure is set (table 1's note 7). It prints a line when the program changes how it
/// measures: "ADXL345 0x53 measuring, +-2 g, full resolution, 100 Hz".
/// </summary>
public sealed class Adxl345 : RegisterDevice
{
    private static readonly Dictionary<int, string> Rates = new()
    {
        [0x06] = "6.25", [0x07] = "12.5", [0x08] = "25", [0x09] = "50", [0x0A] = "100", [0x0B] = "200", [0x0C] = "400",
        [0x0D] = "800", [0x0E] = "1600", [0x0F] = "3200",
    };

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private double _since; // when Measure was set
    private string? _shown;

    public Adxl345(int address, SimulatedChip chip, Action<string> log)
        : base("ADXL345")
    {
        _address = address;
        _chip = chip;
        _log = log;
        Registers[0x2C] = 0x0A;
    }

    public override void Stop()
    {
        var power = Registers[0x2D];
        var format = Registers[0x31];
        var shown = $"{((power & 0x08) != 0 ? "measuring" : "standing by")}, +-{2 << (format & 3)} g, " +
            $"{((format & 0x08) != 0 ? "full resolution" : "10 bits")}, {Rates.GetValueOrDefault(Registers[0x2C] & 0x0F, "slow")} Hz";
        if (shown != _shown && (power & 0x08) != 0)
        {
            _log($"ADXL345 0x{_address:x} {shown}");
            _shown = shown;
        }
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x2D)
        {
            _since = _chip.Nanoseconds;
        }
    }

    protected override byte Value(int register)
    {
        if (register == 0x00)
        {
            return 0xE5;
        }

        if (register is >= 0x32 and <= 0x37)
        {
            var rate = Rates.TryGetValue(Registers[0x2C] & 0x0F, out var text) ? double.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : 1;
            var period = 1e9 / rate;
            if ((Registers[0x2D] & 0x08) == 0 || _chip.Nanoseconds - _since < period + 1.1e6)
            {
                return 0;
            }

            var format = Registers[0x31];
            var full = new[] { 128, -64, 222 }[(register - 0x32) >> 1];
            var counts = (format & 0x08) != 0 ? full : full >> (format & 3);
            return (byte)((register & 1) != 0 ? (counts >> 8) & 0xFF : counts & 0xFF);
        }

        // INT_SOURCE: DATA_READY, Watermark, Overrun as the chip shows them with no interrupts set
        return register == 0x30 ? (byte)0x83 : Registers[register];
    }
}

/// <summary>
/// TI's INA226 power monitor (SBOS547C), at 0x40, as tools/rp2040-sim/devices/motion-power.mjs models it: 16-bit
/// registers, most significant byte first (<see cref="WordRegisterDevice"/>); configuration (0x00, 0x4127 at reset, bit
/// 15 a reset), shunt (0x01, 2.5 uV a count), bus (0x02, 1.25 mV), power (0x03), current (0x04), calibration (0x05),
/// Mask/Enable (0x06, OVF bit 2; CVRF bit 3, once a measurement has ended, 0 again once read), the manufacturer's id
/// (0xFE, 0x5449) and the die id (0xFF, 0x2260). The datasheet's example (section 6.5): 20 mV across the shunt (8000) at
/// 11.98 V (9584), so 10 A and 119.8 W with its 2 mOhm and 1 mA a step (calibration 2560), 200 mA through 100 mOhm. A
/// measurement takes the conversion times x the samples averaged from a write of the configuration on, and its current
/// (shunt x calibration / 2048) and power (current x bus / 20000) use the calibration there was when it began: 0 until one
/// is written. ina226@overflow: OVF set. It prints "INA226 0x40 calibration 1024" when the calibration is written.
/// </summary>
public sealed class Ina226 : WordRegisterDevice
{
    private static readonly int[] Times = [140, 204, 332, 588, 1100, 2116, 4156, 8244]; // microseconds
    private static readonly int[] Samples = [1, 4, 16, 64, 128, 256, 512, 1024];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly bool _overflow;
    private double _since;
    private int _firstCalibration; // what the first measurement works its current out with
    private double _read6; // the measurements made when Mask/Enable was last read

    public Ina226(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("INA226")
    {
        _address = address;
        _chip = chip;
        _log = log;
        _overflow = at == "overflow";
        Reset();
    }

    protected override bool Writable(int register) => register is 0x00 or 0x05 or 0x06 or 0x07;

    protected override void Written(int register, int word)
    {
        if (register == 0x00)
        {
            if ((word & 0x8000) != 0)
            {
                Reset();
            }
            else
            {
                Begin();
            }
        }
        else if (register == 0x05)
        {
            Words[0x05] = (ushort)(word & 0x7FFF);
            _log($"INA226 0x{_address:x} calibration {word & 0x7FFF}");
        }
    }

    protected override int Value(int register)
    {
        var made = Made();
        var shunt = made > 0 ? 8000 : 0;
        var bus = made > 0 ? 9584 : 0;
        var calibration = made == 1 ? _firstCalibration : Words[0x05];
        var current = (long)Math.Truncate(shunt * (double)calibration / 2048);
        switch (register)
        {
            case 0x00:
                return (Words[0x00] & 0x0FFF) | 0x4000;
            case 0x01:
                return shunt;
            case 0x02:
                return bus;
            case 0x03:
                return (int)Math.Truncate(current * (double)bus / 20000);
            case 0x04:
                return (int)(current & 0xFFFF);
            case 0x06:
                var ready = made > _read6;
                if (Index % 2 == 1)
                {
                    _read6 = made; // read to its low byte: CVRF is cleared
                }

                return (Words[0x06] & 0xFC00) | (ready ? 0x0008 : 0) | (_overflow ? 0x0004 : 0); // CVRF, OVF
            case 0xFE:
                return 0x5449;
            case 0xFF:
                return 0x2260;
            default:
                return Words[register];
        }
    }

    private void Reset()
    {
        Array.Clear(Words);
        Words[0x00] = 0x4127;
        Begin();
    }

    // A write of the configuration begins the measurements again.
    private void Begin()
    {
        _since = _chip.Nanoseconds;
        _firstCalibration = Words[0x05];
        _read6 = 0;
    }

    // The measurements ended since then.
    private double Made()
    {
        var configuration = Words[0x00];
        var micros = (Times[(configuration >> 6) & 7] + Times[(configuration >> 3) & 7]) * Samples[(configuration >> 9) & 7];
        return Math.Floor((_chip.Nanoseconds - _since) / (micros * 1000.0));
    }
}

/// <summary>
/// Maxim's MAX17048 LiPo fuel gauge (19-6171), at 0x36, as tools/rp2040-sim/devices/motion-power.mjs models it: 16-bit
/// registers; VCELL (0x02) 3.85 V (49280, 78.125 uV a count), SOC (0x04) 87.5 % (22400, 1/256 % a count), MODE (0x06:
/// EnSleep, bit 13), VERSION (0x08) 0x0012, CONFIG (0x0C) 0x971C (SLEEP, bit 7, which does nothing while EnSleep is 0),
/// CRATE (0x16) -10 (-2.08 % an hour), STATUS (0x1A) with RI (bit 8) set, as after power-on, until written. It prints a
/// line when the program changes how it measures: "MAX17048 0x36 status 0000".
/// </summary>
public sealed class Max17048 : WordRegisterDevice
{
    private readonly int _address;
    private readonly Action<string> _log;
    private bool _asleep;

    public Max17048(int address, Action<string> log)
        : base("MAX17048")
    {
        _address = address;
        _log = log;
        Words[0x02] = 49280;
        Words[0x04] = 22400;
        Words[0x08] = 0x0012;
        Words[0x0C] = 0x971C;
        Words[0x16] = unchecked((ushort)-10);
        Words[0x1A] = 0x0100;
    }

    protected override bool Writable(int register) => register is 0x06 or 0x0C or 0x14 or 0x18 or 0x1A or 0xFE;

    protected override void Written(int register, int word)
    {
        if (register == 0x1A)
        {
            _log($"MAX17048 0x{_address:x} status {JsText.Hex(word, 4)}");
        }
        else if (register == 0x06 && (word & 0x4000) != 0)
        {
            _log($"MAX17048 0x{_address:x} quick-start");
            Words[0x06] = 0;
        }
        else if (register == 0x0C)
        {
            var asleep = (word & 0x80) != 0 && (Words[0x06] & 0x2000) != 0;
            if (asleep != _asleep)
            {
                _asleep = asleep;
                _log($"MAX17048 0x{_address:x} {(asleep ? "asleep" : "awake")}");
            }
        }
    }
}
