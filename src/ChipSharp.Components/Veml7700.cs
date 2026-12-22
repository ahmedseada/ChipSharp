using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Vishay VEML7700 light sensor on an I2C bus, at address 0x10, its only one: how bright it is to the eye, in lux, from
/// a moonless night to full sun. Make one, <see cref="Open"/> it, then each <see cref="Read"/> takes the latest
/// measurement:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var light = new Veml7700(bus: 0);
/// if (light.Open() &amp;&amp; light.Read()) Console.WriteLine($"{light.Lux} lx");
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Vishay's datasheet ("VEML7700", document 84286, Rev. 1.8, 28-Nov-2024) and application note
/// ("Designing the VEML7700 Into an Application", document 84323, 06-Mar-2025) have it: six registers of 16 bits, the
/// least significant byte first. ALS_CONF_0 (0x00) has the gain in bits 12:11, the integration time in bits 9:6 and the
/// shutdown in bit 0; 0x03 the power saving; 0x04 the light the eye sees and 0x05 the "white" channel, which sees
/// infrared too. <see cref="Open"/> shuts the chip down, turns the power saving off, starts it with its settings and
/// reads them back (a chip that keeps others: false), then waits for a first measurement: 2.5 ms, and the integration
/// time at its longest, 30 % over its name (the application note, "Command Code ALS_IT"). The chip has no sign for a
/// new measurement: after shutdown it still gives the last one from before.
/// </para>
/// <para>
/// A count is 0.0042 lx at the highest gain and the longest time, and twice that for each step down of either (the
/// application note's table): 0.5376 lx with the settings <see cref="Open"/> has unless told, which reach 35232 lx. Direct
/// sun is up to 120000 lx: take 25 ms for it, and a gain of 1 or 2 only in the dark, below 100 lx. For the gains of 1/4
/// and 1/8 the application note corrects the result by a curve, as the sensor gives too little in bright light (1500 lx for
/// 1658): <see cref="ToMilliLux"/> works that out in 32-bit integers, to 0.04 % of the note's formula, up to 140000 lx.
/// </para>
/// <para>
/// A struct of 10 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that fails leaves the values as they were. <see cref="Open"/> waits 38 ms to 1.05 s, by the
/// integration time (135 ms unless told), so an interrupt handler cannot call it; <see cref="Read"/> does not wait. It
/// takes 2.5 to 3.6 V.
/// </para>
/// <para>
/// Left out: the thresholds (this package has no interrupt pin) and the power-saving modes. Plain C# over
/// <see cref="I2c"/>; <see cref="ToMilliLux"/> runs on .NET too.
/// </para>
/// </remarks>
public struct Veml7700
{
    /// <summary>The VEML7700's address, which it cannot change.</summary>
    public const int Address = 0x10;

    // the registers (datasheet, "Command Register Format")
    private const int Configuration = 0x00;
    private const int PowerSaving = 0x03;
    private const int Ambient = 0x04;
    private const int WhiteChannel = 0x05;

    private const int ShutDown = 0x01;          // ALS_SD
    private const int Defined = 0x1BC1;         // the bits written: ALS_GAIN, ALS_IT and ALS_SD; the rest are reserved or the interrupt's
    private const int MostLux = 24_000;         // before its correction: 140000 lx, the most the chip can tell

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Veml7700() is the usual one on bus 0
    private bool _open;
    private byte _gain;                         // Veml7700Gain
    private byte _time;                         // Veml7700Time
    private ushort _counts;
    private ushort _white;

