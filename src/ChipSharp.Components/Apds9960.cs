using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Broadcom (Avago) APDS-9960 proximity, colour and gesture sensor on an I2C bus, at address 0x39, its only one. Make
/// one, <see cref="Open"/> it, then each <see cref="Read"/> takes the latest proximity and colour; opened with gestures,
/// <see cref="ReadGesture"/> tells a hand's swipe over it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var sensor = new Apds9960(bus: 0);
/// if (sensor.Open() &amp;&amp; sensor.Read())
/// {
///     Console.WriteLine($"{sensor.Proximity} {sensor.Red} {sensor.Green} {sensor.Blue} {sensor.Clear}");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Broadcom's datasheet ("APDS-9960 Digital Proximity, Ambient Light, RGB and Gesture Sensor",
/// AV02-4191EN) has it, its register set and their descriptions: ENABLE at 0x80 (PON bit 0, AEN bit 1: colour, PEN bit 2:
/// proximity, WEN bit 3: the wait between cycles, GEN bit 6: gestures); ATIME at 0x81 (256 - the colour's integration
/// cycles of 2.78 ms); WTIME at 0x83; PPULSE at 0x8E; CONTROL at 0x8F (LDRIVE, PGAIN, AGAIN); CONFIG2 at 0x90 (LED_BOOST;
/// bit 0 always 1); the id at 0x92 (0xAB); STATUS at 0x93 (AVALID bit 0, PVALID bit 1); the clear, red, green and blue
/// counts at 0x94 to 0x9B (16 bits each, the least significant byte first) and the proximity at 0x9C (8 bits).
/// <see cref="Open"/> reads the id (0xAB, or 0x9C or 0xA8 as some chips answer; another: false), turns everything off,
/// writes the colour's integration (ATIME 219: 37 cycles, 103 ms), the wait (WTIME 255: 2.78 ms), the proximity's pulses
/// (PPULSE 0x87: 8 of 16 µs), CONTROL (100 mA, proximity gain 4x, colour gain 4x) and CONFIG2 (no boost), then turns on
/// the oscillator, colour, proximity and the wait, and waits 120 ms for a first cycle. Each <see cref="Read"/> reads
/// STATUS, the four counts and the proximity in one transfer of ten bytes.
/// </para>
/// <para>
/// Gestures (<see cref="Open"/> with <c>gestures: true</c>): the gesture engine takes over from the proximity engine
/// whenever the proximity passes GPENTH (0xA0, 40) and keeps four photodiodes' counts (up, down, left, right) in a FIFO of
/// 32 datasets until they all fall below GEXTH (0xA1, 30); it is set up with GCONF1 (0xA2: an interrupt after 4
/// datasets), GCONF2 (0xA3: gain 4x, 100 mA, 2.8 ms between datasets), GPULSE (0xA6: 10 pulses of 32 µs), GCONF3 (0xAA:
/// all four photodiodes) and CONFIG2's LED boost of 300 %; GFLVL (0xAE) counts the datasets waiting, GSTATUS (0xAF,
/// GVALID bit 0) says they are there, and each four-byte read from GFIFO_U (0xFC) takes one dataset out; GCONF4 (0xAB,
/// GMODE bit 0) reads 0 once the engine has left. <see cref="ReadGesture"/> takes the datasets out as they come and keeps
/// the first and last whose four counts are all above 10, as the up-down and left-right ratios (u - d) × 100 / (u + d) and
/// (l - r) × 100 / (l + r); once the engine has left, the ratio that changed more, by at least 20, gives the direction
/// (<see cref="Apds9960Gesture"/>), with the signs SparkFun's APDS-9960 library uses for its breakout held with its pins
/// down. That is the whole of it: no near-far motion, no repeated gesture, no use of the INT pin.
/// </para>
/// <para>
/// A struct of 18 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false
/// and <see cref="ReadGesture"/> <see cref="Apds9960Gesture.None"/>; a <see cref="Read"/> that fails (no answer, or
/// neither a colour nor a proximity measured yet) leaves the values as they were. <see cref="Open"/> waits 120 ms;
/// <see cref="Read"/> and <see cref="ReadGesture"/> do not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="Ratio"/> and <see cref="Direction"/>
/// run on .NET too.
/// </para>
/// </remarks>
public struct Apds9960
{
    /// <summary>The APDS-9960's address, which it cannot change.</summary>
    public const int Address = 0x39;

