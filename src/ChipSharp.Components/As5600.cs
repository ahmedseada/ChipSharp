using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What <see cref="As5600.Magnet"/> says of the magnet, from the STATUS register's MD, ML and MH bits.</summary>
public enum As5600Magnet : byte
{
    /// <summary>The sensor did not answer.</summary>
    Unknown = 0,

    /// <summary>No magnet: MD (magnet detected) is 0.</summary>
    Missing,

    /// <summary>A magnet, but too weak or too far: ML, the AGC's maximum gain overflow.</summary>
    TooWeak,

    /// <summary>A magnet, but too strong or too near: MH, the AGC's minimum gain overflow.</summary>
    TooStrong,

    /// <summary>A magnet the sensor reads well: MD, and neither ML nor MH.</summary>
    Good,
}

/// <summary>
/// An ams AS5600 magnetic angle sensor (the "AS5600 encoder" modules) on an I2C bus, at its one address, 0x36: the angle
/// of a diametrically magnetized magnet turning above it, in 4096 steps a turn, with no contact. <see cref="I2c.Open"/>
/// the bus (up to 1 MHz), <see cref="Open"/> it, then read it as often as you like:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var knob = new As5600(bus: 0);
/// if (knob.Open() &amp;&amp; knob.Magnet() == As5600Magnet.Good)
/// {
///     int raw = knob.RawAngle();                       // 0 to 4095: 1024 is a quarter turn
///     Console.WriteLine(As5600.ToCentidegrees(raw));   // 9000: 90.00 degrees
///     knob.SetZeroPosition(raw);                       // here is 0 from now on, until the power goes
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The registers as ams's AS5600 datasheet (v1-06, 2018-Jun-20) has them, figure 21: ZPOS at 0x01-0x02 and MPOS at
/// 0x03-0x04 (the start and stop positions), STATUS at 0x0B, RAW ANGLE at 0x0C-0x0D, ANGLE at 0x0E-0x0F and MAGNITUDE at
/// 0x1B-0x1C, each 12 bits, its bits 11:8 in the low four bits of the first register and 7:0 in the second. A read
/// sends the register's number, then two bytes after a repeated start (figure 20; the address pointer goes up by one a
/// byte, "I2C Modes"). <see cref="RawAngle"/> is the angle as measured; <see cref="Angle"/> is it scaled to the range
/// from ZPOS to MPOS (all of a turn while both are 0, the factory's), with 10 steps of hysteresis at the turn's end
/// ("ANGLE/RAW ANGLE Register"). STATUS (figure 23): MD, bit 5, a magnet was detected; ML, bit 4, the AGC's maximum
/// gain overflow, the magnet too weak; MH, bit 3, its minimum gain overflow, too strong: <see cref="Magnet"/> reads them
/// as an <see cref="As5600Magnet"/>. MAGNITUDE is the size of the field, as the sensor's CORDIC computes it.
/// </para>
/// <para>
/// <see cref="SetZeroPosition"/> and <see cref="SetMaxPosition"/> write ZPOS and MPOS as the datasheet's "Angle
/// Programming", option A, steps 3 and 5, do: the register read first, its bits 7:4 kept (figure 21, note 1: blank
/// fields may hold factory settings), the 12 bits written, then 1 ms waited, after which the output has the new
/// setting (figure 24, note 1). The range from ZPOS to MPOS must be more than 18 degrees (205 steps). These writes are
/// the volatile registers only, lost when the power goes (note 2: at power-up the registers take what is permanently
/// programmed). The permanent programming is left out on purpose: the driver never writes the BURN register (0xFF,
/// whose BURN_ANGLE a chip takes at most 3 times and BURN_SETTING once), and nothing here can.
/// </para>
/// <para>
/// <see cref="Open"/> waits 10 ms, the most the sensor takes to power up (T_PU, figure 10), then asks for it on the bus.
/// The sensor runs on 3.3 V or 5 V (the modules have both pins), its I2C at the same level. Its DIR pin sets which way
/// the angle grows: GND for clockwise, VDD for counterclockwise (option A, step 4); a module leaves it to you.
/// </para>
/// <para>
/// A readonly struct of 2 bytes and no heap, on a chip without a heap too; one made with <c>default</c> rather than
/// <c>new</c> has no address and answers nothing (-1, false, <see cref="As5600Magnet.Unknown"/>), with no transfer.
/// Nothing allocates and nothing stops the program: a read that gets no answer says -1. <see cref="Open"/> and the two
/// writes wait (10 ms, 1 ms), so an interrupt handler should not call them; the reads do not wait (one transfer each,
/// about 0.4 ms at 100 kHz).
/// </para>
/// <para>
/// How it is tested so far: on .NET, the 12-bit decoding (<see cref="FromRegisters"/>), the magnet's states from
/// every STATUS byte (<see cref="ToMagnet"/>) and the angle in hundredths of a degree for every count
/// (<see cref="ToCentidegrees"/>), against the datasheet; that no method of it loads the constant 0xFF, so none can
/// write BURN; a PC test that checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c> do, for
/// the Uno (no heap, no floating point); and end to end on the simulated Pico and Uno, against the simulators' AS5600
/// model (tools/rp2040-sim/devices/as5600.mjs): the raw angle, the magnet and its magnitude, a sensor with no magnet, the
/// start position moved with ZPOS's upper four bits kept, and no write of BURN on the bus. A board will be its first
/// real run.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.WriteRead"/>, <see cref="I2c.Write"/>, <see cref="I2c.Probe"/> and
/// <see cref="Timing.DelayMilliseconds"/>: ChipSharp compiles what a program calls of it with the program, for a chip
/// whose target has I2C. The static methods run on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct As5600
{
    /// <summary>The AS5600's I2C address: 0x36, its only one.</summary>
    public const int Address = 0x36;

    // the registers (figure 21): the first of each pair holds bits 11:8, the second 7:0
    private const int ZeroRegister = 0x01;            // ZPOS
    private const int MaxRegister = 0x03;             // MPOS
    private const int StatusRegister = 0x0B;
    private const int RawAngleRegister = 0x0C;
    private const int AngleRegister = 0x0E;
    private const int MagnitudeRegister = 0x1B;

    // STATUS's bits (figure 23)
    private const int Detected = 0x20;                // MD
    private const int Weak = 0x10;                    // ML
    private const int Strong = 0x08;                  // MH

    private readonly byte _bus;
    private readonly byte _address;                   // 0x36; 0 in one made with default: no sensor

    /// <summary>
    /// The AS5600 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until a method is
    /// called.
    /// </summary>
    public As5600(int bus)
    {
        _bus = (byte)bus;
        _address = Address;
    }

    /// <summary>
    /// Waits the 10 ms the sensor takes to power up, then asks for it at 0x36: true when it answered; false when nothing
    /// did (then the other methods say -1 too, as nothing answers them).
    /// </summary>
    public bool Open()
    {
        if (_address == 0)
        {
            return false;
        }

        Timing.DelayMilliseconds(10);
        return I2c.Probe(_bus, _address);
    }

    /// <summary>The angle as measured, unscaled (RAW ANGLE): 0 to 4095, 4096 a turn; -1 when the sensor does not answer.</summary>
    public int RawAngle() => Read12(RawAngleRegister);

    /// <summary>
    /// The angle scaled to the range from <see cref="ZeroPosition"/> to <see cref="MaxPosition"/> (ANGLE): 0 to 4095;
    /// the same as <see cref="RawAngle"/> while both are 0. -1 when the sensor does not answer.
    /// </summary>
    public int Angle() => Read12(AngleRegister);

    /// <summary>The size of the magnet's field as the sensor computes it (MAGNITUDE): 0 to 4095; -1 when it does not answer.</summary>
    public int Magnitude() => Read12(MagnitudeRegister);

    /// <summary>
    /// The STATUS register's bits: 0x20 (MD) a magnet detected, 0x10 (ML) too weak, 0x08 (MH) too strong; its other
    /// bits 0. -1 when the sensor does not answer.
    /// </summary>
    public int Status()
    {
        Span<byte> status = stackalloc byte[1];
        return Read(StatusRegister, status) ? status[0] & (Detected | Weak | Strong) : -1;
    }

    /// <summary>The magnet as STATUS has it: <see cref="ToMagnet"/> of <see cref="Status"/>.</summary>
    public As5600Magnet Magnet() => ToMagnet(Status());

    /// <summary>The start position (ZPOS): 0 to 4095, 0 unless set or programmed; -1 when the sensor does not answer.</summary>
    public int ZeroPosition() => Read12(ZeroRegister);

    /// <summary>The stop position (MPOS): 0 to 4095, 0 unless set or programmed; -1 when the sensor does not answer.</summary>
    public int MaxPosition() => Read12(MaxRegister);

    /// <summary>
    /// Makes <paramref name="position"/> (0 to 4095, a <see cref="RawAngle"/>) the start of <see cref="Angle"/>'s range
    /// until the power goes, then waits the 1 ms the output takes to have it. True when the sensor took it; false for a
    /// position out of range, or when it does not answer.
    /// </summary>
    public bool SetZeroPosition(int position) => Write12(ZeroRegister, position);

    /// <summary>
    /// Makes <paramref name="position"/> (0 to 4095, a <see cref="RawAngle"/>) the end of <see cref="Angle"/>'s range
    /// until the power goes (more than 18 degrees, 205 steps, from the start), then waits 1 ms. True when the sensor
    /// took it; false for a position out of range, or when it does not answer.
    /// </summary>
    public bool SetMaxPosition(int position) => Write12(MaxRegister, position);

    /// <summary>
    /// The 12-bit value of a register pair: bits 11:8 from the low four bits of <paramref name="high"/>, 7:0 from
    /// <paramref name="low"/> (0x0F and 0xFF give 4095; the high byte's upper four bits are not part of it).
    /// </summary>
    public static int FromRegisters(int high, int low) => (high & 0x0F) << 8 | (byte)low;

    /// <summary>
    /// What a STATUS byte says of the magnet: <see cref="As5600Magnet.Missing"/> without MD (0x20), then
    /// <see cref="As5600Magnet.TooWeak"/> with ML (0x10), <see cref="As5600Magnet.TooStrong"/> with MH (0x08), else
    /// <see cref="As5600Magnet.Good"/>; <see cref="As5600Magnet.Unknown"/> for -1 (no answer).
    /// </summary>
    public static As5600Magnet ToMagnet(int status) =>
        status < 0 ? As5600Magnet.Unknown
        : (status & Detected) == 0 ? As5600Magnet.Missing
        : (status & Weak) != 0 ? As5600Magnet.TooWeak
        : (status & Strong) != 0 ? As5600Magnet.TooStrong
        : As5600Magnet.Good;

    /// <summary>
    /// A count of 4096 a turn (an angle, a position) in hundredths of a degree, rounded: 1024 is 9000, 4095 is 35991;
    /// -1 stays -1.
    /// </summary>
    public static int ToCentidegrees(int count) => count < 0 ? -1 : (count * 36000 + 2048) >> 12;

    /// <summary>The 12-bit value of the register pair at <paramref name="register"/>; -1 when the sensor does not answer.</summary>
    private int Read12(int register)
    {
        Span<byte> pair = stackalloc byte[2];
        return Read(register, pair) ? FromRegisters(pair[0], pair[1]) : -1;
    }

    /// <summary>
    /// Writes <paramref name="value"/> (0 to 4095) to the register pair at <paramref name="register"/> (ZPOS or MPOS
    /// only), keeping the first register's bits 7:4, then waits 1 ms.
    /// </summary>
    private bool Write12(int register, int value)
    {
        Span<byte> bytes = stackalloc byte[3];
        if ((uint)value > 4095 || !Read(register, bytes.Slice(1, 2)))
        {
            return false;
        }

        bytes[0] = (byte)register;
        bytes[1] = (byte)((bytes[1] & 0xF0) | value >> 8);
        bytes[2] = (byte)value;
        if (!I2c.Write(_bus, _address, bytes))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);
        return true;
    }

    /// <summary>Reads as many registers as <paramref name="values"/> holds from <paramref name="register"/> on; false when nothing answers.</summary>
    private bool Read(int register, Span<byte> values) =>
        _address != 0 && I2cRegisters.Read(_bus, _address, register, values);
}
