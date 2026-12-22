using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An ST VL53L0X time-of-flight distance sensor (the GY-530 and VL53L0X modules: a laser and a SPAD array, 30 to about
/// 1200 mm) on an I2C bus, at address 0x29. Make one, <see cref="Open"/> it (its setup takes some 90 transfers), then
/// each <see cref="Read"/> measures once, in about 33 ms:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var range = new Vl53l0x(bus: 0);
/// if (range.Open() &amp;&amp; range.Read() &amp;&amp; range.Valid)
/// {
///     Console.WriteLine(range.Millimeters);       // 291
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// ST publishes no register map for the VL53L0X: its datasheet (DS11555) points to its API (STSW-IMG005, the source of
/// "VL53L0X_DataInit", "VL53L0X_StaticInit" and "VL53L0X_PerformRefCalibration", with the user manual UM2039). What a
/// program must send is what that API sends; Pololu's vl53l0x-arduino library (MIT) boils it down to the shortest
/// sequence that works, and this driver sends the same sequence, written from those descriptions in its own code:
/// </para>
/// <list type="number">
/// <item><description>Check the model id (0xC0) is 0xEE; I/O at 2.8 V (0x89 bit 0, as the modules' regulator gives);
/// standard I2C (0x88 = 0); read the "stop variable" (0x91, behind the page sequence 0x80 = 1, 0xFF = 1, 0x00 = 0, and
/// back); turn off the MSRC and pre-range signal-rate checks (0x60 |= 0x12); a final-range signal-rate limit of 0.25
/// MCPS (0x44, 16 bits, 9.7 fixed point: 32); all sequence steps on (0x01 = 0xFF).</description></item>
/// <item><description>The reference SPADs: their count and kind from the chip's NVM (the page sequence, then 0x94 = 0x6B,
/// 0x83 = 0, wait until 0x83 is not 0, read 0x92: bits 6:0 the count, bit 7 an aperture kind), then keep that many of the
/// six bytes at 0xB0 (from the 12th for aperture SPADs) and write them back, with 0x4F = 0, 0x4E = 0x2C on page 1 and
/// 0xB6 = 0xB4.</description></item>
/// <item><description>ST's default tuning settings (the API's DefaultTuningSettings: 80 register writes, kept as data
/// here); the interrupt on a new sample (0x0A = 4, 0x84 bit 4 clear: active low; 0x0B = 1 clears it).</description></item>
/// <item><description>The sequence with MSRC and TCC off (0x01 = 0xE8), the final range's timeout made longer by what
/// they took, so the measurement keeps the 33 ms its default steps add up to (the API's SetMeasurementTimingBudget, from
/// the timeouts at 0x46, 0x50, 0x51, 0x70 and 0x71).</description></item>
/// <item><description>The two reference calibrations, VHV (0x01 = 1, 0x00 = 0x41) and phase (0x01 = 2, 0x00 = 1), each
/// waiting for 0x13's bits 2:0 and clearing the interrupt; then 0x01 = 0xE8 again.</description></item>
/// </list>
/// <para>
/// Each <see cref="Read"/> writes the stop variable back (the page sequence), starts one measurement (0x00 = 1), waits for
/// 0x00 bit 0 to clear and for 0x13's bits 2:0, reads the range status (0x14: bits 6:3, 11 a valid range) and the range
/// in millimetres (0x1E, 16 bits, the most significant byte first), and clears the interrupt. Left out, as Pololu's
/// library leaves them to options or leaves them out: continuous ranging, another timing budget (longer for accuracy,
/// shorter for speed), the long-range VCSEL periods, another signal-rate limit, a new I2C address (0x8A, for several
/// sensors with XSHUT), the GPIO interrupt pin, and ST's offset and cross-talk calibrations.
/// </para>
/// <para>
/// A struct of 8 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: every wait has a bound (about 100 ms), and then the method says false; before
/// <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails
/// leaves the values as they were. <see cref="Read"/> waits about 33 ms, so an interrupt handler cannot call it. A range
/// of 8190 or more, or a status other than 11 (<see cref="Valid"/> false), is no target within reach.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.WriteRead"/> and <see cref="Timing"/>. <see cref="DecodeTimeout"/>
/// and <see cref="EncodeTimeout"/> run on .NET too.
/// </para>
/// </remarks>
public struct Vl53l0x
{
    /// <summary>The VL53L0X's address after power-on.</summary>
    public const int Address = 0x29;

    // the registers, by the names of ST's API (vl53l0x_device.h)
    private const int SysrangeStart = 0x00;
    private const int SystemSequenceConfig = 0x01;
    private const int SystemInterruptConfigGpio = 0x0A;
    private const int SystemInterruptClear = 0x0B;
    private const int ResultInterruptStatus = 0x13;
    private const int ResultRangeStatus = 0x14;          // the range in millimetres at + 10
    private const int FinalRangeMinCountRateLimit = 0x44;
    private const int MsrcConfigTimeoutMacrop = 0x46;
    private const int PreRangeVcselPeriod = 0x50;
    private const int PreRangeTimeoutMacropHi = 0x51;
    private const int MsrcConfigControl = 0x60;
    private const int FinalRangeVcselPeriod = 0x70;
    private const int FinalRangeTimeoutMacropHi = 0x71;
    private const int GpioHvMuxActiveHigh = 0x84;
    private const int PadSclSdaExtsupHv = 0x89;
    private const int GlobalConfigSpadEnablesRef0 = 0xB0;
    private const int ModelId = 0xC0;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _stopVariable;
    private byte _status;
    private ushort _millimeters;

    /// <summary>
    /// The VL53L0X on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Vl53l0x(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks the model id and sets the sensor up for single measurements (the steps above), in some 90 transfers and up
    /// to about 250 ms of waits for the SPAD information and the two calibrations. True when it did; false when nothing
    /// answers, another chip does, or a step does not finish in time, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        var id = ReadByte(ModelId);
        if (id != 0xEE)
        {
            return false;
        }

        // 1. VL53L0X_DataInit: 2.8 V I/O, standard I2C, the stop variable, the signal-rate checks and limit, every step on
        var pad = ReadByte(PadSclSdaExtsupHv);
        if (pad < 0 || !Write(PadSclSdaExtsupHv, pad | 0x01) || !Write(0x88, 0x00) || !OpenPage())
        {
            return false;
        }

        var stop = ReadByte(0x91);
        var control = stop < 0 || !ClosePage() ? -1 : ReadByte(MsrcConfigControl);
        if (control < 0 || !Write(MsrcConfigControl, control | 0x12)
            || !I2cRegisters.WriteWord(_bus, _address, FinalRangeMinCountRateLimit, 32)
            || !Write(SystemSequenceConfig, 0xFF))
        {
            return false;
        }

        _stopVariable = (byte)stop;

        // 2. the reference SPADs (VL53L0X_StaticInit's part of them, from the NVM)
        if (!ReferenceSpads())
        {
            return false;
        }

        // 3. the default tuning settings, then the interrupt on a new sample, active low, cleared
        var tuning = TuningSettings;
        for (var i = 0; i < tuning.Length; i += 2)
        {
            if (!Write(tuning[i], tuning[i + 1]))
            {
                return false;
            }
        }

        var mux = ReadByte(GpioHvMuxActiveHigh);
        if (!Write(SystemInterruptConfigGpio, 0x04) || mux < 0 || !Write(GpioHvMuxActiveHigh, mux & ~0x10)
            || !Write(SystemInterruptClear, 0x01))
        {
            return false;
        }

        // 4. MSRC and TCC off, their time given to the final range, so the measurement stays at its 33 ms
        if (!KeepTimingBudget() || !Write(SystemSequenceConfig, 0xE8))
        {
            return false;
        }

        // 5. the VHV and phase calibrations
        if (!Write(SystemSequenceConfig, 0x01) || !Calibrate(0x40)
            || !Write(SystemSequenceConfig, 0x02) || !Calibrate(0x00)
            || !Write(SystemSequenceConfig, 0xE8))
        {
            return false;
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Measures once, in about 33 ms. True when it did; false before <see cref="Open"/>, when the sensor does not answer
    /// or the measurement does not finish within about 100 ms, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open || !OpenPage() || !Write(0x91, _stopVariable) || !ClosePage() || !Write(SysrangeStart, 0x01))
        {
            return false;
        }

        // the start bit clears when the measurement has begun, then the interrupt says it is done
        if (!WaitUntil(SysrangeStart, 0x01, 0) || !WaitUntil(ResultInterruptStatus, 0x07, -1))
        {
            return false;
        }

        Span<byte> result = stackalloc byte[12];
        if (!I2cRegisters.Read(_bus, _address, ResultRangeStatus, result) || !Write(SystemInterruptClear, 0x01))
        {
            return false;
        }

        _status = (byte)((result[0] & 0x78) >> 3);
        _millimeters = (ushort)(result[10] << 8 | result[11]);
        return true;
    }

    /// <summary>The distance the last <see cref="Read"/> measured, in millimetres; 8190 or more: nothing within reach.</summary>
    public readonly int Millimeters => _millimeters;

    /// <summary>The range status the last <see cref="Read"/> read (0x14's bits 6:3): 11 is a valid range.</summary>
    public readonly int Status => _status;

    /// <summary>Whether the last <see cref="Read"/> measured a target: its status 11 and its range below 8190 mm.</summary>
    public readonly bool Valid => _status == 11 && _millimeters < 8190;

    /// <summary>
    /// A sequence step's timeout in macro periods from its 16-bit register (ST's API, VL53L0X_decode_timeout): (the low
    /// byte × 2^the high byte) + 1. 0x01FE is 509, 0x0096 is 151, 0x0294 is 593.
    /// </summary>
    public static int DecodeTimeout(int register) => ((register & 0xFF) << ((register >> 8) & 0xFF)) + 1;

    /// <summary>
    /// The 16-bit register of a timeout of <paramref name="macroPeriods"/> (ST's API, VL53L0X_encode_timeout): the
    /// periods - 1 halved until it fits a byte, the halvings in the high byte. 593 is 0x0294, 509 is 0x01FE; 0 is 0.
    /// </summary>
    public static int EncodeTimeout(int macroPeriods)
    {
        if (macroPeriods <= 0)
        {
            return 0;
        }

        var low = macroPeriods - 1;
        var high = 0;
        while (low > 0xFF)
        {
            low >>= 1;
            high++;
        }

        return high << 8 | low;
    }

    /// <summary>
    /// The count and kind of the reference SPADs from the NVM, and the SPAD map at 0xB0 kept to that many (ST's API,
    /// VL53L0X_get_info_from_device and the reference SPAD set-up as Pololu's library does it).
    /// </summary>
    private bool ReferenceSpads()
    {
        // into the NVM's page, ask for the SPAD information, wait for it
        if (!OpenPage() || !Write(0xFF, 0x06))
        {
            return false;
        }

        var strobe = ReadByte(0x83);
        if (strobe < 0 || !Write(0x83, strobe | 0x04) || !Write(0xFF, 0x07) || !Write(0x81, 0x01) || !Write(0x80, 0x01)
            || !Write(0x94, 0x6B) || !Write(0x83, 0x00) || !WaitUntil(0x83, 0xFF, -1) || !Write(0x83, 0x01))
        {
            return false;
        }

        var info = ReadByte(0x92);
        if (info < 0 || !Write(0x81, 0x00) || !Write(0xFF, 0x06))
        {
            return false;
        }

        strobe = ReadByte(0x83);
        if (strobe < 0 || !Write(0x83, strobe & ~0x04) || !Write(0xFF, 0x01) || !Write(0x00, 0x01) || !Write(0xFF, 0x00)
            || !Write(0x80, 0x00))
        {
            return false;
        }

        var count = info & 0x7F;
        var first = (info & 0x80) != 0 ? 12 : 0;

        // the map: keep the first `count` SPADs that are set, from `first` on
        Span<byte> map = stackalloc byte[7];
        if (!I2cRegisters.Read(_bus, _address, GlobalConfigSpadEnablesRef0, map[1..]))
        {
            return false;
        }

        var enabled = 0;
        for (var i = 0; i < 48; i++)
        {
            var bit = 1 << (i & 7);
            if (i < first || enabled == count)
            {
                map[1 + (i >> 3)] &= (byte)~bit;
            }
            else if ((map[1 + (i >> 3)] & bit) != 0)
            {
                enabled++;
            }
        }

        map[0] = GlobalConfigSpadEnablesRef0;
        return Write(0xFF, 0x01) && Write(0x4F, 0x00) && Write(0x4E, 0x2C) && Write(0xFF, 0x00) && Write(0xB6, 0xB4)
            && I2c.Write(_bus, _address, map);
    }

    /// <summary>
    /// Lengthens the final range's timeout by what TCC took (its timeout, as the MSRC's, and 590 µs of overhead) and the
    /// 590 µs between ST's two start overheads (1910 and 1320 µs), as SetMeasurementTimingBudget does after the sequence
    /// loses MSRC and TCC, the pre-range on: the final range's macro periods there count the pre-range's too.
    /// </summary>
    private readonly bool KeepTimingBudget()
    {
        var preVcsel = ReadByte(PreRangeVcselPeriod);
        var msrc = ReadByte(MsrcConfigTimeoutMacrop);
        var finalVcsel = ReadByte(FinalRangeVcselPeriod);
        if (preVcsel < 0 || msrc < 0 || finalVcsel < 0
            || !I2cRegisters.ReadWord(_bus, _address, PreRangeTimeoutMacropHi, out var preRegister)
            || !I2cRegisters.ReadWord(_bus, _address, FinalRangeTimeoutMacropHi, out var finalRegister))
        {
            return false;
        }

        var preMacro = MacroPeriodNanoseconds((preVcsel + 1) << 1);
        var finalMacro = MacroPeriodNanoseconds((finalVcsel + 1) << 1);
        var pre = DecodeTimeout(preRegister);
        var tccMicroseconds = ((uint)(msrc + 1) * preMacro + 500) / 1000;
        var finalMicroseconds = ((uint)(DecodeTimeout(finalRegister) - pre) * finalMacro + 500) / 1000;
        var longer = finalMicroseconds + tccMicroseconds + 1180;
        var periods = (int)((longer * 1000 + finalMacro / 2) / finalMacro) + pre;
        return I2cRegisters.WriteWord(_bus, _address, FinalRangeTimeoutMacropHi, EncodeTimeout(periods));
    }

    /// <summary>A macro period in nanoseconds for a VCSEL period of <paramref name="pclks"/> (ST's API: 2304 PLL periods of 1.655 ns each, × the VCSEL period).</summary>
    private static uint MacroPeriodNanoseconds(int pclks) => ((uint)2304 * (uint)pclks * 1655 + 500) / 1000;

    /// <summary>One reference calibration (ST's API, VL53L0X_perform_single_ref_calibration): start, wait, clear, stop.</summary>
    private readonly bool Calibrate(int vhv) =>
        Write(SysrangeStart, 0x01 | vhv) && WaitUntil(ResultInterruptStatus, 0x07, -1)
        && Write(SystemInterruptClear, 0x01) && Write(SysrangeStart, 0x00);

    /// <summary>
    /// Reads <paramref name="register"/> every millisecond, up to 100 times, until its bits in <paramref name="mask"/> are
    /// <paramref name="value"/> (-1: until any of them is set). False when they never are or nothing answers.
    /// </summary>
    private readonly bool WaitUntil(int register, int mask, int value)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var read = ReadByte(register);
            if (read < 0)
            {
                return false;
            }

            if (value < 0 ? (read & mask) != 0 : (read & mask) == value)
            {
                return true;
            }

            Timing.DelayMilliseconds(1);
        }

        return false;
    }

    /// <summary>The page sequence before the stop variable: 0x80 = 1, 0xFF = 1, 0x00 = 0.</summary>
    private readonly bool OpenPage() => Write(0x80, 0x01) && Write(0xFF, 0x01) && Write(0x00, 0x00);

    /// <summary>And back: 0x00 = 1, 0xFF = 0, 0x80 = 0.</summary>
    private readonly bool ClosePage() => Write(0x00, 0x01) && Write(0xFF, 0x00) && Write(0x80, 0x00);

    private readonly bool Write(int register, int value) => I2cRegisters.Write(_bus, _address, register, value);

    private readonly int ReadByte(int register)
    {
        Span<byte> one = stackalloc byte[1];
        return I2cRegisters.Read(_bus, _address, register, one) ? one[0] : -1;
    }

    /// <summary>
    /// ST's DefaultTuningSettings (the API's vl53l0x_tuning.h, which Pololu's library writes the same), as register and
    /// value pairs, 0xFF choosing the page: constant data, in flash.
    /// </summary>
    private static ReadOnlySpan<byte> TuningSettings =>
    [
        0xFF, 0x01, 0x00, 0x00,
        0xFF, 0x00, 0x09, 0x00, 0x10, 0x00, 0x11, 0x00, 0x24, 0x01, 0x25, 0xFF, 0x75, 0x00,
        0xFF, 0x01, 0x4E, 0x2C, 0x48, 0x00, 0x30, 0x20,
        0xFF, 0x00, 0x30, 0x09, 0x54, 0x00, 0x31, 0x04, 0x32, 0x03, 0x40, 0x83, 0x46, 0x25, 0x60, 0x00, 0x27, 0x00,
        0x50, 0x06, 0x51, 0x00, 0x52, 0x96, 0x56, 0x08, 0x57, 0x30, 0x61, 0x00, 0x62, 0x00, 0x64, 0x00, 0x65, 0x00,
        0x66, 0xA0,
        0xFF, 0x01, 0x22, 0x32, 0x47, 0x14, 0x49, 0xFF, 0x4A, 0x00,
        0xFF, 0x00, 0x7A, 0x0A, 0x7B, 0x00, 0x78, 0x21,
        0xFF, 0x01, 0x23, 0x34, 0x42, 0x00, 0x44, 0xFF, 0x45, 0x26, 0x46, 0x05, 0x40, 0x40, 0x0E, 0x06, 0x20, 0x1A,
        0x43, 0x40,
        0xFF, 0x00, 0x34, 0x03, 0x35, 0x44,
        0xFF, 0x01, 0x31, 0x04, 0x4B, 0x09, 0x4C, 0x05, 0x4D, 0x04,
        0xFF, 0x00, 0x44, 0x00, 0x45, 0x20, 0x47, 0x08, 0x48, 0x28, 0x67, 0x00, 0x70, 0x04, 0x71, 0x01, 0x72, 0xFE,
        0x76, 0x00, 0x77, 0x00,
        0xFF, 0x01, 0x0D, 0x01,
        0xFF, 0x00, 0x80, 0x01, 0x01, 0xF8,
        0xFF, 0x01, 0x8E, 0x01, 0x00, 0x01, 0xFF, 0x00, 0x80, 0x00,
    ];
}
