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
/// <see cref="Open"/> reads the id (0xAB; 0x9C, which SparkFun's library takes, and 0xA8, which some
/// modules are said to answer, are not in the datasheet and are taken too; another: false), turns everything off,
/// writes the colour's integration (ATIME 219: 37 cycles, 103 ms), the wait (WTIME 255: 2.78 ms), and the proximity as
/// the datasheet measures its own figures (its proximity characteristics: PPULSE 0x47, 8 pulses of 8 µs, and in CONTROL
/// 100 mA and a gain of 4x; no boost in CONFIG2), a colour gain of 4x, then turns on the oscillator, colour, proximity
/// and the wait, and waits for a first cycle of both, about 120 ms (200 ms at most). Each <see cref="Read"/> reads
/// STATUS, the four counts and the proximity in one transfer of ten bytes; reading them clears AVALID and PVALID until
/// the next cycle ends.
/// </para>
/// <para>
/// Gestures (<see cref="Open"/> with <c>gestures: true</c>): the gesture engine takes over from the proximity engine
/// whenever the proximity reaches GPENTH (0xA0, 32) and keeps four photodiodes' counts (up, down, left, right) in a FIFO
/// of 32 datasets until all four are below GEXTH (0xA1, 16) twice running (GCONF1, 0xA2). With the datasheet's own
/// conditions again (its gesture characteristics: GCONF2, 0xA3, gain 4x, 100 mA; GPULSE, 0xA6, 8 pulses of 8 µs) a hand
/// at 10 cm gives a proximity of about 120 and some 60 counts a photodiode, both falling with the square of the distance,
/// and nothing near gives 25 counts a pair at most: so a gesture starts at about 19 cm. GCONF2 also waits 2.8 ms between
/// datasets; GFLVL (0xAE) counts those waiting, each four-byte read from GFIFO_U (0xFC) takes one out, and GCONF4 (0xAB,
/// GMODE bit 0) reads 0 once the engine has left.
/// </para>
/// <para>
/// How a swipe is told, from the datasheet's "Directional Orientation" (figure 11): the photodiode on the side the hand
/// comes from sees more of it as it enters, and less as it leaves. So <see cref="ReadGesture"/> adds up, for each
/// dataset, up - down and left - right, each times how much the light has risen (or, below 0, fallen) since the dataset
/// before: a hand moving down sees up first, which makes the up-down sum positive on the way in and on the way out. Once
/// the engine has left, the larger sum gives the direction, if it is an eighth of the light times its changes or more
/// (<see cref="Direction"/>). Up, down, left and right are the photodiodes' own sides, as the datasheet draws them: turn
/// them with the module. That is the whole of it: no near-far motion, no repeated gesture, no use of the INT pin. The
/// arithmetic is ChipSharp's own and has run on made-up datasets only, never yet with a hand over a real sensor.
/// </para>
/// <para>
/// The FIFO keeps 32 datasets, some 0.13 s: when it is full, the newest are lost.
/// </para>
/// <para>
/// A struct of 28 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false
/// and <see cref="ReadGesture"/> <see cref="Apds9960Gesture.None"/>; a <see cref="Read"/> that fails (no answer, or
/// neither a colour nor a proximity measured since the last one) leaves the values as they were. <see cref="Open"/> waits
/// up to 200 ms; <see cref="Read"/> and <see cref="ReadGesture"/> do not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="Direction"/> runs on .NET too.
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
    private const int Gflvl = 0xAE;
    private const int GfifoU = 0xFC;           // U, D, L, R

    private const int PowerOn = 0x01;
    private const int ColourOn = 0x02;
    private const int ProximityOn = 0x04;
    private const int WaitOn = 0x08;
    private const int GesturesOn = 0x40;
    private const int ColourValid = 0x01;      // STATUS's AVALID
    private const int ProximityValid = 0x02;   // STATUS's PVALID
    private const int GestureMode = 0x01;      // GCONF4's GMODE
    private const int ClearFifo = 0x04;        // GCONF4's GFIFO_CLR
    private const int FifoSize = 32;           // datasets
    private const int LargestTotal = 1 << 28;  // a hand that stays for ever: the sums stop here, inside 32 bits

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _proximity;
    private ushort _clear, _red, _green, _blue;
    private bool _collecting;                  // a gesture's datasets have begun
    private byte _light;                       // the last dataset's four counts / 4
    private int _upDown, _leftRight;           // up - down and left - right, each x the light's change, added up
    private int _total;                        // the light x its change, added up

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
    /// on and waits for a first cycle (about 120 ms). True when an APDS-9960 answered; false when nothing answers or
    /// another chip does, and then <see cref="Read"/> says false.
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

        // PPULSE 8 pulses of 8 us; CONTROL LDRIVE 100 mA, PGAIN 4x, AGAIN 4x; CONFIG2 LED_BOOST 100 % (bit 0 always 1)
        bytes[0] = Ppulse;
        bytes[1] = 0x47;
        bytes[2] = 0x09;
        bytes[3] = 0x01;
        if (!I2c.Write(_bus, _address, bytes[..4]))
        {
            return false;
        }

        if (gestures)
        {
            // GPENTH 32 (its bit 4 must be 0), GEXTH 16, GCONF1 out at the 2nd dataset below it, GCONF2 4x / 100 mA /
            // 2.8 ms, GOFFSET_U and _D 0, GPULSE 8 of 8 us; all four photodiodes; no gesture going on, the FIFO empty
            bytes[0] = Gpenth;
            bytes[1] = 32;
            bytes[2] = 16;
            bytes[3] = 0x01;
            bytes[4] = 0x41;
            bytes[5] = 0;
            bytes[6] = 0;
            bytes[7] = 0x47;
            if (!I2c.Write(_bus, _address, bytes)
                || !I2cRegisters.Write(_bus, _address, Gconf3, 0)
                || !I2cRegisters.Write(_bus, _address, Gconf4, ClearFifo))
            {
                return false;
            }
        }

        if (!I2cRegisters.Write(_bus, _address, Enable, PowerOn | ColourOn | ProximityOn | WaitOn | (gestures ? GesturesOn : 0)))
        {
            return false;
        }

        // the first cycle: about 7 ms to wake, the proximity, the wait and the colour's 103 ms
        for (var wait = 0; wait < 40; wait++)
        {
            Timing.DelayMilliseconds(5);
            if (!I2cRegisters.Read(_bus, _address, Status, bytes[..1]))
            {
                return false;
            }

            if ((bytes[0] & (ColourValid | ProximityValid)) == (ColourValid | ProximityValid))
            {
                break;                         // (a hand already there can keep them from ending: open all the same)
            }
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest proximity and colour. True when it did; false before <see cref="Open"/>, when the chip does not
    /// answer or has measured neither since the last call, and then the values stay as they were.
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
    /// <see cref="Open"/>, without gestures, or when the chip does not answer. Call it often (every 50 ms or so) while a
    /// hand may pass: the FIFO holds 32 datasets, some 0.13 s.
    /// </summary>
    public Apds9960Gesture ReadGesture()
    {
        // whether the engine is still in comes first: once it is not, the FIFO has the whole of the gesture's rest
        Span<byte> bytes = stackalloc byte[4];
        if (!_open || !I2cRegisters.Read(_bus, _address, Gconf4, bytes[..1]))
        {
            return Apds9960Gesture.None;
        }

        var going = (bytes[0] & GestureMode) != 0;
        if (!I2cRegisters.Read(_bus, _address, Gflvl, bytes[..1]))
        {
            return Apds9960Gesture.None;
        }

        for (var waiting = Math.Min((int)bytes[0], FifoSize); waiting > 0; waiting--)
        {
            if (!I2cRegisters.Read(_bus, _address, GfifoU, bytes))
            {
                return Apds9960Gesture.None;
            }

            Add(bytes[0], bytes[1], bytes[2], bytes[3]);
        }

        if (going || !_collecting)
        {
            return Apds9960Gesture.None;
        }

        _collecting = false;
        return Direction(_upDown, _leftRight, _total);
    }

    /// <summary>One dataset into the sums, the first of a gesture as a rise from no light.</summary>
    private void Add(int up, int down, int left, int right)
    {
        if (!_collecting)
        {
            _collecting = true;
            _light = 0;
            _upDown = 0;
            _leftRight = 0;
            _total = 0;
        }

        var light = (up + down + left + right) >> 2;
        var change = light - _light;
        _light = (byte)light;
        if (_total < LargestTotal)
        {
            _upDown += (up - down) * change;
            _leftRight += (left - right) * change;
            _total += light * (change < 0 ? -change : change);
        }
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
    /// The swipe of a gesture's sums: <paramref name="upDown"/> of up - down and <paramref name="leftRight"/> of left -
    /// right, each times the light's change from one dataset to the next, against <paramref name="total"/>, the light (a
    /// quarter of the four counts) times that change without its sign. The larger of the two, if it is an eighth of
    /// <paramref name="total"/> or more: up-down above 0 is <see cref="Apds9960Gesture.Down"/> (the up photodiode saw the
    /// hand first), below 0 <see cref="Apds9960Gesture.Up"/>; left-right above 0 <see cref="Apds9960Gesture.Right"/>, below
    /// 0 <see cref="Apds9960Gesture.Left"/>. <see cref="Apds9960Gesture.None"/> otherwise.
    /// </summary>
    public static Apds9960Gesture Direction(int upDown, int leftRight, int total)
    {
        var ud = upDown < 0 ? -upDown : upDown;
        var lr = leftRight < 0 ? -leftRight : leftRight;
        var larger = Math.Max(ud, lr);
        if (larger == 0 || larger < total >> 3)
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

/// <summary>
/// A swipe <see cref="Apds9960.ReadGesture"/> saw, by the sides of the sensor's photodiodes as the datasheet draws them
/// (figure 11): turn it with the module.
/// </summary>
public enum Apds9960Gesture
{
    /// <summary>None (yet).</summary>
    None = 0,

    /// <summary>Toward the up photodiode.</summary>
    Up = 1,

    /// <summary>Toward the down photodiode.</summary>
    Down = 2,

    /// <summary>Toward the left photodiode.</summary>
    Left = 3,

    /// <summary>Toward the right photodiode.</summary>
    Right = 4,
}
