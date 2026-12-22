using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An InvenSense MPU-9250 (or MPU-9255) motion sensor on an I2C bus, at address 0x68 (AD0 low) or 0x69 (AD0 high):
/// acceleration, rotation, and, from the magnetometer inside it, the magnetic field. Make one, <see cref="Open"/> it with
/// the ranges, then each <see cref="Read"/> takes the latest measurement:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var motion = new Mpu9250(bus: 0);
/// if (motion.Open(accelG: 2, gyroDegrees: 250) &amp;&amp; motion.Read())
/// {
///     Console.WriteLine($"{motion.MilliG(motion.AccelZ)} mg, {motion.MilliDegreesPerSecond(motion.GyroX)} mdeg/s");
///     if (motion.MagneticValid) Console.WriteLine($"{motion.HeadingTenths}");       // 900: 90.0 degrees
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Many modules sold as MPU-9250 carry an MPU-6500, which has no magnetometer: <see cref="Open"/> is true for one, and
/// <see cref="HasMagnetometer"/> false. (Its WHO_AM_I, 0x70, is what TDK's own support gives on its forum; its register
/// map could not be had for this. The MPU-9255's is 0x73, in its register map, RM-000008, rev. 1.0.)
/// </para>
/// <para>
/// What it does, as InvenSense's register map (RM-MPU-9250A-00, rev. 1.4) and product specification (PS-MPU-9250A-01,
/// rev. 1.0) have it. <see cref="Open"/> reads WHO_AM_I (0x75), for up to the 100 ms the chip may take to start, resets
/// the chip (PWR_MGMT_1, 0x6B, bit 7) and waits those 100 ms again, chooses the best clock, and writes in one transfer
/// from SMPLRT_DIV (0x19) on: 200 samples a second, a low-pass of 41 Hz on both sensors, and the ranges, each the
/// smallest that holds the value asked for. Then it waits 100 ms for the gyroscope, which starts in 35 (typical, the
/// specification's table 1), and for a first sample with a measurement of the magnetometer in it. Each
/// <see cref="Read"/> takes the acceleration, the temperature, the rotation and the magnetometer's eight bytes in one
/// transfer from ACCEL_XOUT_H (0x3B) on.
/// </para>
/// <para>
/// The magnetometer is a chip of its own, AKM's AK8963 ("AK8963", MS1356-E-02, 2013/10), at address 0x0C on the MPU's
/// auxiliary bus. The MPU-9250 talks to it, not the program's bus: so two MPU-9250 on one bus do not meet there.
/// <see cref="Open"/> sends it single bytes through the MPU's slave 4 (registers 49 to 53): it checks its id (WIA,
/// 0x48), resets it, reads its three factory corrections in the fuse ROM mode (ASAX to ASAZ), then starts it at 100
/// measurements a second of 16 bits, with the 100 µs of power-down between two modes that its datasheet asks for
/// (section 6.3). The MPU's slave 0 then fetches ST1 to ST2 with each sample. A field the magnetometer cannot hold
/// (HOFL in ST2), or an answer without its 16-bit mark (BITM), makes <see cref="MagneticValid"/> false and leaves the
/// field as it was.
/// </para>
/// <para>
/// The magnetometer's axes are not the accelerometer's (the specification's figures 4 and 5: its X lies along Y, its Y
/// along X, its Z the other way): the driver turns them, so <see cref="MilliGaussX"/> is along <see cref="AccelX"/>. 1
/// mG is 0.1 µT; the Earth's field is 250 to 650 mG. <see cref="HeadingTenths"/> is worked out as the
/// <see cref="Qmc5883l"/>'s, for a sensor held flat. Iron and magnets near it (its own module's too) add a field of
/// their own: turn the thing in every direction, and take the middle between the least and the most of each axis off.
/// </para>
/// <para>
/// A struct of 32 bytes and no heap: two at once. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that fails leaves the values as they were. <see cref="Open"/> waits 0.3 to 0.7 s, so an
/// interrupt handler cannot call it; <see cref="Read"/> does not wait. The chip takes 2.4 to 3.6 V.
/// </para>
/// <para>
/// Left out: the FIFO, the interrupt pin, the low-power modes, the motion processor (InvenSense gives its program out under
/// its own licence) and any orientation worked out of the three: for that there is the <see cref="Bno055"/>. Plain C# over
/// <see cref="I2c"/>; the conversions, with <see cref="Mpu6050.ToMilliG"/> and
/// <see cref="Mpu6050.ToMilliDegreesPerSecond"/>, run on .NET too.
/// </para>
/// </remarks>
public struct Mpu9250
{
    /// <summary>The address of an MPU-9250 whose AD0 is low; 0x69 with AD0 high.</summary>
    public const int Address = 0x68;