    /// <summary>
    /// The VEML7700 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent
    /// until <see cref="Open"/>.
    /// </summary>
    public Veml7700(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Starts the sensor with <paramref name="gain"/> and an integration of <paramref name="time"/> (1/8 and 100 ms unless
    /// told: 0 to 35000 lx in steps of half a lux), and waits for its first measurement. True when it took them; false when
    /// nothing answers or what does is no VEML7700, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Veml7700Gain gain = Veml7700Gain.Eighth, Veml7700Time time = Veml7700Time.Milliseconds100)
    {
        _open = false;
        _gain = (byte)gain;
        _time = (byte)time;

        // ALS_GAIN: 00 is 1, 01 is 2, 10 is 1/8, 11 is 1/4; ALS_IT: 0011 is 800 ms down to 0000 for 100, 1000 is 50,
        // 1100 is 25
        var gainBits = gain switch { Veml7700Gain.Two => 1, Veml7700Gain.One => 0, Veml7700Gain.Quarter => 3, _ => 2 };
        var timeBits = time switch { Veml7700Time.Milliseconds25 => 12, Veml7700Time.Milliseconds50 => 8, _ => 3 - ((int)time & 3) };
        var settings = gainBits << 11 | timeBits << 6;
        if (!Put(Configuration, settings | ShutDown) || !Put(PowerSaving, 0) || !Put(Configuration, settings)
            || !Get(Configuration, out var kept) || (kept & Defined) != settings)
        {
            return false;
        }

        // 2.5 ms to start, then the integration, which can take 30 % longer than its name
        Timing.DelayMilliseconds(5 + (800 >> _time) * 13 / 10);
        _open = true;
        return true;
    }

    /// <summary>
    /// Takes the latest measurement of both channels. True when it did; false before <see cref="Open"/> or when the
    /// chip does not answer, and then the values stay as they were. A new one comes every integration time.
    /// </summary>
    public bool Read()
    {
        if (!_open || !Get(Ambient, out var counts) || !Get(WhiteChannel, out var white))
        {
            return false;
        }

        _counts = (ushort)counts;
        _white = (ushort)white;
        return true;
    }

    /// <summary>The light the last <see cref="Read"/> took, in lux, rounded: 0 to some 140000. Too little when <see cref="Saturated"/>.</summary>
    public readonly int Lux => (MilliLux + 500) / 1000;

    /// <summary>The light, in thousandths of a lux: for the dark, with a gain of 2 and 800 ms, whose steps are 4.</summary>
    public readonly int MilliLux => ToMilliLux(_counts, (Veml7700Gain)_gain, (Veml7700Time)_time);

    /// <summary>
    /// Whether the light was more than the settings can tell: <see cref="Lux"/> is then too little. Open it again with
    /// a smaller gain or a shorter time.
    /// </summary>
    public readonly bool Saturated => _counts == 65_535 || Uncorrected(_counts, _gain, _time) > MostLux * 1000;

    /// <summary>The light's raw count: 0 to 65535.</summary>
    public readonly int Counts => _counts;

    /// <summary>
    /// The white channel's raw count, 0 to 65535, which sees infrared too: more than twice <see cref="Counts"/> under a
    /// lamp with a glowing wire, less under LEDs (the application note, "White Channel").
    /// </summary>
    public readonly int White => _white;

    /// <summary>Shuts the sensor down (0.5 µA); <see cref="Open"/> starts it again. True when it took it.</summary>
    public bool Sleep()
    {
        var taken = _open && Put(Configuration, ShutDown);
        _open = false;
        return taken;
    }

    /// <summary>
    /// A raw count in thousandths of a lux at <paramref name="gain"/> and <paramref name="time"/>, for the gains of 1/4
    /// and 1/8 corrected as the application note says (6.0135E-13 x^4 - 9.3924E-9 x^3 + 8.1488E-5 x^2 + 1.0023 x). Its
    /// example: 5581 at 1/4 and 100 ms is 1500 lx before and 1658 after: 1658324.
    /// </summary>
    public static int ToMilliLux(int counts, Veml7700Gain gain, Veml7700Time time)
    {
        var milli = Uncorrected(counts & 0xFFFF, (int)gain, (int)time);
        if (gain < Veml7700Gain.Quarter)
        {
            return milli;
        }

        milli = Math.Min(milli, MostLux * 1000);

        // the curve over x (Horner's way), in whole numbers: its three inner sums in 2^-40, 2^-32 and 2^-16, none
        // beyond 32 bits
        var x = milli / 1000;
        var cube = -10_327 + (43_332 * x >> 16);
        var square = 349_988 + (cube * x >> 8);
        var factor = (uint)(65_687 + ((square >> 4) * x >> 12));
        return (int)(((uint)milli >> 12) * factor >> 4) + (int)(((uint)milli & 4095) * factor >> 16);
    }

    /// <summary>The count times its step, 0.0042 lx doubled for each step of the gain and of the time, in thousandths of a lux.</summary>
    private static int Uncorrected(int counts, int gain, int time) => (counts * 42 << (gain + time)) / 10;

    private readonly bool Put(int register, int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = (byte)register;
        bytes[1] = (byte)value;
        bytes[2] = (byte)(value >> 8);
        return I2c.Write(_bus, At, bytes);
    }

    private readonly bool Get(int register, out int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        var answered = I2cRegisters.Read(_bus, At, register, bytes);
        value = answered ? bytes[1] << 8 | bytes[0] : 0;
        return answered;
    }
}

/// <summary>
/// A <see cref="Veml7700"/>'s gains; each value is how many times its step of light doubles from the highest gain's (the
/// application note's table "Resolution and maximum detection range").
/// </summary>
public enum Veml7700Gain
{
    /// <summary>2: for the dark only, below 100 lx.</summary>
    Two = 0,

    /// <summary>1: for the dark only, below 100 lx.</summary>
    One = 1,

    /// <summary>1/4.</summary>
    Quarter = 3,

    /// <summary>1/8: for any light.</summary>
    Eighth = 4,
}

/// <summary>
/// How long a <see cref="Veml7700"/> gathers light for one measurement; each value is how many times its step of light
/// doubles from the longest's.
/// </summary>
public enum Veml7700Time
{
    /// <summary>800 ms: the finest steps.</summary>
    Milliseconds800 = 0,

    /// <summary>400 ms.</summary>
    Milliseconds400 = 1,

    /// <summary>200 ms.</summary>
    Milliseconds200 = 2,

    /// <summary>100 ms.</summary>
    Milliseconds100 = 3,

    /// <summary>50 ms.</summary>
    Milliseconds50 = 4,

    /// <summary>25 ms: for the sun, up to 140000 lx.</summary>
    Milliseconds25 = 5,
}
