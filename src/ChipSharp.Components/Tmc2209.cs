using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A TMC2209 stepper driver's settings over its one-wire serial port: the motor's current, the microsteps, StallGuard's
/// load reading and the driver's faults, beside <see cref="StepDir"/>, which moves the motor with the STEP and DIR pins.
/// <see cref="Uart.Open(int, int, int, int)"/> the port (115200 baud, say), make one, <see cref="Open"/> it and give it the motor's current
/// before the first step:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 115200);       // GPIO 4 through 1 kohm to PDN_UART, GPIO 5 straight to it
/// var driver = new Tmc2209(port: 1);
/// if (driver.Open() &amp;&amp; driver.Current(600) &amp;&amp; driver.Microsteps(16))   // 600 mA RMS a coil
/// {
///     var axis = new StepDir(step: 2, dir: 3, enable: 6);
///     axis.Step(3200, stepsPerSecond: 1600);      // one turn of a 1.8-degree motor
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The facts are Trinamic's "TMC2209 DATASHEET (Rev. 1.08 / 2022-MAY-25)". Its serial port is one wire, PDN_UART (4.):
/// the board's TX goes to it through 1 kohm and the board's RX sits on it directly (figure 4.1), so the board hears each
/// byte it sends as well as the driver's answers. A write is eight bytes (4.1.1): 5, the driver's address, the register
/// with bit 7 set, 32 bits with the high byte first, a CRC; a read is four (4.1.2), and its answer eight: 5, 255, the
/// register, the 32 bits, a CRC. An answer is looked for as that pattern with its CRC right, so the board's own bytes
/// before it are passed over, and boards that wire RX so that it does not hear them work too. The CRC (4.2) is the
/// polynomial x^8 + x^2 + x + 1 from 0 with each byte's lowest bit first; the datasheet gives a procedure for it and no
/// check value.
/// </para>
/// <para>
/// The driver answers no write, but counts each one it took (IFCNT, 4.1.1): <see cref="Write"/> reads the counter before
/// and after, tries once more when it did not go up by one, and says false when it still did not. Every wait ends: an
/// answer has 30 ms, which is time enough at 9600 baud, near the 9000 the driver needs at least (4.1.1); a read tries
/// twice.
/// </para>
/// <para>
/// <see cref="Open"/> finds the driver by the version its IOIN register has (0x21), then sets in GCONF (5.1)
/// pdn_disable (the pin is the serial port's alone), mstep_reg_select (the microsteps come from the register, as MS1 and
/// MS2 are the address now) and I_scale_analog off (the current is <see cref="Current"/>'s alone, and the module's
/// trimmer does nothing), and the pause before an answer that several drivers on one wire need (SENDDELAY 2). It moves
/// nothing and changes no current: until <see cref="Current"/> the driver has its reset setting, the most its sense
/// resistors allow, so give the current before the outputs are enabled.
/// </para>
/// <para>
/// The current, RMS in each coil (9.): (CS + 1) / 32 x VFS / (R + 20 milliohm) / sqrt(2), with CS from 0 to 31 (IRUN)
/// and VFS 325 mV, or 180 mV with vsense set. The driver takes the finer range whenever the current fits in it, and
/// rounds down, so the motor never gets more than asked. R is the module's sense resistor, two parts marked R110 (110
/// milliohm) on most StepStick-size modules: look at yours, as the current is wrong by as much as R is.
/// </para>
/// <para>
/// StallGuard (11.) reads the motor's load while it turns: 0 to 510, less for more load, in StealthChop only (the reset
/// mode) and only at speed; <see cref="StallThreshold"/> makes the driver's DIAG pin go high when the reading falls to twice
/// a threshold or below. Both depend on the motor, its current and its speed, so they are found by trying.
/// </para>
/// <para>
/// A driver whose motor supply went away forgets every setting: <see cref="Restarted"/> says so. A struct of 8 bytes, no
/// heap; nothing stops the program. Each member waits for the driver, 1 to 5 ms at 115200 baud, so an interrupt handler
/// cannot call them.
/// </para>
/// <para>
/// How far it is proven: <see cref="Tmc2209Core{TLine}"/> runs on the simulated Pico (rp2040js) against a model of the
/// driver's serial port and registers written from the datasheet (tools/rp2040-sim/devices/tmc2209.mjs), which has no
/// motor. It has not been tried with a real driver.
/// </para>
/// </remarks>
public struct Tmc2209
{
    private Tmc2209Core<SerialLine> _core;