    // the MPU's registers (register map, section 3)
    private const int SampleRateDivider = 0x19; // then CONFIG, GYRO_CONFIG, ACCEL_CONFIG, ACCEL_CONFIG_2 (0x1D)
    private const int MasterControl = 0x24;     // I2C_MST_CTRL
    private const int Slave0 = 0x25;            // I2C_SLV0_ADDR, then I2C_SLV0_REG and I2C_SLV0_CTRL
    private const int Slave4 = 0x31;            // I2C_SLV4_ADDR, then _REG, _DO, _CTRL and _DI (0x35)
    private const int Slave4In = 0x35;
    private const int MasterStatus = 0x36;
    private const int InterruptStatus = 0x3A;   // bit 0: a new sample
    private const int AccelXoutH = 0x3B;        // to EXT_SENS_DATA_07 (0x50)
    private const int FieldStatus = 0x49;       // EXT_SENS_DATA_00: the magnetometer's ST1
    private const int MasterDelay = 0x67;       // I2C_MST_DELAY_CTRL
    private const int UserControl = 0x6A;
    private const int PowerManagement1 = 0x6B;
    private const int WhoAmI = 0x75;

    private const int Reset = 0x80;             // PWR_MGMT_1's H_RESET
    private const int BestClock = 0x01;
    private const int MasterOn = 0x20;          // USER_CTRL's I2C_MST_EN
    private const int WaitForField = 0x4D;      // I2C_MST_CTRL: WAIT_FOR_ES, 400 kHz
    private const int WholeField = 0x80;        // I2C_MST_DELAY_CTRL: DELAY_ES_SHADOW
    private const int Go = 0x80;                // a slave's enable bit; also a read, in its address
    private const int Done = 0x40;              // I2C_MST_STATUS: slave 4 done
    private const int Refused = 0x10;           // and not answered

    // the magnetometer's (register map section 5; the AK8963's datasheet, section 8)
    private const int Magnetometer = 0x0C;
    private const int Wia = 0x00;
    private const int St1 = 0x02;               // DRDY bit 0; then HXL to HZH, ST2 (0x09)
    private const int Cntl1 = 0x0A;
    private const int Cntl2 = 0x0B;
    private const int Asax = 0x10;
    private const int WiaId = 0x48;
    private const int PowerDown = 0x00;
    private const int FuseRom = 0x0F;
    private const int Continuous100Hz16Bit = 0x16;
    private const int Overflow = 0x08;          // ST2's HOFL
    private const int SixteenBit = 0x10;        // ST2's BITM

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Mpu9250() is the usual one on bus 0
    private byte _id;
    private bool _open;
    private byte _accel;                        // the ranges: 0 to 3, ±2 g << it, ±250 °/s << it
    private byte _gyro;
    private bool _magnetometer;
    private bool _magnetic;
    private byte _asaX, _asaY, _asaZ;
    private short _accelX, _accelY, _accelZ, _temperature, _gyroX, _gyroY, _gyroZ, _magX, _magY, _magZ;

