using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Lite-On LTR-390UV light and ultraviolet sensor on an I2C bus, at address 0x53, its only one: daylight in lux, and
/// the UV index, one after the other. Make one, <see cref="Open"/> it, then measure either when you want it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var sun = new Ltr390(bus: 0);
/// if (sun.Open() &amp;&amp; sun.ReadUv() &amp;&amp; sun.ReadLight())
/// {
///     Console.WriteLine($"UV index {sun.UvIndex}, {sun.Lux} lx");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Not a guard for your skin: the sensor's UV index is ±1 below 5 and ±20 % above (section 4.5), with its bare chip
/// facing the sky; glass and most plastics keep UV out, so behind a window or a cover it says too little.
/// </para>
/// <para>
/// What it does, as Lite-On's datasheet ("LTR-390UV-01", DS86-2015-0004, V1.1) has it, its register set (section 6):
/// MAIN_CTRL at 0x00 (bit 1 on, bit 3 UV instead of light), the resolution and rate at 0x04, the gain at 0x05, the
/// part's id at 0x06 (its upper four bits 0xB), MAIN_STATUS at 0x07 (bit 3: new data, which reading it clears), the
/// light's 20 bits at 0x0D and the UV's at 0x10, least significant byte first. <see cref="Open"/> only looks for the
/// part's id. Each measurement puts the sensor in standby, clears an old new-data bit, writes the settings of its kind,
/// starts it, asks every 10 ms whether the data are there, takes them and puts it in standby again. It waits for them
/// as long as the start (10 ms), one period and the conversion with a third more: the datasheet gives the conversion no
/// longest.
/// </para>
/// <para>
/// The light: 18 bits, 100 ms, at the gain <see cref="Open"/> was given; 0.6 × count / gain lux (section 7.1, with no
/// window), so a gain of 3 reaches 52000 lx in steps of 0.2, and full sun needs 1. The UV: 20 bits, 400 ms, a gain of 18,
/// for which the datasheet gives 2300 counts a UV index (section 4.5 and figure 4.6), so that is the one the driver uses.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) the reads say
/// false, and one that fails leaves its value as it was. <see cref="ReadLight"/> waits some 110 ms (0.35 s at most) and
/// <see cref="ReadUv"/> some 410 ms (1.05 s at most), so an interrupt handler cannot call them. Between them the sensor
/// sleeps (1 µA). It takes 1.7 to 3.6 V.
/// </para>
/// <para>
/// Left out: the interrupt and its thresholds, other resolutions and measuring continuously. Plain C# over
/// <see cref="I2c"/> and <see cref="Timing"/>; the conversions run on .NET too.
/// </para>
/// </remarks>
public struct Ltr390
{
    /// <summary>The LTR-390UV's address, which it cannot change.</summary>
    public const int Address = 0x53;

    // the registers (datasheet section 6)
    private const int MainControl = 0x00;
    private const int MeasurementRate = 0x04;
    private const int GainRange = 0x05;
    private const int PartId = 0x06;
    private const int MainStatus = 0x07;
    private const int LightData = 0x0D;
    private const int UvData = 0x10;

    private const int Standby = 0x00;
    private const int LightOn = 0x02;           // MAIN_CTRL: ALS/UVS Enable
    private const int UvOn = 0x0A;              // and UVS_Mode
    private const int NewData = 0x08;           // MAIN_STATUS
    private const int LightRate = 0x23;         // 18 bits (100 ms), one every 200 ms
    private const int UvRate = 0x04;            // 20 bits (400 ms), one every 500 ms
    private const int UvGain = 0x04;            // 18
    private const int UvCounts = 2300;          // a UV index, at 20 bits and a gain of 18 (section 4.5)
    private const int MostLight = 0x3FFFF;      // 18 bits

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Ltr390() is the usual one on bus 0
    private bool _open;
    private byte _gain;                         // Ltr390Gain
    private int _light;
    private int _uv;

