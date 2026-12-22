using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Sensirion SHT4x temperature and humidity sensor (the SHT40, SHT41 and SHT45: the same commands, ±0.2 to ±0.1 °C)
/// on an I2C bus, at address 0x44 (the "AD1B" parts, the modules' usual one), 0x45 ("BD1B") or 0x46 ("CD1B"). Make one,
/// <see cref="Open"/> it, then each <see cref="Read"/> measures once:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var air = new Sht4x(bus: 0);                    // or new Sht4x(bus: 0, Sht4xAddress.Bd1b)
/// if (air.Open() &amp;&amp; air.Read())
/// {
///     Console.WriteLine($"{air.CelsiusHundredths} {air.HumidityHundredths}");     // 2500 4500: 25.00 °C, 45.00 %
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Sensirion's datasheet ("SHT4x", Version 6.4, section 4, "Digital Interface Description") has it: its
/// commands are one byte, and each answer comes in pairs of bytes, the most significant first, each pair followed by its
/// CRC, the <see cref="Crc8.Sensirion"/> of the SHT3x (polynomial 0x31, start 0xFF). <see cref="Open"/> resets the sensor
/// (0x94; then 1 ms, its reset time) and reads its serial number (0x89: two pairs, each with its CRC), to see that a
/// sensor answers whose CRCs are right. Each <see cref="Read"/> sends a measurement of the precision asked for (0xFD
/// high, 0xF6 medium, 0xE0 low), waits its longest time (8.3, 4.5 or 1.6 ms: the datasheet's "Measurement duration") and
/// reads six bytes: the temperature's two, their CRC, the humidity's two, their CRC. A sensor that has not finished does
/// not answer a read: then it waits 1 ms and reads again, up to five times.
/// </para>
/// <para>
/// The temperature is -45 + 175 × S_T / 65535 °C and the humidity -6 + 125 × S_RH / 65535 % (section 4.6, "Conversion of
/// Signal Output"), cut to 0 to 100 % as the datasheet advises: <see cref="ToCelsiusHundredths"/> and
/// <see cref="ToHumidityHundredths"/> work them out in hundredths, in 32-bit integers, cut toward 0;
/// <see cref="Celsius"/> and <see cref="Humidity"/> are <c>double</c>s, worked out when read. <see cref="Heater"/> runs
/// the heater (200, 110 or 20 mW, for 1 or 0.1 s), to drive off condensation, after which the sensor measures once at
/// high precision, which it keeps as a <see cref="Read"/> would; the datasheet keeps the heater on for at most a tenth of
/// the time.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap: three at once (0x44 to 0x46). Keep it in a local or a static field that is not
/// <c>readonly</c>. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said
/// false) <see cref="Read"/> and <see cref="Heater"/> say false, and one that fails (no answer, a CRC that does not
/// match) says false and leaves the values as they were. <see cref="Read"/> waits up to 9 ms and <see cref="Heater"/>
/// up to 1.1 s, so an interrupt handler cannot call them.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.Read"/> and <see cref="Timing"/>. <see cref="Sht31.Decode"/>
/// takes the six bytes apart (the SHT3x's are laid out the same); the conversions run on .NET too.
/// </para>
/// </remarks>
public struct Sht4x
{
    /// <summary>The address of an SHT4x "AD1B" (SHT40-AD1B, SHT41-AD1B, SHT45-AD1B): the modules' usual one.</summary>
    public const int Address = 0x44;

    // the commands (datasheet section 4.5, "Command Overview")
    private const byte MeasureHigh = 0xFD;
    private const byte MeasureMedium = 0xF6;
    private const byte MeasureLow = 0xE0;
    private const byte SerialNumber = 0x89;
    private const byte SoftReset = 0x94;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private ushort _temperature;               // S_T
    private ushort _humidity;                  // S_RH
    private uint _serial;

    /// <summary>
    /// The SHT4x at <paramref name="address"/> (0x44, 0x45 or 0x46) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Sht4x(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The SHT4x on <paramref name="bus"/> whose part number's address code is <paramref name="address"/>:
    /// <c>new Sht4x(bus: 0, Sht4xAddress.Bd1b)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Sht4x(int bus, Sht4xAddress address)
        : this(bus, (int)address)
    {
    }

