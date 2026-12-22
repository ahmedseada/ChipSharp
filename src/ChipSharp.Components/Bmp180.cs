using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Bosch BMP180 pressure and temperature sensor (the GY-68 modules; the BMP085 before it has the same registers) on an
/// I2C bus, at address 0x77, its only one. Make one, <see cref="Open"/> it, then each <see cref="Read"/> measures once:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var weather = new Bmp180(bus: 0);
/// if (weather.Open(Bmp180Mode.UltraLowPower) &amp;&amp; weather.Read())
/// {
///     Console.WriteLine($"{weather.CelsiusHundredths} {weather.Pascals}");   // 1500 69964: the datasheet's example
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Bosch's data sheet ("BMP180 Digital pressure sensor", BST-BMP180-DS000-09, revision 2.5) has it:
/// the chip id at 0xD0 reads 0x55; 22 bytes of calibration from 0xAA to 0xBF, eleven 16-bit words, the most significant
/// byte first (AC1, AC2, AC3 signed, AC4, AC5, AC6 unsigned, B1, B2, MB, MC, MD signed; section 3.4); the control
/// register at 0xF4 and the result at 0xF6 to 0xF8 (its memory map). <see cref="Open"/> waits 10 ms (the start-up time
/// after power-on), reads the chip id (anything but 0x55: false) and the calibration, of which no word may be 0 or
/// 0xFFFF (section 3.4: false too). Each <see cref="Read"/> starts a temperature conversion (0x2E to 0xF4), waits its
/// 4.5 ms, reads UT (two bytes), then starts a pressure conversion at the mode's oversampling (0x34 + oss × 64), waits
/// its time (4.5, 7.5, 13.5 or 25.5 ms: table 8) and reads UP (three bytes, shifted right by 8 - oss).
/// </para>
/// <para>
/// The temperature and the pressure are worked out from UT, UP and the calibration by the data sheet's integer
/// algorithm, step for step (section 3.5, figure 4: B5, B6, B3, B4, B7 and the rest, its divisions by powers of two as
/// arithmetic shifts, which round toward minus infinity as Bosch's own code does), in 32-bit integers, signed and
/// unsigned where it says: no 64-bit arithmetic and no floating point, and the same numbers on an Uno as on a Pico.
/// <see cref="CompensateTemperature"/> and <see cref="CompensatePressure"/> are that algorithm, static, and give the
/// data sheet's example (UT 27898 and UP 23843 at oss 0, with its calibration) as 15.0 °C and 69964 Pa.
/// <see cref="CelsiusHundredths"/> is B5 × 10 / 16, the data sheet's T (in tenths) with one more digit.
/// </para>
/// <para>
/// A struct of 36 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says
/// false, and a <see cref="Read"/> that fails (no answer, or a calibration that gives a division by 0: no BMP180's)
/// says false and leaves the values as they were. <see cref="Open"/> waits 10 ms and <see cref="Read"/> 10 to 31 ms, so
/// an interrupt handler cannot call them. The BMP180 is a 3.3 V chip (3.6 V at most): on a 5 V board use a module with
/// a regulator and level shifting.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.WriteRead"/> and <see cref="Timing"/>. The algorithm and
/// <see cref="Bmp180Calibration"/> run on .NET too.
/// </para>
/// </remarks>
public struct Bmp180
{
    /// <summary>The BMP180's address, which it cannot change.</summary>
    public const int Address = 0x77;

    // the registers (the data sheet's "Global memory map and register description")
    private const int CalibrationStart = 0xAA;  // to 0xBF
    private const int ChipIdRegister = 0xD0;
    private const int ControlRegister = 0xF4;
    private const int ResultRegister = 0xF6;    // MSB, LSB, XLSB

    private const int Bmp180Id = 0x55;
    private const int Temperature = 0x2E;       // the control register's value for a temperature
    private const int Pressure = 0x34;          // + oss << 6 for a pressure

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _oss;
    private Bmp180Calibration _calibration;
    private int _hundredths;
    private int _pascals;

