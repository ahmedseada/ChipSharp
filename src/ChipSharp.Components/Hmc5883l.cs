using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Honeywell HMC5883L three-axis magnetometer (a compass) on an I2C bus, at address 0x1E, its only one. Many modules
/// sold as "HMC5883L" (GY-273) carry a QMC5883L instead, at 0x0D, with other registers: <see cref="Open"/> says false
/// for one, and <see cref="Qmc5883l"/> drives it. Make one, <see cref="Open"/> it, then each <see cref="Read"/> takes
/// the latest measurement:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var compass = new Hmc5883l(bus: 0);
/// if (compass.Open() &amp;&amp; compass.Read())
/// {
///     Console.WriteLine($"{compass.MilliGaussX} {compass.MilliGaussY} {compass.MilliGaussZ} mG, {compass.HeadingTenths}");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Honeywell's datasheet ("3-Axis Digital Compass IC HMC5883L", Form #900405 Rev E) has it, its
/// "Register List" (table 2) and the registers' sections: configuration register A at 0x00 (MA bits 6:5, the samples
/// averaged; DO bits 4:2, the output rate; MS bits 1:0, the bias), configuration register B at 0x01 (GN bits 7:5, the
/// gain, table 9), the mode register at 0x02 (MD bits 1:0, 00 continuous), the outputs from 0x03: X, Z and Y in that
/// order, each 16 bits, signed, the most significant byte first, -2048 to 2047, and -4096 for an axis that overflowed;
/// the status at 0x09; the identification registers at 0x0A to 0x0C, "H43" in ASCII. <see cref="Open"/> reads the
/// identification (anything else: false), then writes the three configuration registers in one transfer (the pointer
/// goes up by itself): 8 samples averaged at 15 Hz with no bias (0x70), the gain asked for, continuous mode, as the
/// datasheet's "Operational Examples" do. The first measurement after a change of the gain still has the gain before it
/// (table 9's text), and the first of all comes after two periods of the output rate (table 12), so <see cref="Open"/>
/// waits three periods, 200 ms: the first <see cref="Read"/> is of the gain asked for. Each <see cref="Read"/> reads the
/// six output bytes in one transfer, so the three axes are of one measurement (and the chip needs all six read before it
/// puts in the next).
/// </para>
/// <para>
/// The gains (table 9): ±0.88 G at 1370 counts a gauss, ±1.3 G at 1090 (the chip's default), ±1.9 at 820, ±2.5 at 660,
/// ±4.0 at 440, ±4.7 at 390, ±5.6 at 330 and ±8.1 at 230. <see cref="ToMilliGauss"/> multiplies by the microgauss of a
/// count instead of dividing by the gain (917 µG at 1090), so a chip has no division by a variable. 1 mG is 0.1 µT; the
/// Earth's field is 250 to 650 mG. <see cref="HeadingTenths"/> is atan2(Y, X) in tenths of a degree, as for the
/// <see cref="Qmc5883l"/>.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says
/// false, and a <see cref="Read"/> that fails (no answer, or an axis at -4096: a field beyond the gain's range) says
/// false and leaves the values as they were. <see cref="Open"/> waits 200 ms, so an interrupt handler cannot call it;
/// <see cref="Read"/> does not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToMilliGauss"/> and
/// <see cref="Heading"/> run on .NET too.
/// </para>
/// </remarks>
public struct Hmc5883l
{
    /// <summary>The HMC5883L's address, which it cannot change.</summary>
    public const int Address = 0x1E;

    // the registers (datasheet table 2)
    private const int ConfigurationA = 0x00;   // then B, then the mode register
    private const int OutputX = 0x03;          // X, Z, Y, each most significant byte first
    private const int IdentificationA = 0x0A;  // 'H', '4', '3'

    private const int Average8At15Hz = 0x70;   // configuration register A: MA 11 (8 samples), DO 100 (15 Hz), MS 00
    private const int ContinuousMode = 0x00;
    private const int Overflowed = -4096;      // an axis's output when it overflowed

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _gain;
    private short _x, _y, _z;

    /// <summary>
    /// The HMC5883L on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Hmc5883l(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks the chip's identification and starts it measuring continuously, 15 times a second, 8 samples averaged, at
    /// <paramref name="gain"/> (±1.3 G, the chip's own default, unless said), then waits 200 ms for a measurement at that
    /// gain. True when an HMC5883L answered; false when nothing answers or another chip does (a QMC5883L does not answer
    /// at 0x1E at all), and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Hmc5883lGain gain = Hmc5883lGain.MilliGauss1300)
    {
        _open = false;
        Span<byte> bytes = stackalloc byte[4];
        if (!I2cRegisters.Read(_bus, _address, IdentificationA, bytes[..3])
            || bytes[0] != 'H' || bytes[1] != '4' || bytes[2] != '3')
        {
            return false;
        }

        _gain = (byte)((int)gain & 7);
        bytes[0] = ConfigurationA;
        bytes[1] = Average8At15Hz;
        bytes[2] = (byte)(_gain << 5);
        bytes[3] = ContinuousMode;
        if (!I2c.Write(_bus, _address, bytes))
        {
            return false;
        }

        Timing.DelayMilliseconds(200);         // 3 periods at 15 Hz: the second measurement has the gain set above
        _open = true;
        return true;
    }

