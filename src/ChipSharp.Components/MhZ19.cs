using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Winsen MH-Z19 CO2 sensor (the MH-Z19B and MH-Z19C) on a serial port. <see cref="Uart.Open(int, int, int, int)"/>
/// the port at the sensor's 9600 baud, make one with the port's number, <see cref="Open"/> it, then ask it as often as
/// you like:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);         // GPIO 4 to the sensor's RX, GPIO 5 to its TX
/// var air = new MhZ19(port: 1);
/// air.Open();
/// while (true)
/// {
///     if (air.Read()) Console.WriteLine($"{air.Ppm} ppm");        // false for its first 3 minutes
///     Timing.DelayMilliseconds(5000);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A hobby sensor, not a safety alarm: do not trust anybody's life to it, or to this driver. It measures the CO2 of a
/// room (to ±50 ppm and 5 %), as a sign of how stale its air is. It does not see carbon monoxide, smoke or a lack of
/// oxygen.
/// </para>
/// <para>
/// What it does, as Winsen's "MH-Z19B User's Manual" (Version 1.2) and "MH-Z Series CO2 Sensor Communication Protocol"
/// (Version 1.0) have it: 9600 baud, 8N1; a request is 0xFF, 0x01, a command, five bytes of values and a checksum, the
/// answer 0xFF, the command, seven bytes of which the last is the checksum, both nine bytes. The checksum makes the
/// eight bytes from the second on add up to 0. <see cref="Read"/> asks with 0x86 and takes the CO2 from the answer's
/// third and fourth byte, high byte first: the manual's example, FF 86 02 20 00 00 00 00 58, is 544 ppm. An answer with
/// another start, command or checksum is dropped. The manuals give no time for the answer: the driver waits 0.5 s at
/// most (the nine bytes alone take 9 ms).
/// </para>
/// <para>
/// The sensor preheats for 3 minutes after its power comes on and gives numbers that are not the air's meanwhile: until
/// then <see cref="Read"/> says false (<see cref="WarmingUp"/>), or true with <c>early: true</c>. The time counts from
/// <see cref="Open"/>, as the sensor does not say how long it has been on. The reading follows a change of the air in
/// some 2 minutes.
/// </para>
/// <para>
/// Self-calibration: the sensor comes with it on, and this driver leaves it so. Every 24 hours it judges its zero by
/// itself, for a room that has had the 400 ppm of fresh air in that time. So air the room out every day; in a place
/// that never gets fresh air (a greenhouse, a barn, a bedroom that stays shut) turn it off with
/// <see cref="SelfCalibration"/>, at each start of the program, or its readings drift low. <see cref="CalibrateZero"/>
/// sets the zero at once: it changes the sensor for good, and done in a room it spoils every reading after it. Nothing
/// calls it but the program, and it refuses until the sensor has run for the 20 minutes the manual asks for.
/// </para>
/// <para>
/// It runs on 4.5 to 5.5 V, 150 mA at its peaks, and its pins are 3.3 V logic that takes 5 V. On the Uno the one serial
/// port is the console's too, at 9600 baud then: what the program prints goes to the sensor as well, which does not
/// mind. The sensor must be off it while the board is flashed.
/// </para>
/// <para>
/// A struct of 20 bytes, no heap: nothing allocates and nothing stops the program. Every wait ends, and is with the
/// program, so an interrupt handler cannot call <see cref="Open"/> or <see cref="Read"/>. The logic is
/// <see cref="MhZ19Core{TLine}"/>, which runs on .NET too. Left out: the span calibration (it needs a bottle of 2000
/// ppm gas), changing the range, the temperature some libraries read (no manual has it), and the sensor's PWM and
/// analog outputs.
/// </para>
/// </remarks>
public struct MhZ19
{
    private MhZ19Core<SerialLine> _core;

    /// <summary>The sensor on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has opened at 9600 baud. Nothing is sent yet.</summary>
    public MhZ19(int port) => _core = new MhZ19Core<SerialLine>(new SerialLine(port));

    /// <summary>
    /// Asks the sensor for a reading, three times at most, to see that it is there. True when it answered with a right
    /// checksum; false when it did not in 1.5 s, and then <see cref="Read"/> says false. The first reading to trust
    /// comes 3 minutes later.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>
    /// Asks the sensor for its reading, in some 40 ms (0.5 s at most). True when it gave one; false when it does not
    /// answer, the answer is not whole, before <see cref="Open"/> and in the 3 minutes after it, and then
    /// <see cref="Ppm"/> stays as it was. With <paramref name="early"/> it takes those of the first 3 minutes too,
    /// which may be far off.
    /// </summary>
    public bool Read(bool early = false) => _core.Read(early);

    /// <summary>The CO2 the last <see cref="Read"/> took, in parts per million; 0 before one.</summary>
    public readonly int Ppm => _core.Ppm;

    /// <summary>Whether the sensor is still preheating: true from <see cref="Open"/> until a <see cref="Read"/> 3 minutes later.</summary>
    public readonly bool WarmingUp => _core.WarmingUp;

    /// <summary>
    /// Turns the sensor's own calibration on or off (<paramref name="on"/>). True when it was sent, which the sensor
    /// does not answer; false before <see cref="Open"/>. Turn it off where no fresh air comes every day.
    /// </summary>
    public bool SelfCalibration(bool on) => _core.SelfCalibration(on);

