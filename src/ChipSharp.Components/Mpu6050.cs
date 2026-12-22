using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An InvenSense MPU-6050 accelerometer and gyroscope (the GY-521 modules) on an I2C bus, at address 0x68 (AD0 low) or
/// 0x69 (AD0 high: the address to use beside a DS1307 or DS3231, which are at 0x68 too). Make one, <see cref="Open"/>
/// it with the ranges, then each <see cref="Read"/> takes the latest measurement:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
/// var motion = new Mpu6050(bus: 1);
/// if (motion.Open(accelG: 2, gyroDegrees: 250) &amp;&amp; motion.Read())
/// {
///     Console.WriteLine($"{motion.MilliG(motion.AccelZ)} mg, {motion.MilliDegreesPerSecond(motion.GyroX)} mdeg/s");
///     Console.WriteLine($"{motion.CelsiusHundredths}");    // 2400: 24.00 °C
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as InvenSense's register map (RM-MPU-6000A-00, rev. 4.2) has it. <see cref="Open"/> reads WHO_AM_I
/// (0x75: 0x68 on an MPU-6050; clones answer 0x70, 0x71, 0x73 or 0x98, and any answer will do: <see cref="Id"/> keeps
/// it), wakes the chip, which starts asleep (PWR_MGMT_1, 0x6B, = 0x01: awake, clocked from the X gyroscope's PLL, as
/// section 4.28 advises), and sets the ranges in one transfer: GYRO_CONFIG (register 27, 0x1B) ±250, 500, 1000 or
/// 2000 °/s and ACCEL_CONFIG (register 28, 0x1C) ±2, 4, 8 or 16 g (bits 4 and 3), each the smallest that holds the
/// value asked for. It leaves the low-pass filter (CONFIG, 0x1A) and the sample rate divider (SMPLRT_DIV, 0x19) as
/// they are. Each <see cref="Read"/> takes the 14 bytes from
/// ACCEL_XOUT_H (0x3B) on in one transfer, so that the seven values are of one sample: the acceleration X, Y and Z,
/// the temperature, the rotation X, Y and Z, each 16 bits, signed, most significant byte first (sections 4.17 to 4.19).
/// </para>
/// <para>
/// The values are kept raw (<see cref="AccelX"/> ... <see cref="GyroZ"/>, <see cref="Temperature"/>), and
/// <see cref="MilliG"/>, <see cref="MilliDegreesPerSecond"/> and <see cref="CelsiusHundredths"/> make integers of them
/// in the ranges <see cref="Open"/> set: at ±2 g a g is 16384, at ±250 °/s a degree per second is 131 (sections 4.17
/// and 4.19), and the temperature is raw / 340 + 36.53 °C (section 4.18). <see cref="ToMilliG"/>,
/// <see cref="ToMilliDegreesPerSecond"/> and <see cref="ToCelsiusHundredths"/> are the same, for any range, and run on
/// .NET too. <see cref="G"/>, <see cref="DegreesPerSecond"/> and <see cref="Celsius"/> are <c>double</c>s, worked out
/// when called; a program that calls none of them has no floating point of them.
/// </para>
/// <para>
/// A struct of 20 bytes and no heap: two at once (0x68 and 0x69), on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a
/// <c>readonly</c> field would forget what they read. Nothing allocates, nothing waits and nothing stops the program:
/// before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a <see cref="Read"/>
/// that fails leaves the values as they were. A read takes about 0.5 ms at 400 kHz.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, the scaling in every range against the register map's sensitivities, the
/// temperature's formula, the ends of the raws. Builds for each chip, runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.WriteRead"/> and <see cref="I2c.Write"/>: ChipSharp compiles what a program calls of it
/// with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Mpu6050
{
    /// <summary>The address of an MPU-6050 whose AD0 is low; 0x69 with AD0 high.</summary>
    public const int Address = 0x68;

    // the registers
    private const int GyroConfig = 0x1B;       // then ACCEL_CONFIG, 0x1C
    private const int AccelXoutH = 0x3B;       // the 14 bytes of a sample from here on
    private const int PwrMgmt1 = 0x6B;
    private const int WhoAmI = 0x75;

    private const int AwakeOnPll = 0x01;       // PWR_MGMT_1: SLEEP 0, CLKSEL 1 (the X gyroscope's PLL)

    private readonly byte _bus;
    private readonly byte _address;
    private byte _id;
    private bool _open;
    private byte _accel;                       // the ranges: 0 to 3, ±2 g << it, ±250 °/s << it
    private byte _gyro;
    private short _accelX, _accelY, _accelZ, _temperature, _gyroX, _gyroY, _gyroZ;

    /// <summary>
    /// The MPU-6050 at <paramref name="address"/> (0x68, or 0x69) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpu6050(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The MPU-6050 on <paramref name="bus"/> whose AD0 pin is wired as <paramref name="address"/> says:
    /// <c>new Mpu6050(bus: 0, Mpu6050Address.Ad0High)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpu6050(int bus, Mpu6050Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>
    /// Wakes the chip and sets its ranges: the acceleration's to ±<paramref name="accelG"/> g (2, 4, 8 or 16; another
    /// value, the smallest of them that holds it, 16 at most) and the rotation's to ±<paramref name="gyroDegrees"/> °/s
    /// (250, 500, 1000 or 2000, likewise). True when it answered; false when nothing answers, and then
    /// <see cref="Read"/> says false.
    /// </summary>
    public bool Open(int accelG = 2, int gyroDegrees = 250)
    {
        _open = false;
        Span<byte> bytes = stackalloc byte[3];
        if (!I2cRegisters.Read(_bus, _address, WhoAmI, bytes.Slice(0, 1)))
        {
            return false;
        }

        _id = bytes[0];
        _accel = (byte)Range(accelG, 2);
        _gyro = (byte)Range(gyroDegrees, 250);
        bytes[0] = GyroConfig;
        bytes[1] = (byte)(_gyro << 3);
        bytes[2] = (byte)(_accel << 3);
        if (!I2cRegisters.Write(_bus, _address, PwrMgmt1, AwakeOnPll) || !I2c.Write(_bus, _address, bytes))
        {
            return false;
        }

        _open = true;
        return true;
    }

    /// <summary>What the chip answered for WHO_AM_I: 0x68 for an MPU-6050 (0x70, 0x71, 0x73 or 0x98 for a clone); 0 before <see cref="Open"/>.</summary>
    public readonly int Id => _id;

    /// <summary>
    /// Takes the latest sample: the acceleration, the temperature and the rotation, in one transfer. True when it did;
    /// false before <see cref="Open"/> or when the chip does not answer, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> sample = stackalloc byte[14];
        if (!_open || !I2cRegisters.Read(_bus, _address, AccelXoutH, sample))
        {
            return false;
        }

        _accelX = Signed(sample, 0);
        _accelY = Signed(sample, 2);
        _accelZ = Signed(sample, 4);
        _temperature = Signed(sample, 6);
        _gyroX = Signed(sample, 8);
        _gyroY = Signed(sample, 10);
        _gyroZ = Signed(sample, 12);
        return true;
    }

    /// <summary>The acceleration along X, raw: 16384 is 1 g at ±2 g (8192 at ±4 g, 4096 at ±8 g, 2048 at ±16 g).</summary>
    public readonly short AccelX => _accelX;

    /// <summary>The acceleration along Y, raw, as <see cref="AccelX"/>.</summary>
    public readonly short AccelY => _accelY;

    /// <summary>The acceleration along Z, raw, as <see cref="AccelX"/>.</summary>
    public readonly short AccelZ => _accelZ;

    /// <summary>The rotation about X, raw: 131 is 1 °/s at ±250 °/s (65.5 at ±500, 32.8 at ±1000, 16.4 at ±2000).</summary>
    public readonly short GyroX => _gyroX;

    /// <summary>The rotation about Y, raw, as <see cref="GyroX"/>.</summary>
    public readonly short GyroY => _gyroY;

    /// <summary>The rotation about Z, raw, as <see cref="GyroX"/>.</summary>
    public readonly short GyroZ => _gyroZ;

    /// <summary>The chip's temperature, raw: raw / 340 + 36.53 is in °C.</summary>
    public readonly short Temperature => _temperature;

    /// <summary>The range <see cref="Open"/> set for the acceleration, in g: 2, 4, 8 or 16 (2 before it).</summary>
    public readonly int AccelRange => 2 << _accel;

    /// <summary>The range <see cref="Open"/> set for the rotation, in °/s: 250, 500, 1000 or 2000 (250 before it).</summary>
    public readonly int GyroRange => 250 << _gyro;

    /// <summary>An acceleration (<see cref="AccelX"/>, ...) in thousandths of a g, rounded down: 8192 at ±2 g is 500.</summary>
    public readonly int MilliG(int raw) => ToMilliG(raw, AccelRange);

    /// <summary>A rotation (<see cref="GyroX"/>, ...) in thousandths of a degree per second: 1310 at ±250 °/s is 10000.</summary>
    public readonly int MilliDegreesPerSecond(int raw) => ToMilliDegreesPerSecond(raw, GyroRange);

    /// <summary>The temperature in hundredths of a degree Celsius, rounded: -4260 is 2400 (24.00 °C).</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>An acceleration (<see cref="AccelX"/>, ...) in g: 8192 at ±2 g is 0.5.</summary>
    public readonly double G(int raw) => raw * AccelRange / 32768.0;

    /// <summary>A rotation (<see cref="GyroX"/>, ...) in degrees per second: 1310 at ±250 °/s is 10.</summary>
    public readonly double DegreesPerSecond(int raw) => raw * (GyroRange / 250) / 131.0;

    /// <summary>The temperature in degrees Celsius: <see cref="Temperature"/> / 340 + 36.53.</summary>
    public readonly double Celsius => _temperature / 340.0 + 36.53;

    /// <summary>
    /// A raw acceleration in thousandths of a g, in the range ±<paramref name="rangeG"/> g (2, 4, 8 or 16), rounded
    /// down: 32768 is <paramref name="rangeG"/> g. 16384 at ±2 g is 1000; -4096 is -250.
    /// </summary>
    public static int ToMilliG(int raw, int rangeG) => (raw * 1000 * rangeG) >> 15;

    /// <summary>
    /// A raw rotation in thousandths of a degree per second, in the range ±<paramref name="rangeDegrees"/> °/s (250, 500,
    /// 1000 or 2000), as the register map's 131, 65.5, 32.8 and 16.4 per °/s have it (131 / 1, 2, 4, 8), cut toward 0:
    /// 1310 at ±250 is 10000; -655 is -5000.
    /// </summary>
    public static int ToMilliDegreesPerSecond(int raw, int rangeDegrees) => raw * 4 * rangeDegrees / 131;

    /// <summary>A raw temperature in hundredths of a degree Celsius, raw / 340 + 36.53 rounded: -4260 is 2400, 0 is 3653.</summary>
    public static int ToCelsiusHundredths(int raw) => (raw * 100 + 4642190) / 340 - 10000;

    /// <summary>The range's code, 0 to 3: the smallest of <paramref name="smallest"/> &lt;&lt; it that holds <paramref name="value"/>.</summary>
    private static int Range(int value, int smallest)
    {
        var code = 0;
        while (code < 3 && smallest << code < value)
        {
            code++;
        }

        return code;
    }

    private static short Signed(ReadOnlySpan<byte> bytes, int at) => (short)(bytes[at] << 8 | bytes[at + 1]);
}

/// <summary>
/// Where an MPU-6050 answers, by the level of its AD0 pin (InvenSense's product specification, PS-MPU-6000A-00 rev. 3.4,
/// section 9.2: 110100 and AD0).
/// </summary>
public enum Mpu6050Address
{
    /// <summary>AD0 low (to GND, or not wired on the GY-521): address 104, which modules write 0x68 (<see cref="Mpu6050.Address"/>).</summary>
    Ad0Low = 0x68,

    /// <summary>AD0 high (to VCC): address 105 (0x69), for a second one on the bus.</summary>
    Ad0High = 0x69,
}
