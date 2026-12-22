namespace ChipSharp.Simulators.Devices;

/// <summary>
/// What the compasses share (tools/rp2040-sim/devices/compasses.mjs): a field that stays still, 400 mG along X, -300 mG
/// along Y and 500 mG along Z (707 mG in all; its horizontal part at atan2(-300, 400) = -36.87 degrees from X: a heading
/// of 323.13 degrees), and what follows '@': overflow.
/// </summary>
public static class Compasses
{
    /// <summary>The field, in milligauss: X, Y, Z.</summary>
    public static IReadOnlyList<int> Field { get; } = [400, -300, 500];

    /// <summary>What follows '@' in --i2c 0:0x0d=qmc5883l@&lt;this&gt;: overflow, or nothing else.</summary>
    public static bool ParseCompass(string text) => text == "overflow";
}

/// <summary>
/// QST's QMC5883L three-axis magnetometer (13-52-04, Rev. A), at 0x0D, as tools/rp2040-sim/devices/compasses.mjs models
/// it: X, Y, Z at 0x00 to 0x05, least significant byte first; the status at 0x06 (DRDY bit 0, 0 again once an output is
/// read, until the next measurement; OVL bit 1); control register 1 at 0x09 (MODE bits 1:0, 01 continuous; RNG bits 5:4,
/// 00 2 G with 12000 counts a gauss, 01 8 G with 3000); control register 2 at 0x0A (SOFT_RST, bit 7: the registers back
/// to 0); the SET/RESET period at 0x0B; the chip id at 0x0D, 0xFF. qmc5883l@overflow: OVL set. It gives the field of
/// <see cref="Compasses"/> in its counts for the range set, and zeros until its first measurement has ended. It prints a
/// line when the program sets its range or mode: "QMC5883L 0x0d continuous, 200 Hz, 8 G, 512 samples".
/// </summary>
public sealed class Qmc5883l : RegisterDevice
{
    private static readonly int[] Rates = [10, 50, 100, 200];
    private static readonly int[] Samples = [512, 256, 128, 64];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly bool _overflow;
    private double _since; // when it began to measure
    private double _seen; // the measurements made when an output was last read

    public Qmc5883l(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("QMC5883L")
    {
        _address = address;
        _chip = chip;
        _log = log;
        _overflow = at == "overflow";
    }

    protected override void Written(int register, byte value)
    {
        if (register == 0x0A && (value & 0x80) != 0)
        {
            // SOFT_RST: the registers as at power-on
            Array.Clear(Registers);
            return;
        }

        if (register == 0x09)
        {
            _since = _chip.Nanoseconds;
            _seen = 0;
            var mode = (value & 3) == 1 ? "continuous" : (value & 3) == 0 ? "standby" : "reserved mode";
            _log($"QMC5883L 0x{_address:x2} {mode}, {Rates[(value >> 2) & 3]} Hz, {(((value >> 4) & 3) == 0 ? 2 : 8)} G, " +
                $"{Samples[(value >> 6) & 3]} samples");
        }
    }

    protected override byte Value(int register)
    {
        var control = Registers[0x09];
        var made = (control & 3) == 1 ? Math.Floor((_chip.Nanoseconds - _since) * Rates[(control >> 2) & 3] / 1e9) : 0;
        var measuring = made > 0;
        var perGauss = ((control >> 4) & 3) == 0 ? 12000 : 3000;
        if (register <= 0x05)
        {
            if (!measuring)
            {
                return 0;
            }

            _seen = made;
            var word = (int)JsText.Round(Compasses.Field[register >> 1] * perGauss / 1000.0) & 0xFFFF;
            return (byte)((register & 1) != 0 ? word >> 8 : word & 0xFF);
        }

        return register switch
        {
            0x06 => (byte)((made > _seen ? 0x01 : 0) | (measuring && _overflow ? 0x02 : 0)),
            0x0D => 0xFF,
            _ => Registers[register],
        };
    }
}

/// <summary>
/// Honeywell's HMC5883L three-axis magnetometer (Form #900405 Rev E), at 0x1E, as tools/rp2040-sim/devices/compasses.mjs
/// models it: configuration A (0x00, 0x10 at power-on), B (0x01, GN bits 7:5, 0x20), the mode (0x02, 0x01: single); in
/// continuous mode a first measurement two periods of the output rate after the mode or a configuration is written, then
/// one a period, and the first of them at the gain there was before (table 9's text, table 12); X, Z and Y at 0x03 to
/// 0x08, most significant byte first, in the gain's counts (1370, 1090, 820, 660, 440, 390, 330, 230 a gauss); the
/// identification "H43" at 0x0A to 0x0C. hmc5883l@overflow: X reads -4096, as an overflowed axis does. It prints a line
/// when the program sets its range or mode: "HMC5883L 0x1e continuous, gain 1090 a gauss, 8 samples at 15 Hz".
/// </summary>
public sealed class Hmc5883l : RegisterDevice
{
    private static readonly int[] Gains = [1370, 1090, 820, 660, 440, 390, 330, 230];
    private static readonly int[] Averages = [1, 2, 4, 8];
    private static readonly string[] Rates = ["0.75", "1.5", "3", "7.5", "15", "30", "75", "reserved"];

