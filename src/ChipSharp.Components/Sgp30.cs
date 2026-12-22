using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Sensirion SGP30 air-quality sensor on an I2C bus, at address 0x58, its only one: how much of the volatile organic
/// compounds (VOCs: solvents, cooking, people) is in the air, and the CO2 that people who breathed out as much would have
/// left. Make one, <see cref="Open"/> it, then <see cref="Read"/> it once a second:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var air = new Sgp30(bus: 0);
/// air.Open();
/// while (true)
/// {
///     if (air.Read()) Console.WriteLine($"{air.Tvoc} ppb, {air.EquivalentCo2} ppm");   // false for its first 15 s
///     Timing.DelayMilliseconds(1000);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A hobby sensor, not a safety alarm: it does not know one gas from another, and it is not made to warn of carbon
/// monoxide, gas or smoke. <see cref="EquivalentCo2"/> is worked out from hydrogen and VOCs, not measured: for real CO2
/// there is the <see cref="Scd4x"/>.
/// </para>
/// <para>
/// What it does, as Sensirion's datasheet ("SGP30", Version 1.0, May 2020, D1) has it: its commands are 16 bits, the most
/// significant byte first, and each 16-bit word both ways has its CRC after it, the <see cref="Crc8.Sensirion"/> (section
/// 6.6). <see cref="Open"/> waits its power-up time (0.6 ms, table 6), reads its serial number (0x3682, 0.5 ms, three
/// words, section 6.5) and its feature set (0x202F, 10 ms: the top four bits are 0 for an SGP30, table 9), whose CRCs must
/// be right, and starts the air-quality measurement (0x2003, 10 ms). Each <see cref="Read"/> measures (0x2008, 12 ms, the
/// longest of table 10) and reads the two words, CO2-equivalent in ppm and TVOC in ppb.
/// </para>
/// <para>
/// Call <see cref="Read"/> every second, all the time: the sensor works out what clean air is from its own measurements,
/// and it is made for that rate (section 6.3). For the first 15 s after <see cref="Open"/> it gives 400 ppm and 0 ppb
/// whatever the air is; <see cref="Read"/> measures but says false then (<see cref="WarmingUp"/>). After that its
/// values are against what it has seen so far: a sensor that starts in bad air takes that for clean until it has seen
/// better. So a program may keep its <see cref="Baseline"/> (in <see cref="Settings"/>, say, once an hour) and give it
/// back after a start with <see cref="RestoreBaseline"/>; one kept from another sensor, or a very old one, makes the
/// readings wrong until the sensor's power has been off.
/// </para>
/// <para>
/// Water in the air changes what it reads: give it the air's humidity from another sensor with <see cref="Humidity"/>,
/// which turns a temperature and a relative humidity into grams of water a cubic meter
/// (<see cref="ToAbsoluteHumidity"/>, by a table worked out from the datasheet's formula in section 6.3, within 2 %
/// from -10 to 60 °C). The datasheet's own example, 25 °C and 50 %, says 11.8 g/m³; its formula gives 11.5, and so does
/// this.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that fails (no answer, a CRC that does not match) says false and leaves the values as they were.
/// <see cref="Open"/> waits 23 ms and <see cref="Read"/> 12 ms, so an interrupt handler cannot call them. The chip
/// takes 1.8 V: use a module with a regulator and level shifters.
/// </para>
/// <para>
/// Left out: the raw signals, the self-test, the inceptive baseline and the reset by a general call, which would reset
/// other chips on the bus too. Plain C# over <see cref="I2c"/>, <see cref="Timing"/> and
/// <see cref="Stopwatch.GetTimestamp"/>.
/// </para>
/// </remarks>
public struct Sgp30
{
    /// <summary>The SGP30's address, which it cannot change.</summary>
    public const int Address = 0x58;

    // the commands (datasheet table 10, and table 12 for the serial number)
    private const int SerialNumber = 0x3682;
    private const int FeatureSet = 0x202F;
    private const int InitAirQuality = 0x2003;
    private const int MeasureAirQuality = 0x2008;
    private const int GetBaseline = 0x2015;
    private const int PutBaseline = 0x201E;
    private const int AbsoluteHumidity = 0x2061;

    private const uint FixedMicroseconds = 15_000_000;   // how long it gives 400 ppm and 0 ppb (section 6.3)

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Sgp30() is the usual one on bus 0
    private bool _open;
    private bool _warm;
    private ushort _co2;
    private ushort _tvoc;
    private int _from;                          // when it was started, in microseconds

    /// <summary>
    /// The SGP30 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Sgp30(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Finds the sensor and starts its air-quality measurement afresh. True when an SGP30 answered with CRCs that are
    /// right; false otherwise, and then <see cref="Read"/> says false. The first true <see cref="Read"/> comes 15 s
    /// later.
    /// </summary>
    public bool Open()
    {
        _open = false;
        _warm = false;
        Timing.DelayMilliseconds(1);            // its power-up time is 0.6 ms at most (table 6)
        Span<ushort> words = stackalloc ushort[3];
        if (!Ask(SerialNumber, 1, words) || !Ask(FeatureSet, 10, words[..1]) || words[0] >> 12 != 0
            || !SensirionWords.Command(_bus, At, InitAirQuality))
        {
            return false;
        }

        Timing.DelayMilliseconds(10);
        _from = (int)Stopwatch.GetTimestamp();
        _open = true;
        return true;
    }

