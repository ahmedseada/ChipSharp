using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Bosch BNO055 orientation sensor on an I2C bus, at address 0x28 (its COM3 pin, the modules' ADR, low) or 0x29 (high):
/// an accelerometer, a gyroscope, a magnetometer and a processor that works out from the three how the sensor lies in the
/// room. Make one, <see cref="Open"/> it, then each <see cref="Read"/> takes the latest, 100 times a second:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var pose = new Bno055(bus: 0);
/// if (pose.Open() &amp;&amp; pose.Read())
/// {
///     Console.WriteLine($"{pose.HeadingTenths} {pose.RollTenths} {pose.PitchTenths}");     // tenths of a degree
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Bosch's data sheet ("BNO055 Intelligent 9-axis absolute orientation sensor", BST-BNO055-DS000-18,
/// revision 1.8, October 2021) has it, its registers of page 0 (section 4.2.1), two-byte ones least significant byte
/// first. <see cref="Open"/> asks for the chip id (0x00: 0xA0) for up to 1 s, as the chip answers nothing while it
/// starts (400 ms, and 650 after a reset: typical times, table 0-2; it gives no longest); puts it in its configuration
/// mode (OPR_MODE, 0x3D, 0; 19 ms, table 3-6), as a chip that ran on through a reset of the board is in another; checks
/// that its own test at power-up passed (ST_RESULT, 0x36: the low four bits 1); chooses the units (UNIT_SEL, 0x3B:
/// thousandths of a g, degrees, and the angles as Windows has them), and the mode (7 ms). Then it waits until the chip
/// says that its fusion runs (SYS_STATUS, 0x39: 5) and its first orientation is there, for 1 s at most: until then its
/// data are zeros. Each <see cref="Read"/> takes the rotation, the angles, the quaternion, the linear acceleration,
/// gravity, the temperature and the calibration in one transfer of 34 bytes from 0x14 on, and drops one whose
/// quaternion is not of length 1 (±5 %), as zeros are not, after the chip lost its power for a moment, say.
/// </para>
/// <para>
/// The angles are <see cref="HeadingTenths"/> (0 to 360 degrees, growing clockwise; 0 is magnetic north in the modes
/// with the magnetometer, and where the sensor pointed at first in <see cref="Bno055Mode.Imu"/>),
/// <see cref="RollTenths"/> (±90) and <see cref="PitchTenths"/> (±180). Near a roll of ±90 degrees heading and pitch
/// jump, as such angles do: a program that needs every attitude takes the quaternion (<see cref="W"/>, <see cref="X"/>,
/// <see cref="Y"/>, <see cref="Z"/>).
/// </para>
/// <para>
/// It calibrates itself while it runs (section 3.11), and that cannot be turned off; it forgets it without power. After
/// each start: leave it still for some seconds (the gyroscope), turn it slowly into six positions (the accelerometer),
/// and draw an 8 in the air (the magnetometer), until <see cref="Calibrated"/>. <see cref="ReadCalibration"/> gives the
/// result as 22 bytes to keep, <see cref="RestoreCalibration"/> puts them back after a start. Until the magnetometer is
/// calibrated the heading is not north.
/// </para>
/// <para>
/// A struct of 38 bytes and no heap: two at once. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that fails leaves the values as they were. <see cref="Open"/> waits 0.1 s for a chip that runs,
/// 1 s for one that is not there, 2 s at most, so an interrupt handler cannot call it; <see cref="Read"/> does not
/// wait. The chip holds the I2C clock while it thinks (section 4.6); should it hold it for longer than the 1 ms
/// <see cref="I2c"/> waits for a byte, that <see cref="Read"/> says false. Supply: 2.4 to 3.6 V; the usual modules have
/// a regulator.
/// </para>
/// <para>
/// Left out: turning the axes, the modes without fusion, the interrupts, the outside crystal (the chip runs on its own
/// clock) and its serial port. The fusion is Bosch's, inside the chip: nothing of it is in this driver. Plain C# over
/// <see cref="I2c"/> and <see cref="Timing"/>.
/// </para>
/// </remarks>
public struct Bno055
{
    /// <summary>The address of a BNO055 whose COM3 (ADR) is low, as the usual modules have it; 0x29 with it high.</summary>
    public const int Address = 0x28;

    /// <summary>How many bytes <see cref="ReadCalibration"/> gives: 22.</summary>
    public const int CalibrationLength = 22;

    // the registers of page 0 (data sheet section 4.2.1)
    private const int ChipIdRegister = 0x00;
    private const int PageId = 0x07;
    private const int GyroData = 0x14;          // to CALIB_STAT (0x35)
    private const int CalibrationStatus = 0x35;
    private const int SelfTestResult = 0x36;
    private const int SystemStatus = 0x39;
    private const int UnitSelection = 0x3B;
    private const int OperationMode = 0x3D;
    private const int CalibrationProfile = 0x55; // ACC_OFFSET_X_LSB to MAG_RADIUS_MSB (0x6A)

    private const int ChipId = 0xA0;
    private const int ConfigurationMode = 0x00;
    private const int AllPassed = 0x0F;         // ST_RESULT: the processor, the gyroscope, the magnetometer, the accelerometer
    private const int Units = 0x01;             // mg, °/s, degrees, °C, the angles as Windows has them
    private const int FusionRuns = 5;           // SYS_STATUS
    private const int SystemError = 1;

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Bno055() is the usual one on bus 0
    private bool _open;
    private byte _mode;
    private sbyte _temperature;
    private byte _calibration;                  // CALIB_STAT: the system's, the gyroscope's, the accelerometer's, the magnetometer's
    private short _gyroX, _gyroY, _gyroZ;
    private short _heading, _roll, _pitch;
    private short _w, _x, _y, _z;
    private short _linearX, _linearY, _linearZ;
    private short _gravityX, _gravityY, _gravityZ;

    /// <summary>
    /// The BNO055 at <paramref name="address"/> (0x28 or 0x29) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up (400 kHz at most): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Bno055(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    /// <summary>
    /// The BNO055 on <paramref name="bus"/> whose COM3 (ADR) pin is wired as <paramref name="address"/> says:
    /// <c>new Bno055(bus: 0, Bno055Address.Com3High)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Bno055(int bus, Bno055Address address)
        : this(bus, (int)address)
    {
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Finds the sensor, starts it in <paramref name="mode"/> and waits for its first orientation. True when it gave
    /// one; false when nothing answers or another chip does, its own test failed or it gave none in 1 s, and then
    /// <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Bno055Mode mode = Bno055Mode.Ndof)
    {
        _open = false;
        _calibration = 0;
        _mode = (byte)((int)mode is >= (int)Bno055Mode.Imu and <= (int)Bno055Mode.Ndof ? mode : Bno055Mode.Ndof);
        for (var attempt = 0; !Put(PageId, 0) || Get(ChipIdRegister) != ChipId; attempt++)
        {
            if (attempt == 50)
            {
                return false;
            }

            Timing.DelayMilliseconds(20);
        }

        if (!Mode(ConfigurationMode) || (Get(SelfTestResult) & AllPassed) != AllPassed || !Put(UnitSelection, Units) || !Mode(_mode))
        {
            return false;
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            Timing.DelayMilliseconds(20);
            var status = Get(SystemStatus);
            if (status == SystemError)
            {
                return false;
            }

            if (status == FusionRuns && Take())
            {
                _open = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Takes the latest orientation, all of one moment. True when it did; false before <see cref="Open"/>, when the
    /// chip does not answer or gives no orientation, and then the values stay as they were. After it has said false for
    /// a while, open it again.
    /// </summary>
    public bool Read() => _open && Take();

    /// <summary>The heading, in tenths of a degree, 0 to 3599, growing as the sensor turns clockwise: 0 is magnetic north, with the magnetometer calibrated.</summary>
    public readonly int HeadingTenths => ToTenths(_heading);

    /// <summary>The roll, in tenths of a degree, -900 to 900, growing with the lean (the data sheet's table 3-13).</summary>
    public readonly int RollTenths => ToTenths(_roll);

    /// <summary>The pitch, in tenths of a degree, -1800 to 1800, growing clockwise.</summary>
    public readonly int PitchTenths => ToTenths(_pitch);

    /// <summary>The orientation as a quaternion, its W, in 1/16384: 16384 is 1.</summary>
    public readonly int W => _w;

    /// <summary>The quaternion's X, in 1/16384.</summary>
    public readonly int X => _x;

    /// <summary>The quaternion's Y, in 1/16384.</summary>
    public readonly int Y => _y;

    /// <summary>The quaternion's Z, in 1/16384.</summary>
    public readonly int Z => _z;

    /// <summary>The rotation about X, in thousandths of a degree a second.</summary>
    public readonly int MilliDegreesPerSecondX => ToMilliDegreesPerSecond(_gyroX);

    /// <summary>The rotation about Y, in thousandths of a degree a second.</summary>
    public readonly int MilliDegreesPerSecondY => ToMilliDegreesPerSecond(_gyroY);

    /// <summary>The rotation about Z, in thousandths of a degree a second.</summary>
    public readonly int MilliDegreesPerSecondZ => ToMilliDegreesPerSecond(_gyroZ);

    /// <summary>The acceleration of the sensor's own movement along X, without gravity, in thousandths of a g.</summary>
    public readonly int LinearMilliGX => _linearX;

    /// <summary>The acceleration of the sensor's own movement along Y, without gravity, in thousandths of a g.</summary>
    public readonly int LinearMilliGY => _linearY;

    /// <summary>The acceleration of the sensor's own movement along Z, without gravity, in thousandths of a g.</summary>
    public readonly int LinearMilliGZ => _linearZ;

    /// <summary>Gravity's part along X, in thousandths of a g: 0 while the sensor lies flat.</summary>
    public readonly int GravityMilliGX => _gravityX;

    /// <summary>Gravity's part along Y, in thousandths of a g.</summary>
    public readonly int GravityMilliGY => _gravityY;

    /// <summary>Gravity's part along Z, in thousandths of a g: 1000 while the sensor lies flat.</summary>
    public readonly int GravityMilliGZ => _gravityZ;

    /// <summary>The chip's own temperature, in whole degrees Celsius.</summary>
    public readonly int Celsius => _temperature;

    /// <summary>How well the whole is calibrated, 0 (not) to 3 (fully), as of the last <see cref="Read"/>; 0 in the modes without north.</summary>
    public readonly int SystemCalibration => _calibration >> 6;

    /// <summary>How well the gyroscope is calibrated, 0 to 3.</summary>
    public readonly int GyroCalibration => _calibration >> 4 & 3;

    /// <summary>How well the accelerometer is calibrated, 0 to 3.</summary>
    public readonly int AccelCalibration => _calibration >> 2 & 3;

    /// <summary>How well the magnetometer is calibrated, 0 to 3.</summary>
    public readonly int MagnetometerCalibration => _calibration & 3;

    /// <summary>Whether everything the mode uses was fully calibrated at the last <see cref="Read"/>.</summary>
    public readonly bool Calibrated => (_calibration & Used) == Used;

    /// <summary>
    /// Copies the calibration the chip has found, 22 bytes for <see cref="RestoreCalibration"/>, into
    /// <paramref name="profile"/>. True when it did; false for a shorter span, before <see cref="Open"/>, while the last
    /// <see cref="Read"/> was not <see cref="Calibrated"/>, or when the chip does not answer. The chip stops for 40 ms.
    /// </summary>
    public readonly bool ReadCalibration(Span<byte> profile)
    {
        if (!_open || !Calibrated || profile.Length < CalibrationLength || !Mode(ConfigurationMode))
        {
            return false;
        }

        var read = I2cRegisters.Read(_bus, At, CalibrationProfile, profile[..CalibrationLength]);
        return Mode(_mode) && read;
    }

    /// <summary>
    /// Gives the chip a calibration that <see cref="ReadCalibration"/> gave, right after <see cref="Open"/>: of this
    /// sensor, in this place. True when it keeps it; false for one of another length or with a value outside the data
    /// sheet's ranges, before <see cref="Open"/> or when the chip does not answer. The chip stops for 40 ms, and goes
    /// on calibrating from there.
    /// </summary>
    public readonly bool RestoreCalibration(ReadOnlySpan<byte> profile)
    {
        // the offsets of the accelerometer, the magnetometer and the gyroscope (three words each), and two radii
        // (section 3.6.4)
        if (!_open || profile.Length != CalibrationLength)
        {
            return false;
        }

        for (var i = 0; i < CalibrationLength / 2; i++)
        {
            int value = Signed(profile, i * 2);
            var most = i < 3 ? 500 : i < 6 ? 6400 : i < 9 ? 2000 : i == 9 ? 2048 : 1280;
            if (value > most || value < (i == 10 ? 144 : -most))
            {
                return false;
            }
        }

        Span<byte> bytes = stackalloc byte[CalibrationLength + 1];
        bytes[0] = CalibrationProfile;
        profile.CopyTo(bytes[1..]);
        if (!Mode(ConfigurationMode))
        {
            return false;
        }

        var kept = I2c.Write(_bus, At, bytes) && I2cRegisters.Read(_bus, At, CalibrationProfile, bytes[1..])
            && bytes[1..].SequenceEqual(profile);
        return Mode(_mode) && kept;
    }

    /// <summary>The calibration status bits of what the mode uses (sections 3.3.3 and 3.11.3): M4G has none for the magnetometer.</summary>
    private readonly int Used => (Bno055Mode)_mode switch
    {
        Bno055Mode.Imu => 0x3C,
        Bno055Mode.Compass => 0xCF,
        Bno055Mode.M4g => 0x0C,
        _ => 0xFF,
    };

    /// <summary>Reads a whole sample and keeps it when its quaternion is one.</summary>
    private bool Take()
    {
        Span<byte> data = stackalloc byte[CalibrationStatus - GyroData + 1];
        if (!I2cRegisters.Read(_bus, At, GyroData, data))
        {
            return false;
        }

        // a quaternion's length is 1: 16384 squared here, in sixteenths; at ±5 % of the length its square is ±10 %
        var length = 0;
        for (var i = 12; i < 20; i += 2)
        {
            var part = Signed(data, i) >> 2;
            length += part * part;
        }

        if (length < 15_141_437 || length > 18_496_880)
        {
            return false;
        }

        _gyroX = Signed(data, 0);
        _gyroY = Signed(data, 2);
        _gyroZ = Signed(data, 4);
        _heading = Signed(data, 6);
        _roll = Signed(data, 8);
        _pitch = Signed(data, 10);
        _w = Signed(data, 12);
        _x = Signed(data, 14);
        _y = Signed(data, 16);
        _z = Signed(data, 18);
        _linearX = Signed(data, 20);
        _linearY = Signed(data, 22);
        _linearZ = Signed(data, 24);
        _gravityX = Signed(data, 26);
        _gravityY = Signed(data, 28);
        _gravityZ = Signed(data, 30);
        _temperature = (sbyte)data[32];
        _calibration = data[33];
        return true;
    }

    /// <summary>Changes the operation mode and waits the switch: 19 ms into the configuration mode, 7 ms out of it (table 3-6), and a third more.</summary>
    private readonly bool Mode(int mode)
    {
        var taken = Put(OperationMode, mode);
        Timing.DelayMilliseconds(mode == ConfigurationMode ? 26 : 10);
        return taken;
    }

    private readonly bool Put(int register, int value) => I2cRegisters.Write(_bus, At, register, value);

    /// <summary>The register's byte, or 0 when the chip does not answer.</summary>
    private readonly int Get(int register)
    {
        Span<byte> bytes = stackalloc byte[1];
        return I2cRegisters.Read(_bus, At, register, bytes) ? bytes[0] : 0;
    }

    /// <summary>An angle, 16 a degree (table 3-29), in tenths of a degree, cut toward 0.</summary>
    private static int ToTenths(int raw) => raw * 5 / 8;

    /// <summary>A rotation, 16 a degree a second (table 3-22), in thousandths, cut toward 0.</summary>
    private static int ToMilliDegreesPerSecond(int raw) => raw * 125 / 2;

    private static short Signed(ReadOnlySpan<byte> bytes, int at) => (short)(bytes[at + 1] << 8 | bytes[at]);
}

/// <summary>What a <see cref="Bno055"/> works its orientation out of (Bosch's data sheet, section 3.3.3 and table 3-5).</summary>
public enum Bno055Mode
{
    /// <summary>The accelerometer and the gyroscope: quick, and no magnet disturbs it, but its heading starts at 0 wherever it points, and drifts.</summary>
    Imu = 0x08,

    /// <summary>The accelerometer and the magnetometer: a compass that may be tilted, 20 times a second.</summary>
    Compass = 0x09,

    /// <summary>As <see cref="Imu"/> with the magnetometer in the gyroscope's place, for less current, 50 times a second.</summary>
    M4g = 0x0A,

    /// <summary>As <see cref="Ndof"/> without its quick calibration of the magnetometer: it takes more turning.</summary>
    NdofSlowCalibration = 0x0B,

    /// <summary>All three: the heading is north's, 100 times a second.</summary>
    Ndof = 0x0C,
}

/// <summary>Where a BNO055 answers, by the level of its COM3 pin, ADR on many modules (Bosch's data sheet, table 4-7).</summary>
public enum Bno055Address
{
    /// <summary>COM3 low, as the usual modules have it: address 40, which modules write 0x28 (<see cref="Bno055.Address"/>).</summary>
    Com3Low = 0x28,

    /// <summary>COM3 high: address 41 (0x29), the one the data sheet calls its default.</summary>
    Com3High = 0x29,
}