    // the registers (datasheet, the register set)
    private const int Enable = 0x80;
    private const int Atime = 0x81;            // then 0x82 (reserved) and WTIME at 0x83
    private const int Wtime = 0x83;
    private const int Ppulse = 0x8E;           // then CONTROL at 0x8F and CONFIG2 at 0x90
    private const int IdRegister = 0x92;
    private const int Status = 0x93;           // then CDATAL at 0x94 ... BDATAH at 0x9B, PDATA at 0x9C
    private const int Gpenth = 0xA0;           // GPENTH, GEXTH, GCONF1, GCONF2, GOFFSET_U, GOFFSET_D, GPULSE (0xA6)
    private const int Gconf3 = 0xAA;           // then GCONF4 at 0xAB
    private const int Gconf4 = 0xAB;
    private const int Gflvl = 0xAE;            // then GSTATUS at 0xAF
    private const int GfifoU = 0xFC;           // U, D, L, R

    private const int PowerOn = 0x01;
    private const int ColourOn = 0x02;
    private const int ProximityOn = 0x04;
    private const int WaitOn = 0x08;
    private const int GesturesOn = 0x40;
    private const int ColourValid = 0x01;      // STATUS's AVALID
    private const int ProximityValid = 0x02;   // STATUS's PVALID
    private const int GestureValid = 0x01;     // GSTATUS's GVALID
    private const int GestureMode = 0x01;      // GCONF4's GMODE

    private const int Floor = 10;              // a dataset's counts all above this to count
    private const int Change = 20;             // the least change of a ratio that is a gesture

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _proximity;
    private ushort _clear, _red, _green, _blue;
    private bool _collecting;                  // a gesture's datasets have begun
    private sbyte _firstUpDown, _firstLeftRight, _lastUpDown, _lastLeftRight;

    /// <summary>
    /// The APDS-9960 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Apds9960(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks the id, sets the colour, proximity (and, with <paramref name="gestures"/>, gesture) engines up, turns them
    /// on and waits 120 ms for a first cycle. True when an APDS-9960 answered; false when nothing answers or another chip
    /// does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(bool gestures = false)
    {
        _open = false;
        _collecting = false;
        Span<byte> bytes = stackalloc byte[8];
        if (!I2cRegisters.Read(_bus, _address, IdRegister, bytes[..1])
            || (bytes[0] != 0xAB && bytes[0] != 0x9C && bytes[0] != 0xA8)
            || !I2cRegisters.Write(_bus, _address, Enable, 0)
            || !I2cRegisters.Write(_bus, _address, Atime, 219)
            || !I2cRegisters.Write(_bus, _address, Wtime, 255))
        {
            return false;
        }

        // PPULSE 8 pulses of 16 us; CONTROL LDRIVE 100 mA, PGAIN 4x, AGAIN 4x; CONFIG2 LED_BOOST 100 % (300 % for gestures)
        bytes[0] = Ppulse;
        bytes[1] = 0x87;
        bytes[2] = 0x09;
        bytes[3] = (byte)(gestures ? 0x31 : 0x01);
        if (!I2c.Write(_bus, _address, bytes[..4]))
        {
            return false;
        }

        if (gestures)
        {
            // GPENTH 40, GEXTH 30, GCONF1 4 datasets, GCONF2 4x / 100 mA / 2.8 ms, GOFFSET_U and _D 0, GPULSE 10 of 32 us
            bytes[0] = Gpenth;
            bytes[1] = 40;
            bytes[2] = 30;
            bytes[3] = 0x40;
            bytes[4] = 0x41;
            bytes[5] = 0;
            bytes[6] = 0;
            bytes[7] = 0xC9;
            if (!I2c.Write(_bus, _address, bytes)
                || !I2cRegisters.Write(_bus, _address, Gconf3, 0)
                || !I2cRegisters.Write(_bus, _address, Gconf4, 0))
            {
                return false;
            }
        }

        if (!I2cRegisters.Write(_bus, _address, Enable, PowerOn | ColourOn | ProximityOn | WaitOn | (gestures ? GesturesOn : 0)))
        {
            return false;
        }

        Timing.DelayMilliseconds(120);
        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest proximity and colour. True when it did; false before <see cref="Open"/>, when the chip does not
    /// answer or has measured neither yet, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[10];
        if (!_open || !I2cRegisters.Read(_bus, _address, Status, data) || (data[0] & (ColourValid | ProximityValid)) == 0)
        {
            return false;
        }

        if ((data[0] & ColourValid) != 0)
        {
            _clear = (ushort)(data[2] << 8 | data[1]);
            _red = (ushort)(data[4] << 8 | data[3]);
            _green = (ushort)(data[6] << 8 | data[5]);
            _blue = (ushort)(data[8] << 8 | data[7]);
        }

        if ((data[0] & ProximityValid) != 0)
        {
            _proximity = data[9];
        }

        return true;
    }