    /// <summary>
    /// Takes the latest measurement of the three axes. True when it did; false before <see cref="Open"/>, when the chip
    /// does not answer or an axis overflowed, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[6];
        if (!_open || !I2cRegisters.Read(_bus, _address, OutputX, data))
        {
            return false;
        }

        var x = (short)(data[0] << 8 | data[1]);
        var z = (short)(data[2] << 8 | data[3]);
        var y = (short)(data[4] << 8 | data[5]);
        if (x == Overflowed || y == Overflowed || z == Overflowed)
        {
            return false;
        }

        _x = x;
        _y = y;
        _z = z;
        return true;
    }

    /// <summary>The gain <see cref="Open"/> set.</summary>
    public readonly Hmc5883lGain Gain => (Hmc5883lGain)_gain;

    /// <summary>The X axis the last <see cref="Read"/> read, as the chip gives it: -2048 to 2047.</summary>
    public readonly int X => _x;

    /// <summary>The Y axis, raw.</summary>
    public readonly int Y => _y;

    /// <summary>The Z axis, raw.</summary>
    public readonly int Z => _z;

    /// <summary>The field along X, in milligauss (0.1 µT each), cut toward 0.</summary>
    public readonly int MilliGaussX => ToMilliGauss(_x, (Hmc5883lGain)_gain);

    /// <summary>The field along Y, in milligauss.</summary>
    public readonly int MilliGaussY => ToMilliGauss(_y, (Hmc5883lGain)_gain);

    /// <summary>The field along Z, in milligauss.</summary>
    public readonly int MilliGaussZ => ToMilliGauss(_z, (Hmc5883lGain)_gain);

    /// <summary>
    /// The angle of the field's X and Y parts the last <see cref="Read"/> read, atan2(Y, X), in tenths of a degree, 0 to
    /// 3599 (<see cref="Heading"/>).
    /// </summary>
    public readonly int HeadingTenths => CompassHeading.Tenths(_x, _y);

    /// <summary>
    /// A raw output in milligauss at <paramref name="gain"/>, cut toward 0: the count times the microgauss of one (1000000
    /// / the gain's counts a gauss: 917 at ±1.3 G) / 1000. 1090 at ±1.3 G is 999.
    /// </summary>
    public static int ToMilliGauss(int raw, Hmc5883lGain gain) => raw * MicrogaussPerCount[(int)gain & 7] / 1000;

    /// <summary>
    /// The angle of (<paramref name="x"/>, <paramref name="y"/>), atan2(y, x), in tenths of a degree, 0 to 3599, within
    /// 0.3 of a degree: 0 along +X, 900 along +Y.
    /// </summary>
    public static int Heading(int x, int y) => CompassHeading.Tenths(x, y);

    /// <summary>The microgauss of a count at each gain, 1000000 / table 9's counts a gauss, rounded.</summary>
    private static ReadOnlySpan<ushort> MicrogaussPerCount => new ushort[] { 730, 917, 1220, 1515, 2273, 2564, 3030, 4348 };
}

/// <summary>
/// The HMC5883L's gains, each named by its range in milligauss (Honeywell's datasheet, table 9, configuration register
/// B's GN bits).
/// </summary>
public enum Hmc5883lGain
{
    /// <summary>±0.88 G, 1370 counts a gauss.</summary>
    MilliGauss880 = 0,

    /// <summary>±1.3 G, 1090 counts a gauss: the chip's default.</summary>
    MilliGauss1300 = 1,

    /// <summary>±1.9 G, 820 counts a gauss.</summary>
    MilliGauss1900 = 2,

    /// <summary>±2.5 G, 660 counts a gauss.</summary>
    MilliGauss2500 = 3,

    /// <summary>±4.0 G, 440 counts a gauss.</summary>
    MilliGauss4000 = 4,

    /// <summary>±4.7 G, 390 counts a gauss.</summary>
    MilliGauss4700 = 5,

    /// <summary>±5.6 G, 330 counts a gauss.</summary>
    MilliGauss5600 = 6,

    /// <summary>±8.1 G, 230 counts a gauss.</summary>
    MilliGauss8100 = 7,
}