    private readonly int _address;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _log;
    private readonly bool _overflow;
    private double _since; // when the mode or a configuration was last written
    private int _gainBefore = 1; // the gain of the last measurement before that
    private bool _wrote;
    private string _shown;

    public Hmc5883l(int address, SimulatedChip chip, Action<string> log, string? at)
        : base("HMC5883L")
    {
        _address = address;
        _chip = chip;
        _log = log;
        _overflow = at == "overflow";
        Registers[0x00] = 0x10;
        Registers[0x01] = 0x20;
        Registers[0x02] = 0x01;
        Registers[0x0A] = (byte)'H';
        Registers[0x0B] = (byte)'4';
        Registers[0x0C] = (byte)'3';
        _shown = Describe();
    }

    public override bool Write(byte value)
    {
        // the identification and the outputs are read-only
        if (Chosen && Pointer >= 0x03)
        {
            Pointer = (Pointer + 1) % 13;
            return true;
        }

        if (Chosen)
        {
            if (!_wrote)
            {
                _gainBefore = Gain();
            }

            _wrote = true;
        }

        return base.Write(value);
    }

    public override void Stop()
    {
        if (_wrote)
        {
            _since = _chip.Nanoseconds;
            _wrote = false;
        }

        var shown = Describe();
        if (shown != _shown)
        {
            _log($"HMC5883L 0x{_address:x} {shown}");
            _shown = shown;
        }
    }

    public override byte Read()
    {
        var value = Value(Pointer);
        Pointer = (Pointer + 1) % 13;
        return value;
    }

    protected override byte Value(int register)
    {
        if (register is >= 0x03 and <= 0x08)
        {
            if (Made() == 0)
            {
                return 0;
            }

            var perGauss = Gains[Gain()];
            var counts = Compasses.Field.Select(milligauss => (int)Math.Max(-2048, Math.Min(2047, JsText.Round(milligauss * perGauss / 1000.0))))
                .ToArray();
            if (_overflow)
            {
                counts[0] = -4096;
            }

            var words = new byte[6];
            SetBigEndian(words, 0, counts[0] & 0xFFFF);
            SetBigEndian(words, 2, counts[2] & 0xFFFF);
            SetBigEndian(words, 4, counts[1] & 0xFFFF);
            return words[register - 0x03];
        }

        return register == 0x09 ? (byte)(Made() > 0 ? 0x01 : 0) : Registers[register]; // 0x09: RDY
    }

    private string Describe()
    {
        var a = Registers[0x00];
        var mode = Registers[0x02] & 3;
        return $"{(mode == 0 ? "continuous" : mode == 1 ? "single" : "idle")}, gain {Gains[Registers[0x01] >> 5]} a gauss, " +
            $"{Averages[(a >> 5) & 3]} samples at {Rates[(a >> 2) & 7]} Hz";
    }

    // The measurements made since the mode or a configuration was written (NaN at the reserved rate, as Number('reserved')
    // makes it in compasses.mjs).
    private double Made()
    {
        var text = Rates[(Registers[0x00] >> 2) & 7];
        var hertz = text == "reserved" ? double.NaN : double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var periods = Math.Floor((_chip.Nanoseconds - _since) * hertz / 1e9);
        return (Registers[0x02] & 3) == 0 ? Math.Max(periods - 1, 0) : 0;
    }

    // The gain (GN) the outputs have: the first measurement after a change still has the one before.
    private int Gain() => Made() >= 2 ? Registers[0x01] >> 5 : _gainBefore;
}
