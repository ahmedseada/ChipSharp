using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A QST QMC5883L three-axis magnetometer (a compass; most "GY-273" and "HMC5883L" modules sold today carry this chip)
/// on an I2C bus, at address 0x0D, its only one. Make one, <see cref="Open"/> it, then each <see cref="Read"/> takes the
/// latest measurement:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var compass = new Qmc5883l(bus: 0);
/// if (compass.Open() &amp;&amp; compass.Read())
/// {
///     Console.WriteLine($"{compass.MilliGaussX} {compass.MilliGaussY} {compass.MilliGaussZ} mG, {compass.HeadingTenths}");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as QST's datasheet ("QMC5883L Datasheet", document 13-52-04, Rev. A) has it in its section 9, "Register
/// Map" (table 13) and "Register Definition":
/// the X, Y and Z outputs at 0x00 to 0x05, each 16 bits, signed, the least significant byte first; the status at 0x06
/// (DRDY bit 0, OVL bit 1: an axis out of range, DOR bit 2: a measurement skipped); control register 1 at 0x09 (MODE
/// bits 1:0, 01 continuous; ODR bits 3:2, 11 200 Hz; RNG bits 5:4, 00 ±2 G or 01 ±8 G; OSR bits 7:6, 00 512 samples);
/// control register 2 at 0x0A (SOFT_RST bit 7); the SET/RESET period at 0x0B, which the datasheet asks to be 0x01; the
/// chip id at 0x0D. <see cref="Open"/> resets the chip, waits 1 ms, reads the id (<see cref="Id"/>: 0xFF on a QMC5883L;
/// any answer will do), writes the SET/RESET period and then control register 1: continuous, 200 Hz, 512 samples, the
/// range asked for, as the datasheet's example of continuous mode does (section 7.1: 0x1D for ±8 G), and waits for DRDY,
/// the first measurement, about 5 ms: until then the outputs read 0. Each <see cref="Read"/> reads the six output bytes
/// and the status in one transfer, so the three axes are of one measurement.
/// </para>
/// <para>
/// Its sensitivity (the datasheet's specifications table, "Field Range" and "Sensitivity"): 12000 counts a gauss at
/// ±2 G, 3000 at ±8 G; <see cref="MilliGaussX"/> and the others divide by 12 or 3 (1 mG is 0.1 µT; the Earth's field is
/// 250 to 650 mG). <see cref="HeadingTenths"/> is the angle of the field's X and Y parts, atan2(Y, X), in tenths of a
/// degree, worked out in whole numbers (within 0.3 of a degree): with the chip flat and no magnet near, the direction
/// of magnetic north from its X axis, before any calibration of the iron around it or the local declination.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>: <see cref="Open"/>
/// and <see cref="Read"/> change it. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after
/// one that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails (no answer, or OVL: a field
/// beyond the range) says false and leaves the values as they were. <see cref="Open"/> waits 1 ms and then for the first
/// measurement, 30 ms at most; <see cref="Read"/> does not wait (one transfer of 8 bytes, about 0.3 ms at 400 kHz).
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>: ChipSharp compiles what a program calls of it
/// with the program. <see cref="ToMilliGauss"/> and <see cref="Heading"/> run on .NET too.
/// </para>
/// </remarks>
public struct Qmc5883l
{
    /// <summary>The QMC5883L's address, which it cannot change.</summary>
    public const int Address = 0x0D;

    // the registers (the datasheet's register map)
    private const int OutputX = 0x00;          // X, Y, Z (LSB first), then the status at 0x06
    private const int Status = 0x06;
    private const int Control1 = 0x09;
    private const int Control2 = 0x0A;
    private const int SetResetPeriod = 0x0B;
    private const int ChipId = 0x0D;

    private const int DataReady = 0x01;        // the status's DRDY
    private const int Overflow = 0x02;         // the status's OVL
    private const int SoftReset = 0x80;        // control register 2's SOFT_RST
    private const int Continuous200Hz = 0x0D;  // control register 1: MODE 01, ODR 11 (200 Hz), OSR 00 (512)

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _id;
    private byte _range;
    private short _x, _y, _z;