    /// <summary>
    /// The driver on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has opened, at the
    /// <paramref name="address"/> its MS1 and MS2 pins give it (both low unless said), with sense resistors of
    /// <paramref name="senseMilliohms"/>. Nothing is sent yet.
    /// </summary>
    public Tmc2209(int port, Tmc2209Address address = Tmc2209Address.None, int senseMilliohms = 110) =>
        _core = new Tmc2209Core<SerialLine>(new SerialLine(port), address, senseMilliohms);

    /// <summary>
    /// Finds the driver and gives its settings to the serial port: true when a TMC2209 answered and took them. The
    /// motor's supply must be on, as the driver runs from it.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// The motor's current, RMS in each coil, in milliamperes while it steps, and <paramref name="holdPercent"/> of it
    /// (0 to 100) while it stands. Rounded down to one of the driver's 32 steps. False, and nothing changed, for a
    /// current its sense resistors cannot give (more than 1767 mA or less than 31 mA with 110 milliohm).
    /// </summary>
    public bool Current(int milliamperes, int holdPercent = 50) => _core.Current(milliamperes, holdPercent);

    /// <summary>
    /// How many steps of the STEP pin make a full step: 1, 2, 4, 8, 16, 32, 64, 128 or 256. The driver itself moves in
    /// 256ths between them, unless it is told not to. False for another number.
    /// </summary>
    public bool Microsteps(int count) => _core.Microsteps(count);

    /// <summary>
    /// Chops in SpreadCycle (true: louder, for high speeds) in place of StealthChop (false, as after power-up: quiet, and
    /// what StallGuard needs). Only while the motor stands.
    /// </summary>
    public bool SpreadCycle(bool on) => _core.SpreadCycle(on);

    /// <summary>
    /// Makes the DIAG pin go high when <see cref="StallGuard"/> falls to twice <paramref name="threshold"/> (0 to 255; 0
    /// is never) or below, while a 256th of a step takes at most <paramref name="slowestStep"/> of the driver's clocks (12
    /// MHz; 0 to 1_048_575, every speed): below some speed the reading means nothing.
    /// </summary>
    public bool StallThreshold(int threshold, int slowestStep = 1_048_575) => _core.StallThreshold(threshold, slowestStep);

    /// <summary>StallGuard's reading at the last full step: 0 (a load near the motor's limit) to 510 (none); -1 when the driver does not answer.</summary>
    public int StallGuard => _core.StallGuard;

    /// <summary>How long a 256th of a step takes now, in the driver's clocks (12 MHz); 1_048_575 while it stands, -1 when the driver does not answer.</summary>
    public int StepTime => _core.StepTime;

    /// <summary>What the driver has to say: too hot, a short, a coil that is not there, standing still; <see cref="Tmc2209Status.NoAnswer"/> when it does not answer.</summary>
    public Tmc2209Status Status => _core.Status;

    /// <summary>
    /// True when the driver has started afresh since the last call (or since <see cref="Open"/>): it has lost its settings,
    /// and <see cref="Open"/> and the current are to be given again.
    /// </summary>
    public bool Restarted => _core.Restarted;

    /// <summary>
    /// Writes <paramref name="value"/> to register <paramref name="register"/> (0 to 127, by the datasheet's chapter 5):
    /// true when the driver counted it.
    /// </summary>
    public bool Write(int register, uint value) => _core.Write(register, value);

    /// <summary>Reads register <paramref name="register"/> (0 to 127) into <paramref name="value"/>: false, and 0, when the driver does not answer.</summary>
    public bool Read(int register, out uint value) => _core.Read(register, out value);

