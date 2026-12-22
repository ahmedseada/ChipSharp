using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An Analog Devices ADXL345 three-axis accelerometer (the GY-291 modules) on an I2C bus, at address 0x53 (its ALT
/// ADDRESS pin low, the modules' usual wiring) or 0x1D (ALT ADDRESS high); its CS pin must be high for I2C, as the
/// modules wire it. Make one, <see cref="Open"/> it with a range, then each <see cref="Read"/> takes the latest sample:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var tilt = new Adxl345(bus: 0);                 // or new Adxl345(bus: 0, Adxl345Address.AltHigh)
/// if (tilt.Open(Adxl345Range.G2) &amp;&amp; tilt.Read())
/// {
///     Console.WriteLine($"{tilt.MilliGX} {tilt.MilliGY} {tilt.MilliGZ}");      // 0 0 1000: flat on a table
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Analog Devices' data sheet ("ADXL345", Rev. G) has it, "Register Map" (table 19) and "Register
/// Definitions": DEVID at 0x00 reads 0xE5; BW_RATE at 0x2C (its rate code in bits 3:0, 0x0A 100 Hz, the default);
/// POWER_CTL at 0x2D (Measure, bit 3: measuring, not standing by); DATA_FORMAT at 0x31 (FULL_RES, bit 3: 4 mg a count
/// in every range; Range, bits 1:0: ±2, 4, 8 or 16 g); DATAX0 to DATAZ1 at 0x32 to 0x37, each axis 16 bits, signed, the
/// least significant byte first. <see cref="Open"/> reads DEVID (anything but 0xE5: false), stands the chip by, as the
/// data sheet asks before it is set up, writes DATA_FORMAT (full resolution, right-justified, the range asked for),
/// BW_RATE 100 Hz and POWER_CTL Measure, and waits 12 ms for the first sample (its turn-on time at 100 Hz, 11.1 ms:
/// table 1's note 7), since the data registers read 0 until then. Each <see cref="Read"/> reads the six data bytes in
/// one transfer, as the data sheet asks so that the axes are of one sample.
/// </para>
/// <para>
/// In full resolution a count is 3.9 mg (256 counts a g, the data sheet's "Scale Factor" at ±2 g, kept in every range),
/// so <see cref="ToMilliG"/> is the count × 125 / 32, cut toward 0: 256 is 1000. The range is only how far the counts go
/// (±2 g: ±512, ±16 g: ±4096).
/// </para>
/// <para>
/// A struct of 10 bytes and no heap: two at once (0x53 and 0x1D). Keep it in a local or a static field that is not
/// <c>readonly</c>. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said
/// false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails leaves the values as they were.
/// <see cref="Open"/> waits 12 ms; <see cref="Read"/> does not wait. Over I2C only: the chip's SPI (CS low) is not
/// driven here.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToMilliG"/> runs on .NET too.
/// </para>
/// </remarks>
public struct Adxl345
{
    /// <summary>The address of an ADXL345 whose ALT ADDRESS pin is low (the GY-291's); 0x1D with it high.</summary>
    public const int Address = 0x53;

    // the registers (data sheet table 19)
    private const int DeviceId = 0x00;
    private const int BandwidthRate = 0x2C;    // then POWER_CTL at 0x2D
    private const int PowerControl = 0x2D;
    private const int DataFormat = 0x31;
    private const int DataX0 = 0x32;           // X, Y, Z, each least significant byte first

    private const int Adxl345Id = 0xE5;
    private const int Rate100Hz = 0x0A;        // BW_RATE's rate code for 100 Hz (table 7)
    private const int Measure = 0x08;          // POWER_CTL's Measure bit
    private const int FullResolution = 0x08;   // DATA_FORMAT's FULL_RES bit

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _range;
    private short _x, _y, _z;

    /// <summary>
    /// The ADXL345 at <paramref name="address"/> (0x53, or 0x1D) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Adxl345(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The ADXL345 on <paramref name="bus"/> whose ALT ADDRESS pin is wired as <paramref name="address"/> says:
    /// <c>new Adxl345(bus: 0, Adxl345Address.AltHigh)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Adxl345(int bus, Adxl345Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>
    /// Checks DEVID, starts the chip measuring 100 times a second, in full resolution, in <paramref name="range"/> (±2 g
    /// unless said), and waits 12 ms for the first sample. True when an ADXL345 answered; false when nothing answers or
    /// another chip does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Adxl345Range range = Adxl345Range.G2)
    {
        _open = false;
        Span<byte> id = stackalloc byte[1];
        if (!I2cRegisters.Read(_bus, _address, DeviceId, id) || id[0] != Adxl345Id)
        {
            return false;
        }

        _range = (byte)((int)range & 3);
        Span<byte> rate = stackalloc byte[3];
        rate[0] = BandwidthRate;
        rate[1] = Rate100Hz;
        rate[2] = Measure;
        if (!I2cRegisters.Write(_bus, _address, PowerControl, 0)
            || !I2cRegisters.Write(_bus, _address, DataFormat, FullResolution | _range) || !I2c.Write(_bus, _address, rate))
        {
            return false;
        }

        Timing.DelayMilliseconds(12);

        _open = true;
        return true;
    }

    /// <summary>
    /// Takes the latest sample of the three axes. True when it did; false before <see cref="Open"/> or when the chip does
    /// not answer, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[6];
        if (!_open || !I2cRegisters.Read(_bus, _address, DataX0, data))
        {
            return false;
        }

        _x = (short)(data[1] << 8 | data[0]);
        _y = (short)(data[3] << 8 | data[2]);
        _z = (short)(data[5] << 8 | data[4]);
        return true;
    }

    /// <summary>The range <see cref="Open"/> set.</summary>
    public readonly Adxl345Range Range => (Adxl345Range)_range;

    /// <summary>The X axis the last <see cref="Read"/> read, as the chip gives it: 256 a g.</summary>
    public readonly int X => _x;

    /// <summary>The Y axis, raw.</summary>
    public readonly int Y => _y;

    /// <summary>The Z axis, raw.</summary>
    public readonly int Z => _z;

    /// <summary>The acceleration along X, in thousandths of a g, cut toward 0.</summary>
    public readonly int MilliGX => ToMilliG(_x);

    /// <summary>The acceleration along Y, in thousandths of a g.</summary>
    public readonly int MilliGY => ToMilliG(_y);

    /// <summary>The acceleration along Z, in thousandths of a g.</summary>
    public readonly int MilliGZ => ToMilliG(_z);

    /// <summary>
    /// A raw output in full resolution in thousandths of a g, × 125 / 32 (3.9 mg a count), cut toward 0: 256 is 1000,
    /// -512 is -2000.
    /// </summary>
    public static int ToMilliG(int raw) => raw * 125 / 32;
}

/// <summary>The ADXL345's ranges (data sheet, DATA_FORMAT's Range bits, table 21).</summary>
public enum Adxl345Range
{
    /// <summary>±2 g.</summary>
    G2 = 0,

    /// <summary>±4 g.</summary>
    G4 = 1,

    /// <summary>±8 g.</summary>
    G8 = 2,

    /// <summary>±16 g.</summary>
    G16 = 3,
}

/// <summary>Where an ADXL345 answers, by the level of its ALT ADDRESS pin (the data sheet's "I2C" section).</summary>
public enum Adxl345Address
{
    /// <summary>ALT ADDRESS low (the GY-291's): address 83, which modules write 0x53 (<see cref="Adxl345.Address"/>).</summary>
    AltLow = 0x53,

    /// <summary>ALT ADDRESS high: address 29 (0x1D).</summary>
    AltHigh = 0x1D,
}