    /// <summary>
    /// The LTR-390UV on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent
    /// until <see cref="Open"/>.
    /// </summary>
    public Ltr390(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Looks for the sensor, and keeps the <paramref name="gain"/> for <see cref="ReadLight"/> (3 unless told: up to
    /// 52000 lx). True when an LTR-390UV answered; false when nothing does or another chip, and then the reads say
    /// false. It does not wait.
    /// </summary>
    public bool Open(Ltr390Gain gain = Ltr390Gain.Three)
    {
        Span<byte> id = stackalloc byte[1];
        _gain = (byte)gain;
        _open = I2cRegisters.Read(_bus, At, PartId, id) && id[0] >> 4 == 0xB && I2cRegisters.Write(_bus, At, MainControl, Standby);
        return _open;
    }

    /// <summary>
    /// Measures the light once, in some 110 ms. True when it did; false before <see cref="Open"/>, when the sensor does not
    /// answer or has not measured in 0.35 s, and then <see cref="Lux"/> stays as it was.
    /// </summary>
    public bool ReadLight() => Measure(LightOn, LightRate, _gain, LightData, 35, ref _light);

    /// <summary>
    /// Measures the ultraviolet once, in some 410 ms. True when it did; false before <see cref="Open"/>, when the
    /// sensor does not answer or has not measured in 1.05 s, and then <see cref="UvIndex"/> stays as it was.
    /// </summary>
    public bool ReadUv() => Measure(UvOn, UvRate, UvGain, UvData, 105, ref _uv);

    /// <summary>The light the last <see cref="ReadLight"/> measured, in lux, rounded. Too little when <see cref="Saturated"/>.</summary>
    public readonly int Lux => (MilliLux + 500) / 1000;

    /// <summary>The light, in thousandths of a lux.</summary>
    public readonly int MilliLux => ToMilliLux(_light, (Ltr390Gain)_gain);

    /// <summary>Whether the light was more than the gain can tell: open it again with a smaller one.</summary>
    public readonly bool Saturated => _light >= MostLight;

    /// <summary>The UV index the last <see cref="ReadUv"/> measured, rounded: 0 to 2 is low, 3 to 5 moderate, 6 and more needs shade.</summary>
    public readonly int UvIndex => (UvIndexHundredths + 50) / 100;

    /// <summary>The UV index in hundredths: 550 is 5.5.</summary>
    public readonly int UvIndexHundredths => ToUvIndexHundredths(_uv);

    /// <summary>The light's raw count, 0 to 262143.</summary>
    public readonly int LightCounts => _light;

    /// <summary>The ultraviolet's raw count, 0 to 1048575.</summary>
    public readonly int UvCount => _uv;

    /// <summary>A light count of 18 bits in thousandths of a lux at <paramref name="gain"/>, cut toward 0: 600 × count / gain (datasheet section 7.1). 1000 at 3 is 200000 (200 lx).</summary>
    public static int ToMilliLux(int counts, Ltr390Gain gain) => (counts & MostLight) * 600 / Times(gain);

    /// <summary>A UV count of 20 bits at a gain of 18 in hundredths of the UV index, cut toward 0: 2300 is 100 (an index of 1, datasheet section 4.5).</summary>
    public static int ToUvIndexHundredths(int counts) => (counts & 0xFFFFF) * 100 / UvCounts;

    private static int Times(Ltr390Gain gain) => gain switch
    {
        Ltr390Gain.One => 1,
        Ltr390Gain.Six => 6,
        Ltr390Gain.Nine => 9,
        Ltr390Gain.Eighteen => 18,
        _ => 3,
    };

    /// <summary>One measurement of either kind, from standby to standby; <paramref name="tries"/> looks for it, 10 ms apart.</summary>
    private readonly bool Measure(int mode, int rate, int gain, int register, int tries, ref int counts)
    {
        // reading the status clears a new-data bit left from before, whichever kind of data it was for
        Span<byte> bytes = stackalloc byte[3];
        if (!_open || !Put(MainControl, Standby) || !I2cRegisters.Read(_bus, At, MainStatus, bytes[..1])
            || !Put(MeasurementRate, rate) || !Put(GainRange, gain) || !Put(MainControl, mode))
        {
            return false;
        }

        for (var attempt = 0; attempt < tries; attempt++)
        {
            Timing.DelayMilliseconds(10);
            if (!I2cRegisters.Read(_bus, At, MainStatus, bytes[..1]))
            {
                return false;
            }

            if ((bytes[0] & NewData) != 0)
            {
                var read = I2cRegisters.Read(_bus, At, register, bytes);
                if (read)
                {
                    counts = (bytes[2] & 0x0F) << 16 | bytes[1] << 8 | bytes[0];
                }

                Put(MainControl, Standby);
                return read;
            }
        }

        Put(MainControl, Standby);
        return false;
    }

    private readonly bool Put(int register, int value) => I2cRegisters.Write(_bus, At, register, value);
}

/// <summary>An <see cref="Ltr390"/>'s gains for the light (Lite-On's datasheet, section 6.3).</summary>
public enum Ltr390Gain
{
    /// <summary>1: for full sun, up to 157000 lx.</summary>
    One = 0,

    /// <summary>3, the chip's own: up to 52000 lx.</summary>
    Three = 1,

    /// <summary>6: up to 26000 lx.</summary>
    Six = 2,

    /// <summary>9: up to 17000 lx.</summary>
    Nine = 3,

    /// <summary>18: up to 8700 lx.</summary>
    Eighteen = 4,
}