    /// <summary>
    /// Measures once, in 12 ms. True when it did; false in the first 15 s after <see cref="Open"/> (it measures all the
    /// same, as the sensor needs), before <see cref="Open"/>, when the sensor does not answer or a CRC does not match,
    /// and then the values stay as they were. Call it every second.
    /// </summary>
    public bool Read()
    {
        Span<ushort> words = stackalloc ushort[2];
        if (!_open || !Ask(MeasureAirQuality, 12, words))
        {
            return false;
        }

        if (!_warm)
        {
            if ((uint)((int)Stopwatch.GetTimestamp() - _from) < FixedMicroseconds + 1_000_000)
            {
                return false;                   // a second more, for the sensor's own clock
            }

            _warm = true;
        }

        _co2 = words[0];
        _tvoc = words[1];
        return true;
    }

    /// <summary>Whether the sensor is still in its first 15 s, when it gives no reading of the air: true from <see cref="Open"/> to the first <see cref="Read"/> that says true.</summary>
    public readonly bool WarmingUp => _open && !_warm;

    /// <summary>The volatile organic compounds the last <see cref="Read"/> measured, in parts per billion: 0 to 60000.</summary>
    public readonly int Tvoc => _tvoc;

    /// <summary>The CO2-equivalent the last <see cref="Read"/> measured, in parts per million, 400 to 60000: worked out from VOCs and hydrogen, not CO2; 0 before one.</summary>
    public readonly int EquivalentCo2 => _co2;

    /// <summary>
    /// Tells the sensor the air's temperature and relative humidity, in hundredths (2500 and 5000: 25 °C, 50 %), as an
    /// <see cref="Sht4x"/> beside it gives them, for its own correction. True when it took them; false before
    /// <see cref="Open"/> or when it does not answer. Tell it again when they change.
    /// </summary>
    public readonly bool Humidity(int celsiusHundredths, int humidityHundredths) =>
        _open && Tell(AbsoluteHumidity, Math.Max(ToAbsoluteHumidity(celsiusHundredths, humidityHundredths), 1));

    /// <summary>
    /// What the sensor takes for clean air now, as two numbers of its own to keep for <see cref="RestoreBaseline"/>.
    /// True when it gave them; false, and 0, in its first 15 s, before <see cref="Open"/>, when it does not answer or
    /// has none yet.
    /// </summary>
    public readonly bool Baseline(out ushort co2, out ushort tvoc)
    {
        co2 = 0;
        tvoc = 0;
        Span<ushort> words = stackalloc ushort[2];
        if (!_warm || !_open || !Ask(GetBaseline, 10, words) || words[0] == 0 || words[1] == 0)
        {
            return false;
        }

        co2 = words[0];
        tvoc = words[1];
        return true;
    }

    /// <summary>
    /// Gives the sensor back the numbers <see cref="Baseline"/> gave before its power went, right after <see cref="Open"/>.
    /// They are this sensor's own: another's make its readings wrong until its power has been off. True when it took them;
    /// false for a 0 (which is no baseline), before <see cref="Open"/> or when it does not answer.
    /// </summary>
    public readonly bool RestoreBaseline(ushort co2, ushort tvoc)
    {
        if (!_open || co2 == 0 || tvoc == 0)
        {
            return false;
        }

        // the two in the other order than they are read (section 6.3): TVOC, then CO2eq
        Span<byte> bytes = stackalloc byte[8];
        bytes[0] = PutBaseline >> 8;
        bytes[1] = PutBaseline & 0xFF;
        bytes[2] = (byte)(tvoc >> 8);
        bytes[3] = (byte)tvoc;
        bytes[4] = Crc8.Sensirion(bytes[2..4]);
        bytes[5] = (byte)(co2 >> 8);
        bytes[6] = (byte)co2;
        bytes[7] = Crc8.Sensirion(bytes[5..7]);
        var taken = I2c.Write(_bus, At, bytes);
        Timing.DelayMilliseconds(10);
        return taken;
    }

    /// <summary>
    /// The water in the air, in 256ths of a gram a cubic meter, at a temperature and a relative humidity in hundredths:
    /// 2500 and 5000 (25 °C, 50 %) is 2940 (11.48 g/m³). Outside -10 to 60 °C and 0 to 100 % the nearest of them is
    /// taken.
    /// </summary>
    public static int ToAbsoluteHumidity(int celsiusHundredths, int humidityHundredths)
    {
        var steps = Math.Clamp(celsiusHundredths, -1000, 6000) + 1000;     // hundredths above -10 °C
        var index = Math.Min(steps / 500, 13);
        var low = Saturated[index];
        var full = low + (Saturated[index + 1] - low) * (steps - index * 500) / 500;
        return full * Math.Clamp(humidityHundredths, 0, 10_000) / 10_000;
    }

    /// <summary>
    /// The water in air of 100 % humidity at -10, -5, ... 60 °C, in 256ths of a gram a cubic meter: 216.7 × 6.112 ×
    /// exp(17.62 T / (243.12 + T)) / (273.15 + T) (datasheet section 6.3), rounded. Constant data, in flash.
    /// </summary>
    private static ReadOnlySpan<ushort> Saturated => new ushort[]
        { 605, 873, 1241, 1739, 2402, 3276, 4414, 5880, 7748, 10105, 13052, 16704, 21193, 26667, 33292 };

    private readonly bool Tell(int command, int word)
    {
        var taken = SensirionWords.Command(_bus, At, command, word);
        Timing.DelayMilliseconds(10);
        return taken;
    }

    /// <summary>Sends <paramref name="command"/>, waits its longest time and reads its words.</summary>
    private readonly bool Ask(int command, int milliseconds, Span<ushort> words)
    {
        if (!SensirionWords.Command(_bus, At, command))
        {
            return false;
        }

        Timing.DelayMilliseconds(milliseconds);
        return SensirionWords.Read(_bus, At, words);
    }
}