    /// <summary>The CRC of a message to or from a TMC2209 (datasheet, 4.2): of every byte before the CRC itself.</summary>
    public static byte Crc(params ReadOnlySpan<byte> message)
    {
        var crc = 0;
        for (var i = 0; i < message.Length; i++)
        {
            crc = Crc(crc, message[i]);
        }

        return (byte)crc;
    }

    /// <summary>The CRC of what <paramref name="crc"/> is of and then <paramref name="value"/>.</summary>
    internal static int Crc(int crc, int value)
    {
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (((crc >> 7) ^ value) & 1) != 0 ? crc << 1 ^ 0x07 : crc << 1;
            crc &= 0xFF;
            value >>= 1;
        }

        return crc;
    }
}

/// <summary>
/// The address of a <see cref="Tmc2209"/> on its wire, 0 to 3: the pins named here are wired high (to VIO), the others low
/// (or open: the driver pulls them down).
/// </summary>
[Flags]
public enum Tmc2209Address
{
    /// <summary>MS1 and MS2 low: address 0.</summary>
    None = 0,

    /// <summary>MS1 high: 1 more.</summary>
    Ms1 = 1,

    /// <summary>MS2 high: 2 more.</summary>
    Ms2 = 2,
}

/// <summary>What a <see cref="Tmc2209"/> reports of itself and its motor (its DRV_STATUS register, datasheet 5.5.3).</summary>
[Flags]
public enum Tmc2209Status
{
    /// <summary>Nothing: it drives the motor.</summary>
    None = 0,

    /// <summary>It is getting too hot: less current, or air over it.</summary>
    Hot = 1,

    /// <summary>It was too hot and has switched its outputs off until it has cooled.</summary>
    Overheated = 2,

    /// <summary>Coil A is shorted to ground: the outputs are off until it is disabled.</summary>
    GroundShortA = 4,

    /// <summary>Coil B is shorted to ground: the outputs are off until it is disabled.</summary>
    GroundShortB = 8,

    /// <summary>Coil A's low side is shorted (to the motor's supply): the outputs are off until it is disabled.</summary>
    SupplyShortA = 16,

    /// <summary>Coil B's low side is shorted (to the motor's supply): the outputs are off until it is disabled.</summary>
    SupplyShortB = 32,

    /// <summary>Coil A seems not to be connected; only a slow move tells.</summary>
    OpenA = 64,

    /// <summary>Coil B seems not to be connected; only a slow move tells.</summary>
    OpenB = 128,

    /// <summary>The motor stands: no step for the last 2^20 clocks (87 ms).</summary>
    Standing = 256,

    /// <summary>The driver did not answer: its wiring, its address, its motor supply.</summary>
    NoAnswer = 512,
}

/// <summary>
/// The logic of <see cref="Tmc2209"/> over any <see cref="ISerialLine"/>: the messages, their CRC, the wire's echo and the
/// registers. <see cref="Tmc2209"/> runs it over a <see cref="SerialLine"/>; a test on .NET runs it over a fake driver. Its
/// members do what <see cref="Tmc2209"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each line type as a template, with no heap and no boxing (<c>where TLine : struct</c>).
/// </remarks>
public struct Tmc2209Core<TLine> where TLine : struct, ISerialLine
{
    // the messages (datasheet, 4.1)
    private const int Sync = 0x05;
    private const int Master = 0xFF;
    private const int WriteBit = 0x80;

