using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Texas Instruments ADS1115 analog-to-digital converter (16 bits, four inputs; an ADS1015, its 12-bit sibling, works
/// the same way) on an I2C bus, at address 0x48 (ADDR to GND, the modules' usual one), 0x49 (to VDD), 0x4A (to SDA) or
/// 0x4B (to SCL). Make one with its range, <see cref="Open"/> it, then each <see cref="Read(int)"/> converts an input once:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
/// var adc = new Ads1115(bus: 1, range: 4096);     // ±4.096 V
/// if (adc.Open())
/// {
///     Console.WriteLine($"{adc.Read(0)} {adc.Millivolts(0)} mV");                 // 8000 1000 mV
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as TI's ADS111x datasheet (SBAS444) has it: 16-bit registers, written as their number and two bytes,
/// most significant first, read as their number, a repeated start and two bytes (section 9.6.1). <see cref="Open"/>
/// reads the configuration register (0x01) to see that it answers. Each <see cref="Read(int)"/> writes the configuration
/// (section 9.6.3, table 8): OS 1 (start one conversion), the input (MUX: AIN0 to AIN3 against GND, or a pair for
/// <see cref="ReadDifferential(int, int)"/>), the range (PGA: ±6.144, 4.096, 2.048, 1.024, 0.512 or 0.256 V), single-shot mode,
/// 128 samples a second, the comparator off: 0xC383 for AIN0 at ±4.096 V (<see cref="Configuration(int, int)"/>). Then it waits
/// the 7.8 ms of a conversion and some (9 ms), reads the configuration while OS says it is still converting (section
/// 9.4.2), up to five times 1 ms apart, and reads the conversion register (0x00): signed, 32768 the range (section
/// 9.3.3: at ±4.096 V a step is 125 µV). An ADS1015 sends 12 bits in the upper bits of the same register, so the same
/// numbers mean the same voltage, in steps of 16; it converts faster at the same setting (1600 a second).
/// </para>
/// <para>
/// Another data rate is a reading's own: <see cref="Read(int, int)"/>, <see cref="ReadDifferential(int, int, int)"/> and
/// <see cref="Millivolts(int, int)"/> take the samples a second (DR: 8, 16, 32, 64, 128, 250, 475 or 860; another
/// number, the slowest of them that is as fast, 860 at most: <see cref="DataRate"/>) and wait that conversion's time and
/// a tenth more (the data rate is within ±10 %: section 7.5), 1.28 ms at 860 a second, 137.5 ms at 8
/// (<see cref="ConversionMicroseconds"/>), then read OS as above. A faster rate reads sooner and with more noise (the
/// datasheet's noise tables). The rate is a parameter of the reading, not a setting the struct keeps, so the struct stays
/// 4 bytes and a program that reads at 128 a second as before is built as before, byte for byte.
/// </para>
/// <para>
/// The range is the largest voltage the converter reads, not what an input may take: an input must stay between GND -
/// 0.3 V and VDD + 0.3 V whatever the range (section 7.1), so at a 3.3 V supply ±6.144 V does not let 5 V in.
/// <see cref="ToMillivolts"/> turns a reading into millivolts (8000 at ±4.096 V is 1000 mV) and runs on .NET too, as
/// <see cref="Configuration(int, int)"/> does; <see cref="Volts"/> is a <c>double</c>, worked out when called, so a program that
/// calls only the integers has no floating point of it.
/// </para>
/// <para>
/// A struct of 4 bytes and no heap: four at once (0x48 to 0x4B), on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Open"/> changes it, and a copy of a <c>readonly</c> field would
/// forget it. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said
/// false), when the converter does not answer or does not finish, and for an input it does not have, a reading is
/// <see cref="int.MinValue"/> (<see cref="Volts"/> NaN). A reading waits about 10 ms, so an interrupt handler cannot
/// take one.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, its configuration words (every input and range) and its conversion to
/// millivolts, against the datasheet's tables. Builds for each chip, runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.WriteRead"/> and <see cref="Timing"/>: ChipSharp compiles what
/// a program calls of it with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Ads1115
{
    /// <summary>The address of an ADS1115 whose ADDR is on GND; 0x49 on VDD, 0x4A on SDA, 0x4B on SCL.</summary>
    public const int Address = 0x48;

    // the registers
    private const int ConversionRegister = 0x00;
    private const int ConfigurationRegister = 0x01;

    private const int Start = 0x8000;          // OS: written 1, starts a conversion; read 1, none is going on

    // the configuration but OS, MUX and PGA: single-shot (MODE 1), 128 samples a second (DR 100), no comparator (11)
    private const int Fixed = 0x0100 | 0x0080 | 0x0003;

    private readonly byte _bus;
    private readonly byte _address;
    private readonly byte _gain;               // PGA, 0 to 5
    private bool _open;

    /// <summary>
    /// The ADS1115 at <paramref name="address"/> (0x48 to 0x4B) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up, reading ±<paramref name="range"/> mV: 6144, 4096, 2048, 1024, 512 or 256 (another value, the smallest
    /// of them that holds it, 6144 at most). Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ads1115(int bus, int address = Address, int range = 4096)
    {
        _bus = (byte)bus;
        _address = (byte)address;
        _gain = (byte)Gain(range);
    }

    /// <summary>
    /// The ADS1115 on <paramref name="bus"/> whose ADDR pin is wired as <paramref name="address"/> says, reading
    /// ±<paramref name="range"/> mV, as <see cref="Ads1115(int, int, int)"/> makes it:
    /// <c>new Ads1115(bus: 0, Ads1115Address.Vdd)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ads1115(int bus, Ads1115Address address, int range = 4096)
        : this(bus, (int)address, range)
    {
    }

    /// <summary>True when the converter answers; false when nothing does, and then each reading is <see cref="int.MinValue"/>.</summary>
    public bool Open()
    {
        _open = I2cRegisters.ReadWord(_bus, _address, ConfigurationRegister, out _);
        return _open;
    }

    /// <summary>The range the readings are in, in millivolts: ±6144, 4096, 2048, 1024, 512 or 256, which 32768 is.</summary>
    public readonly int Range => FullScale(_gain);

    /// <summary>
    /// Converts <paramref name="channel"/> (AIN0 to AIN3: 0 to 3) against GND once: -32768 to 32767, 32768 the
    /// <see cref="Range"/>; <see cref="int.MinValue"/> for another channel, before <see cref="Open"/> or when the
    /// converter does not answer.
    /// </summary>
    public readonly int Read(int channel) => (uint)channel < 4 ? Convert(4 + channel) : int.MinValue;

    /// <summary>
    /// Converts the voltage of <paramref name="positive"/> against <paramref name="negative"/> once, for the pairs the
    /// converter has: 0 and 1, 0 and 3, 1 and 3, 2 and 3; as <see cref="Read(int)"/>, and <see cref="int.MinValue"/> for
    /// another pair.
    /// </summary>
    public readonly int ReadDifferential(int positive, int negative) =>
        Convert(positive == 0 && negative == 1 ? 0
            : positive == 0 && negative == 3 ? 1
            : positive == 1 && negative == 3 ? 2
            : positive == 2 && negative == 3 ? 3
            : -1);

    /// <summary>
    /// Converts <paramref name="channel"/> (0 to 3) once, as <see cref="Read(int)"/>, in millivolts, rounded down (at ±4.096 V,
    /// steps of 0.125 mV); <see cref="int.MinValue"/> when <see cref="Read(int)"/> is.
    /// </summary>
    public readonly int Millivolts(int channel)
    {
        var raw = Read(channel);
        return raw == int.MinValue ? raw : ToMillivolts(raw, Range);
    }

    /// <summary>Converts <paramref name="channel"/> (0 to 3) once, as <see cref="Read(int)"/>, in volts; NaN when <see cref="Read(int)"/> is <see cref="int.MinValue"/>.</summary>
    public readonly double Volts(int channel)
    {
        var raw = Read(channel);
        return raw == int.MinValue ? double.NaN : raw * Range / 32_768_000.0;
    }

    /// <summary>
    /// As <see cref="Read(int)"/>, at <paramref name="samplesPerSecond"/> (8, 16, 32, 64, 128, 250, 475 or 860; another
    /// number, the slowest of them that is as fast: <see cref="DataRate"/>): <c>adc.Read(0, 860)</c> waits about 1.3 ms.
    /// </summary>
    public readonly int Read(int channel, int samplesPerSecond) =>
        (uint)channel < 4 ? Convert(4 + channel, samplesPerSecond) : int.MinValue;

    /// <summary>As <see cref="ReadDifferential(int, int)"/>, at <paramref name="samplesPerSecond"/> (see <see cref="Read(int, int)"/>).</summary>
    public readonly int ReadDifferential(int positive, int negative, int samplesPerSecond) =>
        Convert(positive == 0 && negative == 1 ? 0
            : positive == 0 && negative == 3 ? 1
            : positive == 1 && negative == 3 ? 2
            : positive == 2 && negative == 3 ? 3
            : -1, samplesPerSecond);

    /// <summary>As <see cref="Millivolts(int)"/>, at <paramref name="samplesPerSecond"/> (see <see cref="Read(int, int)"/>).</summary>
    public readonly int Millivolts(int channel, int samplesPerSecond)
    {
        var raw = Read(channel, samplesPerSecond);
        return raw == int.MinValue ? raw : ToMillivolts(raw, Range);
    }

    /// <summary>
    /// The data rate the converter takes for <paramref name="samplesPerSecond"/>: the slowest of its 8, 16, 32, 64, 128,
    /// 250, 475 and 860 samples a second that is as fast, 8 below it and 860 above it (100 is 128, 1000 is 860).
    /// </summary>
    public static int DataRate(int samplesPerSecond)
    {
        var code = RateCode(samplesPerSecond);
        return code < 5 ? 8 << code : code == 5 ? 250 : code == 6 ? 475 : 860;
    }

    /// <summary>
    /// How long a reading at <paramref name="samplesPerSecond"/> waits before it reads OS, in microseconds: a conversion
    /// at its <see cref="DataRate"/> and a tenth more, rounded up (8594 at 128 a second, 1280 at 860, 137500 at 8).
    /// </summary>
    public static int ConversionMicroseconds(int samplesPerSecond)
    {
        var rate = DataRate(samplesPerSecond);
        return (1_100_000 + rate - 1) / rate;
    }

    /// <summary>
    /// As <see cref="Configuration(int, int)"/>, at <paramref name="samplesPerSecond"/> (DR, bits 7-5: 0 for 8 a second
    /// to 7 for 860): 0xC3E3 for 4 (AIN0) at 4096 and 860 a second, 0xC383 at 128 as the other.
    /// </summary>
    public static int Configuration(int mux, int range, int samplesPerSecond) =>
        Start | (mux & 7) << 12 | Gain(range) << 9 | 0x0100 | RateCode(samplesPerSecond) << 5 | 0x0003;

    /// <summary>
    /// The configuration word that converts <paramref name="mux"/> once (MUX: 0 to 3 the pairs AIN0-AIN1, AIN0-AIN3,
    /// AIN1-AIN3, AIN2-AIN3; 4 to 7 AIN0 to AIN3 against GND) in the range ±<paramref name="range"/> mV, single-shot,
    /// 128 samples a second, the comparator off: 0xC383 for 4 (AIN0) at 4096.
    /// </summary>
    public static int Configuration(int mux, int range) => Start | (mux & 7) << 12 | Gain(range) << 9 | Fixed;

    /// <summary>
    /// A reading in millivolts, in the range ±<paramref name="range"/> mV, rounded down: 8000 at 4096 is 1000; 16000 at
    /// 2048 is 1000; -32768 at 4096 is -4096.
    /// </summary>
    public static int ToMillivolts(int raw, int range) => (raw * range) >> 15;

    /// <summary>One conversion of <paramref name="mux"/>; <see cref="int.MinValue"/> when it fails.</summary>
    private readonly int Convert(int mux)
    {
        if (!_open || mux < 0
            || !I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, Configuration(mux, Range)))
        {
            return int.MinValue;
        }

        // 1/128 s and 10 %, then while OS says it converts
        Timing.DelayMilliseconds(9);
        for (var wait = 0; ; wait++)
        {
            if (!I2cRegisters.ReadWord(_bus, _address, ConfigurationRegister, out var configuration))
            {
                return int.MinValue;
            }

            if ((configuration & Start) != 0)
            {
                break;
            }

            if (wait == 4)
            {
                return int.MinValue;
            }

            Timing.DelayMilliseconds(1);
        }

        return I2cRegisters.ReadWord(_bus, _address, ConversionRegister, out var raw) ? (short)raw : int.MinValue;
    }

    /// <summary>
    /// One conversion of <paramref name="mux"/> at <paramref name="samplesPerSecond"/>, as <see cref="Convert(int)"/>
    /// (which stays as it was, so that a program at 128 a second is built as before) but with its rate's wait.
    /// </summary>
    private readonly int Convert(int mux, int samplesPerSecond)
    {
        if (!_open || mux < 0
            || !I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, Configuration(mux, Range, samplesPerSecond)))
        {
            return int.MinValue;
        }

        Timing.DelayMicroseconds(ConversionMicroseconds(samplesPerSecond));
        for (var wait = 0; ; wait++)
        {
            if (!I2cRegisters.ReadWord(_bus, _address, ConfigurationRegister, out var configuration))
            {
                return int.MinValue;
            }

            if ((configuration & Start) != 0)
            {
                break;
            }

            if (wait == 4)
            {
                return int.MinValue;
            }

            Timing.DelayMilliseconds(1);
        }

        return I2cRegisters.ReadWord(_bus, _address, ConversionRegister, out var raw) ? (short)raw : int.MinValue;
    }

    /// <summary>DR's code (0 to 7) of the slowest data rate that is at least <paramref name="samplesPerSecond"/>, 7 at most.</summary>
    private static int RateCode(int samplesPerSecond) =>
        samplesPerSecond <= 8 ? 0
        : samplesPerSecond <= 16 ? 1
        : samplesPerSecond <= 32 ? 2
        : samplesPerSecond <= 64 ? 3
        : samplesPerSecond <= 128 ? 4
        : samplesPerSecond <= 250 ? 5
        : samplesPerSecond <= 475 ? 6
        : 7;

    /// <summary>PGA's code of the smallest range that holds <paramref name="range"/> mV: 0 for ±6.144 V, 1 to 5 for ±4.096 to ±0.256 V.</summary>
    private static int Gain(int range)
    {
        if (range > 4096)
        {
            return 0;
        }

        var gain = 1;
        var full = 4096;
        while (gain < 5 && full >> 1 >= range)
        {
            full >>= 1;
            gain++;
        }

        return gain;
    }

    private static int FullScale(int gain) => gain == 0 ? 6144 : 8192 >> gain;
}

/// <summary>
/// Where an ADS1115 answers, by what its ADDR pin is wired to (TI's datasheet, SBAS444D, table 4, "ADDR Pin Connection
/// and Corresponding Slave Address").
/// </summary>
public enum Ads1115Address
{
    /// <summary>ADDR to GND: address 72, which modules write 0x48 (<see cref="Ads1115.Address"/>, the modules' usual).</summary>
    Gnd = 0x48,

    /// <summary>ADDR to VDD: address 73 (0x49).</summary>
    Vdd = 0x49,

    /// <summary>ADDR to SDA: address 74 (0x4A).</summary>
    Sda = 0x4A,

    /// <summary>ADDR to SCL: address 75 (0x4B).</summary>
    Scl = 0x4B,
}