    /// <summary>
    /// Resets the sensor and reads its serial number. True when it answered with CRCs that are right; false otherwise,
    /// and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        Timing.DelayMilliseconds(1);           // its power-up time, at most (section 3.1)
        if (!Command(SoftReset))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);
        Span<byte> data = stackalloc byte[6];
        if (!Command(SerialNumber) || !Answer(data, 1) || !Sht31.Decode(data, out var high, out var low))
        {
            return false;
        }

        _serial = (uint)high << 16 | (uint)low;
        _open = true;
        return true;
    }

    /// <summary>
    /// Measures once at <paramref name="precision"/> (high unless said), in up to 8.3 ms. True when it did; false before
    /// <see cref="Open"/>, when the sensor does not answer or sends a CRC that does not match, and then the values stay
    /// as they were.
    /// </summary>
    public bool Read(Sht4xPrecision precision = Sht4xPrecision.High)
    {
        return precision switch
        {
            Sht4xPrecision.Medium => Measure(MeasureMedium, 5),
            Sht4xPrecision.Low => Measure(MeasureLow, 2),
            _ => Measure(MeasureHigh, 9),
        };
    }

    /// <summary>
    /// Runs the heater at <paramref name="power"/>, then measures once at high precision, keeping the result as
    /// <see cref="Read"/> does (the temperature then is the heater's, not the air's). True when it did; false before
    /// <see cref="Open"/> or when the sensor does not answer. Waits the heater's 1 s or 0.1 s, and the measurement.
    /// </summary>
    public bool Heater(Sht4xHeater power)
    {
        // the pulse, at most 0.11 or 1.1 s (section 3.1), and the measurement's 8.3 ms
        var brief = power is Sht4xHeater.Milliwatts200For100Ms or Sht4xHeater.Milliwatts110For100Ms or Sht4xHeater.Milliwatts20For100Ms;
        return Measure((byte)power, brief ? 119 : 1109);
    }

    /// <summary>The sensor's serial number, which <see cref="Open"/> read.</summary>
    public readonly uint Serial => _serial;

    /// <summary>The temperature the last <see cref="Read"/> measured, in hundredths of a degree Celsius: 2500 is 25.00 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>The relative humidity the last <see cref="Read"/> measured, in hundredths of a percent, 0 to 10000: 4500 is 45.00 %.</summary>
    public readonly int HumidityHundredths => ToHumidityHundredths(_humidity);

    /// <summary>The temperature, in degrees Celsius: -45 + 175 × S_T / 65535.</summary>
    public readonly double Celsius => -45 + 175.0 * _temperature / 65535;

    /// <summary>The relative humidity, in percent: -6 + 125 × S_RH / 65535, cut to 0 to 100.</summary>
    public readonly double Humidity => Math.Clamp(-6 + 125.0 * _humidity / 65535, 0, 100);

    /// <summary>A raw temperature S_T in hundredths of a degree Celsius, cut toward 0: 26214 is 2500 (25.00 °C), 0 is -4500, 65535 is 13000.</summary>
    public static int ToCelsiusHundredths(int raw) => 17500 * (raw & 0xFFFF) / 65535 - 4500;

    /// <summary>
    /// A raw humidity S_RH in hundredths of a percent, cut toward 0 and to 0 to 10000: 26739 is 4500 (45.00 %), 0 is 0
    /// (-6 % cut to 0), 65535 is 10000 (119 % cut to 100).
    /// </summary>
    public static int ToHumidityHundredths(int raw) => Math.Clamp(12500 * (raw & 0xFFFF) / 65535 - 600, 0, 10000);

    /// <summary>Sends <paramref name="command"/>, waits <paramref name="milliseconds"/> and reads the measurement.</summary>
    private bool Measure(byte command, int milliseconds)
    {
        if (!_open || !Command(command))
        {
            return false;
        }

        Timing.DelayMilliseconds(milliseconds);
        Span<byte> data = stackalloc byte[6];
        if (!Answer(data, 1) || !Sht31.Decode(data, out var temperature, out var humidity))
        {
            return false;
        }

        _temperature = (ushort)temperature;
        _humidity = (ushort)humidity;
        return true;
    }

    private readonly bool Command(byte command) => I2c.Write(_bus, _address, stackalloc byte[] { command });

    /// <summary>Reads <paramref name="data"/>, again after <paramref name="milliseconds"/> while the sensor does not answer, up to five times.</summary>
    private readonly bool Answer(Span<byte> data, int milliseconds)
    {
        for (var attempt = 0; !I2c.Read(_bus, _address, data); attempt++)
        {
            if (attempt == 4)
            {
                return false;
            }

            Timing.DelayMilliseconds(milliseconds);
        }

        return true;
    }
}

/// <summary>The precisions (repeatabilities) of an SHT4x measurement (Sensirion's datasheet, "Command Overview").</summary>
public enum Sht4xPrecision
{
    /// <summary>High: 0xFD, up to 8.3 ms.</summary>
    High = 0,

    /// <summary>Medium: 0xF6, up to 4.5 ms.</summary>
    Medium = 1,

    /// <summary>Low: 0xE0, up to 1.6 ms.</summary>
    Low = 2,
}

/// <summary>
/// The SHT4x's heater settings, each a power and a time (Sensirion's datasheet, "Command Overview" and section 4.9,
/// "Heater Operation"); each value is the command's byte.
/// </summary>
public enum Sht4xHeater
{
    /// <summary>200 mW for 1 s (0x39).</summary>
    Milliwatts200For1S = 0x39,

    /// <summary>200 mW for 0.1 s (0x32).</summary>
    Milliwatts200For100Ms = 0x32,

    /// <summary>110 mW for 1 s (0x2F).</summary>
    Milliwatts110For1S = 0x2F,

    /// <summary>110 mW for 0.1 s (0x24).</summary>
    Milliwatts110For100Ms = 0x24,

    /// <summary>20 mW for 1 s (0x1E).</summary>
    Milliwatts20For1S = 0x1E,

    /// <summary>20 mW for 0.1 s (0x15).</summary>
    Milliwatts20For100Ms = 0x15,
}

/// <summary>
/// Where an SHT4x answers, by the address code in its part number (SHT40-AD1B and so on; Sensirion's datasheet,
/// "I2C address"): each part has one, fixed.
/// </summary>
public enum Sht4xAddress
{
    /// <summary>The "AD1B" parts (SHT40-AD1B, SHT41-AD1B, SHT45-AD1B): address 68, which modules write 0x44 (<see cref="Sht4x.Address"/>).</summary>
    Ad1b = 0x44,

    /// <summary>The "BD1B" parts (SHT40-BD1B): address 69 (0x45).</summary>
    Bd1b = 0x45,

    /// <summary>The "CD1B" parts (SHT40-CD1B): address 70 (0x46).</summary>
    Cd1b = 0x46,
}