    // the registers (chapter 5) and their bits
    private const int Gconf = 0x00;
    private const uint IScaleAnalog = 1 << 0;
    private const uint EnSpreadCycle = 1 << 2;
    private const uint PdnDisable = 1 << 6;
    private const uint MstepRegSelect = 1 << 7;
    private const int Gstat = 0x01;
    private const uint ResetFlag = 1 << 0;
    private const int Ifcnt = 0x02;
    private const int Slaveconf = 0x03;
    private const uint SendDelay2 = 2 << 8;
    private const int Ioin = 0x06;
    private const uint Version = 0x21;            // in bits 31 to 24
    private const int IholdIrun = 0x10;
    private const uint HoldDelay = 2 << 16;       // IHOLDDELAY: 2 x 2^18 clocks a step of the current, 44 ms
    private const int Tstep = 0x12;
    private const int Tcoolthrs = 0x14;
    private const int Sgthrs = 0x40;
    private const int SgResult = 0x41;
    private const int Chopconf = 0x6C;
    private const uint Vsense = 1 << 17;
    private const uint Mres = 0xF << 24;
    private const int DrvStatus = 0x6F;

    // (CS + 1) = I x (R + 20) / this, with I in mA and R in milliohm: VFS x 1000 / (32 x sqrt(2)), rounded up
    private const int NormalRange = 7182;         // VFS 325 mV
    private const int FineRange = 3978;           // VFS 180 mV

    private const uint AnswerTime = 30_000;       // microseconds: 12 bytes and the pause are 14 ms at 9600 baud
    private const uint Quiet = 1_400;             // 12 bits at 9000 baud: the wire idle, and the driver's output off (4.1, 4.3)

    private TLine _line;
    private readonly byte _address;
    private readonly ushort _sense;
    private int _heard;                           // when the last byte came

    /// <summary>The logic over <paramref name="line"/>, for the driver at <paramref name="address"/> with sense resistors of <paramref name="senseMilliohms"/>.</summary>
    public Tmc2209Core(TLine line, Tmc2209Address address = Tmc2209Address.None, int senseMilliohms = 110)
    {
        _line = line;
        _address = (byte)((int)address & 3);
        _sense = (ushort)(senseMilliohms is > 0 and <= 1000 ? senseMilliohms : 0);
        _heard = 0;
    }

    /// <inheritdoc cref="Tmc2209.Open"/>
    public bool Open() =>
        Read(Ioin, out var pins) && pins >> 24 == Version
        && Read(Gconf, out var configuration)
        && Write(Gconf, configuration & ~IScaleAnalog | PdnDisable | MstepRegSelect)
        && Write(Slaveconf, SendDelay2)
        && Write(Gstat, ResetFlag);

    /// <inheritdoc cref="Tmc2209.Current"/>
    public bool Current(int milliamperes, int holdPercent = 50)
    {
        if (milliamperes is <= 0 or > 10_000 || (uint)holdPercent > 100 || _sense == 0)
        {
            return false;
        }

        var drop = milliamperes * (_sense + 20);
        var scale = drop / FineRange;             // CS + 1
        var fine = scale <= 32;
        if (!fine)
        {
            scale = drop / NormalRange;
        }

        if (scale < 1 || drop > 32 * NormalRange || !Read(Chopconf, out var chopper))
        {
            return false;
        }

        var hold = scale * holdPercent / 100;
        var levels = (uint)((scale - 1) << 8 | (hold > 0 ? hold - 1 : 0)) | HoldDelay;

        // the smaller of the two current changes first, so that no more than the old or the new one flows between them
        return fine
            ? Write(Chopconf, chopper | Vsense) && Write(IholdIrun, levels)
            : Write(IholdIrun, levels) && Write(Chopconf, chopper & ~Vsense);
    }

    /// <inheritdoc cref="Tmc2209.Microsteps"/>
    public bool Microsteps(int count)
    {
        // MRES: 0 is 256, one more for each half of it, 8 a full step
        var resolution = 0u;
        while (resolution <= 8 && 256 >> (int)resolution != count)
        {
            resolution++;
        }

        return resolution <= 8 && Read(Chopconf, out var chopper) && Write(Chopconf, chopper & ~Mres | resolution << 24);
    }

    /// <inheritdoc cref="Tmc2209.SpreadCycle"/>
    public bool SpreadCycle(bool on) =>
        Read(Gconf, out var configuration)
        && Write(Gconf, on ? configuration | EnSpreadCycle : configuration & ~EnSpreadCycle);