    /// <summary>
    /// Changes the sensor's zero, for good, so that what it measures now is 400 ppm. Only in the open air, or in clean
    /// air of 400 ppm, in which it has been for 20 minutes: the manual forbids it anywhere else, and a wrong zero makes
    /// every later reading wrong. True when it was sent, which the sensor does not answer; false, and nothing sent,
    /// before the sensor has run for 20 minutes since <see cref="Open"/>, with a <see cref="Read"/> at least once an
    /// hour.
    /// </summary>
    public bool CalibrateZero() => _core.CalibrateZero();
}

/// <summary>
/// The logic of <see cref="MhZ19"/> over any <see cref="ISerialLine"/>: its requests and answers, their checksums, and
/// the times the sensor needs. <see cref="MhZ19"/> runs it over a <see cref="SerialLine"/>; a test on .NET runs it over
/// a fake sensor. Its members do what <see cref="MhZ19"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each line type as a template, with no heap and no boxing (<c>where TLine : struct</c>).
/// </remarks>
public struct MhZ19Core<TLine> where TLine : struct, ISerialLine
{
    // a request and an answer (the manual, section 7)
    private const int Start = 0xFF;
    private const int Sensor = 0x01;
    private const int FrameSize = 9;

    // the commands
    private const int ReadCo2 = 0x86;
    private const int Zero = 0x87;
    private const int SelfCalibrationSet = 0x79;    // 0xA0 on, 0 off
    private const int SelfCalibrationOn = 0xA0;

    private const uint AnswerMicroseconds = 500_000;
    private const int PreheatSeconds = 180;     // the manual's section 6
    private const int ZeroSeconds = 1200;       // 20 minutes in the air it is to take for 400 ppm (sections 7 and 9.7)

    private TLine _line;
    private int _from;                          // up to when _seconds has counted
    private ushort _seconds;                    // since Open, as far as the program has called; it stays at its most
    private ushort _ppm;
    private ushort _coming;                     // the answer's CO2, as its bytes come
    private byte _at;                           // how many bytes of the answer have come
    private byte _sum;                          // of its bytes from the second on
    private bool _open;

    /// <summary>The logic over <paramref name="line"/>: nothing is sent until <see cref="Open"/>.</summary>
    public MhZ19Core(TLine line) => _line = line;

    /// <inheritdoc cref="MhZ19.Ppm"/>
    public readonly int Ppm => _ppm;

    /// <inheritdoc cref="MhZ19.WarmingUp"/>
    public readonly bool WarmingUp => _open && _seconds < PreheatSeconds;

    /// <inheritdoc cref="MhZ19.Open"/>
    public bool Open()
    {
        _open = false;
        _seconds = 0;
        _from = _line.Microseconds();
        for (var attempt = 0; attempt < 3 && !_open; attempt++)
        {
            _open = Ask();
        }

        return _open;
    }

    /// <inheritdoc cref="MhZ19.Read"/>
    public bool Read(bool early = false)
    {
        if (!_open)
        {
            return false;
        }

        Count();
        if (!Ask() || (_seconds < PreheatSeconds && !early))
        {
            return false;
        }

        _ppm = _coming;
        return true;
    }

    /// <inheritdoc cref="MhZ19.SelfCalibration"/>
    public bool SelfCalibration(bool on)
    {
        if (_open)
        {
            Send(SelfCalibrationSet, on ? SelfCalibrationOn : 0);
        }

        return _open;
    }

    /// <inheritdoc cref="MhZ19.CalibrateZero"/>
    public bool CalibrateZero()
    {
        Count();
        if (!_open || _seconds < ZeroSeconds)
        {
            return false;
        }

        Send(Zero, 0);
        return true;
    }

    /// <summary>Adds the whole seconds since the last call to _seconds.</summary>
    private void Count()
    {
        var passed = (uint)(_line.Microseconds() - _from) / 1_000_000;
        _from += (int)(passed * 1_000_000);
        _seconds = (ushort)Math.Min(_seconds + (int)passed, 65_535);
    }

    /// <summary>Asks for the CO2 and waits for the answer: true with it in _coming.</summary>
    private bool Ask()
    {
        // what came before is no answer to this
        for (var count = 0; count < 256 && _line.ReadByte() >= 0; count++)
        {
        }

        _at = 0;
        Send(ReadCo2, 0);
        var from = _line.Microseconds();
        while (true)
        {
            var next = _line.ReadByte();
            if (next >= 0 && Feed(next))
            {
                return true;
            }

            if ((uint)(_line.Microseconds() - from) >= AnswerMicroseconds)
            {
                return false;
            }
        }
    }

    /// <summary>Takes the answer's next byte: true when it ends one whose checksum is right. A byte that does not fit starts the search again.</summary>
    private bool Feed(int value)
    {
        if ((_at == 0 && value != Start) || (_at == 1 && value != ReadCo2))
        {
            _at = (byte)(value == Start ? 1 : 0);
            return false;
        }

        // the sum starts with the second byte
        _sum = (byte)(_at < 2 ? _at * value : _sum + value);
        if (_at is 2 or 3)
        {
            _coming = (ushort)(_coming << 8 | value);
        }

        _at++;
        if (_at < FrameSize)
        {
            return false;
        }

        _at = 0;
        return _sum == 0;                       // the checksum makes the bytes from the second on add up to 0
    }

    /// <summary>Sends a request: 0xFF, the sensor's number, the command, one value, four zeros and the checksum.</summary>
    private void Send(int command, int value)
    {
        _line.WriteByte(Start);
        _line.WriteByte(Sensor);
        _line.WriteByte((byte)command);
        _line.WriteByte((byte)value);
        for (var i = 0; i < 4; i++)
        {
            _line.WriteByte(0);
        }

        _line.WriteByte((byte)-(Sensor + command + value));
    }
}