    /// <summary>
    /// The BMP180 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Bmp180(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
        _calibration = default;
    }

    /// <summary>
    /// Checks the chip id and reads the calibration; each <see cref="Read"/> then measures the pressure in
    /// <paramref name="mode"/> (standard, 2 samples, unless said). True when a BMP180 answered; false when nothing answers
    /// or another chip does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Bmp180Mode mode = Bmp180Mode.Standard)
    {
        _open = false;
        Timing.DelayMilliseconds(10);          // the start-up time after power-on, at most (table 6)
        Span<byte> bytes = stackalloc byte[22];
        if (!I2cRegisters.Read(_bus, _address, ChipIdRegister, bytes[..1]) || bytes[0] != Bmp180Id
            || !I2cRegisters.Read(_bus, _address, CalibrationStart, bytes))
        {
            return false;
        }

        // a word of 0 or 0xFFFF is no calibration (section 3.4)
        for (var i = 0; i < 22; i += 2)
        {
            var word = bytes[i] << 8 | bytes[i + 1];
            if (word is 0 or 0xFFFF)
            {
                return false;
            }
        }

        _calibration = new Bmp180Calibration(bytes);
        _oss = (byte)((int)mode & 3);
        _open = true;
        return true;
    }

    /// <summary>
    /// Measures the temperature and then the pressure, in 10 to 31 ms (the mode's). True when it did; false before
    /// <see cref="Open"/> or when the chip does not answer, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[3];
        if (!_open || !Convert(Temperature, 5, data[..2]))
        {
            return false;
        }

        var ut = data[0] << 8 | data[1];
        if (!Convert(Pressure | _oss << 6, WaitMilliseconds((Bmp180Mode)_oss), data))
        {
            return false;
        }

        var up = (data[0] << 16 | data[1] << 8 | data[2]) >> (8 - _oss);
        var tenths = CompensateTemperature(ut, _calibration, out var b5);
        var pascals = CompensatePressure(up, b5, _oss, _calibration);
        if (tenths == int.MinValue || pascals == int.MinValue)
        {
            return false;
        }

        _hundredths = (b5 * 10 + 8) >> 4;
        _pascals = pascals;
        return true;
    }

    /// <summary>The mode <see cref="Open"/> set.</summary>
    public readonly Bmp180Mode Mode => (Bmp180Mode)_oss;

    /// <summary>The calibration <see cref="Open"/> read.</summary>
    public readonly Bmp180Calibration Calibration => _calibration;

    /// <summary>The temperature the last <see cref="Read"/> measured, in hundredths of a degree Celsius: 1500 is 15.00 °C.</summary>
    public readonly int CelsiusHundredths => _hundredths;

    /// <summary>The pressure the last <see cref="Read"/> measured, in pascals: 101325 at sea level on an average day.</summary>
    public readonly int Pascals => _pascals;

    /// <summary>
    /// The temperature in tenths of a degree for the raw <paramref name="ut"/> and <paramref name="calibration"/>, by the
    /// data sheet's algorithm (section 3.5): X1 = (UT - AC6) × AC5 / 2^15, X2 = MC × 2^11 / (X1 + MD), B5 = X1 + X2, T =
    /// (B5 + 8) / 2^4. <paramref name="b5"/> is B5, which the pressure needs. The data sheet's example: 27898 is 150 (15.0
    /// °C), B5 2400. <see cref="int.MinValue"/>, and B5 0, when X1 + MD is 0 (no BMP180's calibration).
    /// </summary>
    public static int CompensateTemperature(int ut, in Bmp180Calibration calibration, out int b5)
    {
        var x1 = ((ut - calibration.Ac6) * calibration.Ac5) >> 15;
        var divisor = x1 + calibration.Md;
        if (divisor == 0)
        {
            b5 = 0;
            return int.MinValue;
        }

        var x2 = (calibration.Mc << 11) / divisor;
        b5 = x1 + x2;
        return (b5 + 8) >> 4;
    }

    /// <summary>
    /// The pressure in pascals for the raw <paramref name="up"/> (already shifted right by 8 - oss), the temperature's
    /// <paramref name="b5"/>, the oversampling <paramref name="oss"/> (0 to 3) and <paramref name="calibration"/>, by the
    /// data sheet's algorithm (section 3.5), its unsigned steps (B4, B7) in <c>uint</c>. The data sheet's example: 23843
    /// at oss 0 with B5 2400 is 69964. <see cref="int.MinValue"/> when B4 is 0 (no BMP180's calibration).
    /// </summary>
    public static int CompensatePressure(int up, int b5, int oss, in Bmp180Calibration calibration)
    {
        oss &= 3;
        var b6 = b5 - 4000;
        var square = (b6 * b6) >> 12;
        var x1 = (calibration.B2 * square) >> 11;
        var x2 = (calibration.Ac2 * b6) >> 11;
        var x3 = x1 + x2;
        var b3 = (((calibration.Ac1 * 4 + x3) << oss) + 2) >> 2;
        x1 = (calibration.Ac3 * b6) >> 13;
        x2 = (calibration.B1 * square) >> 16;
        x3 = (x1 + x2 + 2) >> 2;
        var b4 = (uint)calibration.Ac4 * (uint)(x3 + 32768) >> 15;
        if (b4 == 0)
        {
            return int.MinValue;
        }

        var b7 = ((uint)up - (uint)b3) * (uint)(50000 >> oss);
        var p = b7 < 0x80000000 ? (int)((b7 << 1) / b4) : (int)((b7 / b4) << 1);
        x1 = (p >> 8) * (p >> 8);
        x1 = (x1 * 3038) >> 16;
        x2 = (-7357 * p) >> 16;
        return p + ((x1 + x2 + 3791) >> 4);
    }

    /// <summary>
    /// How long a pressure conversion takes in <paramref name="mode"/>, in whole milliseconds, at most (data sheet table 8:
    /// 4.5, 7.5, 13.5, 25.5 ms): 5, 8, 14 or 26.
    /// </summary>
    public static int WaitMilliseconds(Bmp180Mode mode) => ((int)mode & 3) switch
    {
        0 => 5,
        1 => 8,
        2 => 14,
        _ => 26,
    };

    /// <summary>Writes <paramref name="command"/> to the control register, waits and reads the result.</summary>
    private readonly bool Convert(int command, int milliseconds, Span<byte> result)
    {
        if (!I2cRegisters.Write(_bus, _address, ControlRegister, command))
        {
            return false;
        }

        Timing.DelayMilliseconds(milliseconds);
        return I2cRegisters.Read(_bus, _address, ResultRegister, result);
    }
}