    /// <inheritdoc cref="Tmc2209.StallThreshold"/>
    public bool StallThreshold(int threshold, int slowestStep = 1_048_575) =>
        (uint)threshold <= 255 && (uint)slowestStep <= 1_048_575
        && Write(Sgthrs, (uint)threshold) && Write(Tcoolthrs, (uint)slowestStep);

    /// <inheritdoc cref="Tmc2209.StallGuard"/>
    public int StallGuard => Read(SgResult, out var value) ? (int)(value & 0x3FF) : -1;

    /// <inheritdoc cref="Tmc2209.StepTime"/>
    public int StepTime => Read(Tstep, out var value) ? (int)(value & 0xFFFFF) : -1;

    /// <inheritdoc cref="Tmc2209.Status"/>
    public Tmc2209Status Status =>
        Read(DrvStatus, out var value) ? (Tmc2209Status)(value & 0xFF | value >> 31 << 8) : Tmc2209Status.NoAnswer;

    /// <inheritdoc cref="Tmc2209.Restarted"/>
    public bool Restarted => Read(Gstat, out var value) && (value & ResetFlag) != 0 && Write(Gstat, ResetFlag);

    /// <inheritdoc cref="Tmc2209.Write"/>
    public bool Write(int register, uint value)
    {
        if ((uint)register > 0x7F)
        {
            return false;
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!Read(Ifcnt, out var before))
            {
                return false;
            }

            var crc = Head(register | WriteBit);
            for (var shift = 24; shift >= 0; shift -= 8)
            {
                crc = Send(crc, (byte)(value >> shift));
            }

            _line.WriteByte((byte)crc);
            if (Read(Ifcnt, out var after) && (byte)(after - before) == 1)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc cref="Tmc2209.Read"/>
    public bool Read(int register, out uint value)
    {
        for (var attempt = 0; (uint)register <= 0x7F && attempt < 2; attempt++)
        {
            // what came before is no answer to this
            for (var count = 0; count < 256 && _line.ReadByte() >= 0; count++)
            {
            }

            _line.WriteByte((byte)Head(register));
            if (Answer(register, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Waits for the answer with <paramref name="register"/>'s value: 5, 255, the register, four bytes and the CRC of the
    /// seven, wherever it starts among the bytes that come (the board's own are among them).
    /// </summary>
    private bool Answer(int register, out uint value)
    {
        // the last eight bytes: the first four, and the four after them
        uint first = 0;
        uint last = 0;
        var from = _line.Microseconds();
        while (true)
        {
            var next = _line.ReadByte();
            if (next >= 0)
            {
                first = first << 8 | last >> 24;
                last = last << 8 | (uint)next;
                if (first >> 8 == (uint)(Sync << 16 | Master << 8 | register))
                {
                    value = first << 24 | last >> 8;
                    var crc = Tmc2209.Crc(Tmc2209.Crc(Tmc2209.Crc(0, Sync), Master), register);
                    for (var shift = 24; shift >= 0; shift -= 8)
                    {
                        crc = Tmc2209.Crc(crc, (byte)(value >> shift));
                    }

                    if (crc == next)
                    {
                        _heard = _line.Microseconds();
                        return true;
                    }
                }
            }

            if ((uint)(_line.Microseconds() - from) >= AnswerTime)
            {
                value = 0;
                _heard = _line.Microseconds();
                return false;
            }
        }
    }

    /// <summary>Sends a message's first three bytes, once the wire has been quiet for long enough: their CRC.</summary>
    private int Head(int register)
    {
        var quiet = (uint)(_line.Microseconds() - _heard);
        if (quiet < Quiet)
        {
            _line.Wait((int)(Quiet - quiet));
        }

        return Send(Send(Send(0, Sync), _address), register);
    }

    /// <summary>Sends a byte: the CRC with it.</summary>
    private int Send(int crc, int value)
    {
        _line.WriteByte((byte)value);
        return Tmc2209.Crc(crc, value);
    }
}