    /// <summary>
    /// The MPU-9250 at <paramref name="address"/> (0x68, or 0x69) on <paramref name="bus"/>, which
    /// <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpu9250(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    /// <summary>
    /// The MPU-9250 on <paramref name="bus"/> whose AD0 pin is wired as <paramref name="address"/> says:
    /// <c>new Mpu9250(bus: 0, Mpu9250Address.Ad0High)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpu9250(int bus, Mpu9250Address address)
        : this(bus, (int)address)
    {
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Resets the chip and starts it: the acceleration to ±<paramref name="accelG"/> g (2, 4, 8 or 16; another value, the
    /// smallest of them that holds it, 16 at most) and the rotation to ±<paramref name="gyroDegrees"/> °/s (250, 500,
    /// 1000 or 2000, likewise); then the magnetometer, if it has one; and waits for a first measurement of all of them.
    /// True when an MPU-9250, MPU-9255 or MPU-6500 answered and measures; false otherwise, and then <see cref="Read"/>
    /// says false.
    /// </summary>
    public bool Open(int accelG = 2, int gyroDegrees = 250)
    {
        _open = false;
        _magnetometer = false;
        _magnetic = false;
        for (var attempt = 0; !Get(WhoAmI, out _id); attempt++)
        {
            if (attempt == 15)
            {
                return false;
            }

            Timing.DelayMilliseconds(10);       // up to 100 ms from power-up (the specification's table 4)
        }

        if (_id is not (0x71 or 0x73 or 0x70) || !Put(PowerManagement1, Reset))
        {
            return false;
        }

        Timing.DelayMilliseconds(100);
        _accel = (byte)Range(accelG, 2);
        _gyro = (byte)Range(gyroDegrees, 250);
        Span<byte> bytes = stackalloc byte[6];
        bytes[0] = SampleRateDivider;
        bytes[1] = 4;                           // 1 kHz / 5
        bytes[2] = 3;                           // DLPF_CFG: 41 Hz
        bytes[3] = (byte)(_gyro << 3);          // GYRO_FS_SEL, Fchoice_b 00
        bytes[4] = (byte)(_accel << 3);         // ACCEL_FS_SEL
        bytes[5] = 3;                           // A_DLPF_CFG: 41 Hz, accel_fchoice_b 0
        if (!Put(PowerManagement1, BestClock) || !I2c.Write(_bus, At, bytes))
        {
            return false;
        }

        _magnetometer = StartMagnetometer();
        Timing.DelayMilliseconds(100);          // the gyroscope's 35 ms are typical, not the longest
        if (!Get(InterruptStatus, out _))       // the samples from before that do not count
        {
            return false;
        }

        // a sample of the MPU's own, and one with a new measurement of the magnetometer's in it (one in two has)
        var field = false;
        for (var attempt = 0; attempt < 20 && !(_open && field == _magnetometer); attempt++)
        {
            Timing.DelayMilliseconds(5);
            if (!Get(InterruptStatus, out var status) || !Get(FieldStatus, out var st1))
            {
                _open = false;
                return false;
            }

            _open |= (status & 1) != 0;
            field |= _magnetometer && (st1 & 1) != 0;
        }

        _magnetometer = field;
        return _open;
    }

    /// <summary>
    /// Takes the latest sample: the acceleration, the temperature, the rotation and the magnetic field, in one
    /// transfer. True when it did; false before <see cref="Open"/> or when the chip does not answer, and then the
    /// values stay as they were. <see cref="MagneticValid"/> says whether the field is in it.
    /// </summary>
    public bool Read()
    {
        Span<byte> sample = stackalloc byte[22];
        if (!_open || !I2cRegisters.Read(_bus, At, AccelXoutH, sample))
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

        // the magnetometer's: ST1, X, Y, Z (the low byte first), ST2
        _magnetic = _magnetometer && (sample[21] & (Overflow | SixteenBit)) == SixteenBit;
        if (_magnetic)
        {
            _magX = (short)(sample[16] << 8 | sample[15]);
            _magY = (short)(sample[18] << 8 | sample[17]);
            _magZ = (short)(sample[20] << 8 | sample[19]);
        }

        return true;
    }

    /// <summary>What the chip answered for WHO_AM_I: 0x71 for an MPU-9250, 0x73 for an MPU-9255, 0x70 for an MPU-6500; 0 before <see cref="Open"/>.</summary>
    public readonly int Id => _id;

    /// <summary>Whether <see cref="Open"/> found the magnetometer: false for an MPU-6500, which many modules carry instead.</summary>
    public readonly bool HasMagnetometer => _magnetometer;

    /// <summary>Whether the last <see cref="Read"/> took the magnetic field too: not without a magnetometer, and not in a field too strong for it.</summary>
    public readonly bool MagneticValid => _magnetic;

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

    /// <summary>The magnetic field along the accelerometer's X, in milligauss (0.1 µT each), corrected as the factory measured it.</summary>
    public readonly int MilliGaussX => ToMilliGauss(_magY, _asaY);

    /// <summary>The magnetic field along the accelerometer's Y, in milligauss.</summary>
    public readonly int MilliGaussY => ToMilliGauss(_magX, _asaX);

    /// <summary>The magnetic field along the accelerometer's Z, in milligauss.</summary>
    public readonly int MilliGaussZ => -ToMilliGauss(_magZ, _asaZ);

    /// <summary>
    /// The angle of the field's X and Y parts, atan2(Y, X), in tenths of a degree, 0 to 3599, within 0.3 of a degree, for a
    /// sensor held flat (<see cref="Qmc5883l.Heading"/>).
    /// </summary>
    public readonly int HeadingTenths => CompassHeading.Tenths(MilliGaussX, MilliGaussY);

    /// <summary>The range <see cref="Open"/> set for the acceleration, in g: 2, 4, 8 or 16 (2 before it).</summary>
    public readonly int AccelRange => 2 << _accel;

    /// <summary>The range <see cref="Open"/> set for the rotation, in °/s: 250, 500, 1000 or 2000 (250 before it).</summary>
    public readonly int GyroRange => 250 << _gyro;

    /// <summary>An acceleration (<see cref="AccelX"/>, ...) in thousandths of a g, rounded down: 8192 at ±2 g is 500.</summary>
    public readonly int MilliG(int raw) => Mpu6050.ToMilliG(raw, AccelRange);

    /// <summary>A rotation (<see cref="GyroX"/>, ...) in thousandths of a degree per second: 1310 at ±250 °/s is 10000.</summary>
    public readonly int MilliDegreesPerSecond(int raw) => Mpu6050.ToMilliDegreesPerSecond(raw, GyroRange);

    /// <summary>The chip's own temperature in hundredths of a degree Celsius.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>
    /// A raw temperature in hundredths of a degree Celsius, raw / 333.87 + 21 (the specification's table 4), cut toward
    /// 0: 0 is 2100, 1335 is 2499.
    /// </summary>
    public static int ToCelsiusHundredths(int raw) => raw * 10_000 / 33_387 + 2100;

    /// <summary>
    /// A raw count of the magnetometer in milligauss with its factory correction <paramref name="asa"/>, cut toward 0:
    /// raw × 1.5 × (asa + 128) / 256 (0.15 µT a count, and the register map's section 5.13). 200 with 176 is 356.
    /// </summary>
    public static int ToMilliGauss(int raw, int asa) => raw * (asa + 128) * 3 / 512;

    /// <summary>Finds the magnetometer behind the MPU, sets it up and lets the MPU fetch its measurements. False when there is none.</summary>
    private bool StartMagnetometer()
    {
        Span<byte> bytes = stackalloc byte[4];
        if (!Put(UserControl, MasterOn) || !Put(MasterControl, WaitForField) || !Put(MasterDelay, WholeField)
            || !Fetch(Wia, out var id) || id != WiaId || !Send(Cntl2, 1))
        {
            Put(UserControl, 0);
            return false;
        }

        Timing.DelayMilliseconds(1);
        if (!Send(Cntl1, FuseRom) || !Fetch(Asax, out _asaX) || !Fetch(Asax + 1, out _asaY) || !Fetch(Asax + 2, out _asaZ)
            || !Send(Cntl1, PowerDown))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);            // 100 us at least between two modes
        bytes[0] = Slave0;
        bytes[1] = Go | Magnetometer;
        bytes[2] = St1;
        bytes[3] = Go | 8;                      // eight bytes a sample: ST1 to ST2
        if (!Send(Cntl1, Continuous100Hz16Bit) || !I2c.Write(_bus, At, bytes))
        {
            return false;
        }

        return true;
    }

    /// <summary>Writes <paramref name="value"/> to the magnetometer's <paramref name="register"/>, through the MPU.</summary>
    private readonly bool Send(int register, int value) => Pass(Magnetometer, register, value);

    /// <summary>Reads the magnetometer's <paramref name="register"/>, through the MPU.</summary>
    private readonly bool Fetch(int register, out byte value)
    {
        value = 0;
        return Pass(Go | Magnetometer, register, 0) && Get(Slave4In, out value);
    }

    /// <summary>One byte to or from the magnetometer by the MPU's slave 4, which takes it at its next sample, 5 ms at most.</summary>
    private readonly bool Pass(int address, int register, int value)
    {
        Span<byte> bytes = stackalloc byte[5];
        bytes[0] = Slave4;
        bytes[1] = (byte)address;
        bytes[2] = (byte)register;
        bytes[3] = (byte)value;
        bytes[4] = Go;
        if (!I2c.Write(_bus, At, bytes))
        {
            return false;
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            Timing.DelayMilliseconds(1);
            if (!Get(MasterStatus, out var status))
            {
                return false;
            }

            if ((status & (Done | Refused)) != 0)
            {
                return (status & Refused) == 0;
            }
        }

        return false;
    }

    private readonly bool Put(int register, int value) => I2cRegisters.Write(_bus, At, register, value);

    private readonly bool Get(int register, out byte value)
    {
        Span<byte> bytes = stackalloc byte[1];
        var answered = I2cRegisters.Read(_bus, At, register, bytes);
        value = answered ? bytes[0] : (byte)0;
        return answered;
    }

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

/// <summary>Where an MPU-9250 answers, by the level of its AD0 pin (InvenSense's product specification, PS-MPU-9250A-01 rev. 1.0, table 4).</summary>
public enum Mpu9250Address
{
    /// <summary>AD0 low (to GND, or not wired on the usual modules): address 104, which modules write 0x68 (<see cref="Mpu9250.Address"/>).</summary>
    Ad0Low = 0x68,

    /// <summary>AD0 high (to VCC): address 105 (0x69), for a second one on the bus, or beside a DS1307.</summary>
    Ad0High = 0x69,
}