/// <summary>
/// A BMP180's calibration, the eleven words it keeps from 0xAA (Bosch's data sheet, BST-BMP180-DS000-09, section 3.4,
/// table 5), which <see cref="Bmp180.Open"/> reads.
/// </summary>
public readonly struct Bmp180Calibration
{
    /// <summary>AC1, AC2, AC3 (signed).</summary>
    public readonly short Ac1, Ac2, Ac3;

    /// <summary>AC4, AC5, AC6 (unsigned).</summary>
    public readonly ushort Ac4, Ac5, Ac6;

    /// <summary>B1, B2, MB, MC, MD (signed).</summary>
    public readonly short B1, B2, Mb, Mc, Md;

    /// <summary>
    /// The calibration from the 22 bytes read from 0xAA on, each word the most significant byte first; all 0 from fewer
    /// bytes.
    /// </summary>
    public Bmp180Calibration(ReadOnlySpan<byte> registers)
    {
        if (registers.Length < 22)
        {
            return;
        }

        Ac1 = (short)(registers[0] << 8 | registers[1]);
        Ac2 = (short)(registers[2] << 8 | registers[3]);
        Ac3 = (short)(registers[4] << 8 | registers[5]);
        Ac4 = (ushort)(registers[6] << 8 | registers[7]);
        Ac5 = (ushort)(registers[8] << 8 | registers[9]);
        Ac6 = (ushort)(registers[10] << 8 | registers[11]);
        B1 = (short)(registers[12] << 8 | registers[13]);
        B2 = (short)(registers[14] << 8 | registers[15]);
        Mb = (short)(registers[16] << 8 | registers[17]);
        Mc = (short)(registers[18] << 8 | registers[19]);
        Md = (short)(registers[20] << 8 | registers[21]);
    }
}

/// <summary>
/// The BMP180's pressure modes, each an oversampling (Bosch's data sheet, table 3, "oversampling_setting"): more samples
/// are finer and slower.
/// </summary>
public enum Bmp180Mode
{
    /// <summary>Ultra low power: 1 sample, 4.5 ms, about 6 Pa of noise.</summary>
    UltraLowPower = 0,

    /// <summary>Standard: 2 samples, 7.5 ms, about 5 Pa.</summary>
    Standard = 1,

    /// <summary>High resolution: 4 samples, 13.5 ms, about 4 Pa.</summary>
    HighResolution = 2,

    /// <summary>Ultra high resolution: 8 samples, 25.5 ms, about 3 Pa.</summary>
    UltraHighResolution = 3,
}