    /// <summary>
    /// The QMC5883L on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Qmc5883l(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Resets the chip, starts it measuring continuously, 200 times a second, in <paramref name="range"/> (±8 G, the
    /// datasheet's example, unless said), and waits for its first measurement. True when it is there; false when nothing
    /// answers or none comes within 30 ms, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Qmc5883lRange range = Qmc5883lRange.Gauss8)
    {
        _open = false;
        if (!I2cRegisters.Write(_bus, _address, Control2, SoftReset))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);
        Span<byte> id = stackalloc byte[1];
        _range = (byte)((int)range & 1);
        if (!I2cRegisters.Read(_bus, _address, ChipId, id)
            || !I2cRegisters.Write(_bus, _address, SetResetPeriod, 0x01)
            || !I2cRegisters.Write(_bus, _address, Control1, Continuous200Hz | _range << 4))
        {
            return false;
        }

        _id = id[0];

        // the first measurement: 5 ms at 200 Hz (DRDY, section 6.2.1.1)
        for (var wait = 0; wait < 30; wait++)
        {
            Timing.DelayMilliseconds(1);
            if (!I2cRegisters.Read(_bus, _address, Status, id))
            {
                return false;
            }

            if ((id[0] & DataReady) != 0)
            {
                _open = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Takes the latest measurement of the three axes. True when it did; false before <see cref="Open"/>, when the chip
    /// does not answer or says a field is beyond the range, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[7];
        if (!_open || !I2cRegisters.Read(_bus, _address, OutputX, data) || (data[6] & Overflow) != 0)
        {
            return false;
        }

        _x = (short)(data[1] << 8 | data[0]);
        _y = (short)(data[3] << 8 | data[2]);
        _z = (short)(data[5] << 8 | data[4]);
        return true;
    }

    /// <summary>The chip id <see cref="Open"/> read: 0xFF on a QMC5883L.</summary>
    public readonly int Id => _id;

    /// <summary>The range <see cref="Open"/> set.</summary>
    public readonly Qmc5883lRange Range => (Qmc5883lRange)_range;

    /// <summary>The X axis the last <see cref="Read"/> read, as the chip gives it (12000 a gauss at ±2 G, 3000 at ±8 G).</summary>
    public readonly int X => _x;

    /// <summary>The Y axis, raw.</summary>
    public readonly int Y => _y;

    /// <summary>The Z axis, raw.</summary>
    public readonly int Z => _z;

    /// <summary>The field along X, in milligauss (0.1 µT each), cut toward 0.</summary>
    public readonly int MilliGaussX => ToMilliGauss(_x, (Qmc5883lRange)_range);

    /// <summary>The field along Y, in milligauss.</summary>
    public readonly int MilliGaussY => ToMilliGauss(_y, (Qmc5883lRange)_range);

    /// <summary>The field along Z, in milligauss.</summary>
    public readonly int MilliGaussZ => ToMilliGauss(_z, (Qmc5883lRange)_range);

    /// <summary>
    /// The angle of the field's X and Y parts the last <see cref="Read"/> read, atan2(Y, X), in tenths of a degree, 0 to
    /// 3599 (<see cref="Heading"/>).
    /// </summary>
    public readonly int HeadingTenths => CompassHeading.Tenths(_x, _y);

    /// <summary>
    /// A raw output in milligauss in <paramref name="range"/>, cut toward 0: / 12 at ±2 G (12000 a gauss), / 3 at ±8 G
    /// (3000 a gauss). 3000 at ±8 G is 1000.
    /// </summary>
    public static int ToMilliGauss(int raw, Qmc5883lRange range) => range == Qmc5883lRange.Gauss2 ? raw / 12 : raw / 3;

    /// <summary>
    /// The angle of (<paramref name="x"/>, <paramref name="y"/>), atan2(y, x), in tenths of a degree, 0 to 3599, within
    /// 0.3 of a degree: 0 along +X, 900 along +Y, 1800 along -X, 2700 along -Y.
    /// </summary>
    public static int Heading(int x, int y) => CompassHeading.Tenths(x, y);
}

/// <summary>The QMC5883L's full scales (the datasheet's control register 1, RNG, and its specifications table).</summary>
public enum Qmc5883lRange
{
    /// <summary>±2 gauss, 12000 counts a gauss.</summary>
    Gauss2 = 0,

    /// <summary>±8 gauss, 3000 counts a gauss.</summary>
    Gauss8 = 1,
}