    /// <summary>
    /// Takes the gesture engine's datasets out as they come, and once it has left, the swipe they made:
    /// <see cref="Apds9960Gesture.None"/> until then, and for a hand that came and went without a clear direction, before
    /// <see cref="Open"/>, without gestures, or when the chip does not answer. Call it often (every 10 ms or so) while a
    /// hand may pass: the FIFO holds 32 datasets, about 0.1 s.
    /// </summary>
    public Apds9960Gesture ReadGesture()
    {
        Span<byte> bytes = stackalloc byte[4];
        if (!_open || !I2cRegisters.Read(_bus, _address, Gflvl, bytes[..2]))
        {
            return Apds9960Gesture.None;
        }

        if ((bytes[1] & GestureValid) != 0)
        {
            for (var level = bytes[0]; level > 0; level--)
            {
                if (!I2cRegisters.Read(_bus, _address, GfifoU, bytes))
                {
                    return Apds9960Gesture.None;
                }

                if (bytes[0] > Floor && bytes[1] > Floor && bytes[2] > Floor && bytes[3] > Floor)
                {
                    _lastUpDown = (sbyte)Ratio(bytes[0], bytes[1]);
                    _lastLeftRight = (sbyte)Ratio(bytes[2], bytes[3]);
                    if (!_collecting)
                    {
                        _firstUpDown = _lastUpDown;
                        _firstLeftRight = _lastLeftRight;
                        _collecting = true;
                    }
                }
            }
        }

        if (!_collecting || !I2cRegisters.Read(_bus, _address, Gconf4, bytes[..1]) || (bytes[0] & GestureMode) != 0)
        {
            return Apds9960Gesture.None;
        }

        _collecting = false;
        return Direction(_lastUpDown - _firstUpDown, _lastLeftRight - _firstLeftRight);
    }

    /// <summary>The proximity the last <see cref="Read"/> read: 0 (nothing near) to 255 (close, a few centimetres).</summary>
    public readonly int Proximity => _proximity;

    /// <summary>The clear count the last <see cref="Read"/> read.</summary>
    public readonly int Clear => _clear;

    /// <summary>The red count.</summary>
    public readonly int Red => _red;

    /// <summary>The green count.</summary>
    public readonly int Green => _green;

    /// <summary>The blue count.</summary>
    public readonly int Blue => _blue;

    /// <summary>The colour the last <see cref="Read"/> saw, whatever its brightness: each count × 255 / clear (<see cref="Tcs34725.ToColor"/>).</summary>
    public readonly Rgb Color => Tcs34725.ToColor(_red, _green, _blue, _clear);

    /// <summary>
    /// How much more <paramref name="a"/> saw than <paramref name="b"/>: (a - b) × 100 / (a + b), -100 to 100; 0 when both
    /// are 0. 90 against 10 is 80.
    /// </summary>
    public static int Ratio(int a, int b) => a + b == 0 ? 0 : (a - b) * 100 / (a + b);

    /// <summary>
    /// The swipe for a change of <paramref name="upDown"/> in the up-down ratio and <paramref name="leftRight"/> in the
    /// left-right one, from a gesture's first dataset to its last: the larger change, if it is at least 20, by its sign
    /// (up-down: below 0 up, above down; left-right: below 0 left, above right); <see cref="Apds9960Gesture.None"/>
    /// otherwise.
    /// </summary>
    public static Apds9960Gesture Direction(int upDown, int leftRight)
    {
        var ud = upDown < 0 ? -upDown : upDown;
        var lr = leftRight < 0 ? -leftRight : leftRight;
        if (ud < Change && lr < Change)
        {
            return Apds9960Gesture.None;
        }

        if (ud >= lr)
        {
            return upDown < 0 ? Apds9960Gesture.Up : Apds9960Gesture.Down;
        }

        return leftRight < 0 ? Apds9960Gesture.Left : Apds9960Gesture.Right;
    }
}

/// <summary>A swipe <see cref="Apds9960.ReadGesture"/> saw.</summary>
public enum Apds9960Gesture
{
    /// <summary>None (yet).</summary>
    None = 0,

    /// <summary>Up.</summary>
    Up = 1,

    /// <summary>Down.</summary>
    Down = 2,

    /// <summary>Left.</summary>
    Left = 3,

    /// <summary>Right.</summary>
    Right = 4,
}
