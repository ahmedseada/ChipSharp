using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Plantower PMS5003 dust sensor on a serial port: a fan, a laser and what the dust in its beam scatters, as
/// micrograms of PM1, PM2.5 and PM10 in a cubic meter of air. <see cref="Uart.Open(int, int, int, int)"/> the port at
/// the sensor's 9600 baud, make one with the port's number, <see cref="Open"/> it, then <see cref="Read"/> says true
/// each time a new measurement has come, every 0.2 to 2.3 s:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);         // GPIO 5 to the sensor's TX, GPIO 4 to its RX (only for Sleep and Wake)
/// var dust = new Pms5003(port: 1);
/// dust.Open();
/// while (true)
/// {
///     if (dust.Read()) Console.WriteLine($"PM2.5 {dust.Pm25}, PM10 {dust.Pm10} ug/m3");   // false for its first 30 s
///     Timing.DelayMilliseconds(100);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A hobby sensor, not a safety alarm: do not trust anybody's health to it. It is no smoke detector and no measure of a
/// workplace. It counts what scatters light, so fog and steam read as dust; the maker keeps it out of kitchens,
/// bathrooms and the open.
/// </para>
/// <para>
/// What it does, as Plantower's "PMS5003 series data manual" (V2.3, 2016-06-01) has it: 9600 baud, 8N1. By itself, from
/// power-up on, it sends a frame of 32 bytes (appendix I): 0x42, 0x4D, the length 28, thirteen 16-bit numbers with the high
/// byte first and the sum of the 30 bytes before it; every 200 to 800 ms while the dust changes, every 2.3 s while it does
/// not. A frame with another start, length or sum is dropped. <see cref="Read"/> takes in what has come, without waiting,
/// and keeps the newest whole frame.
/// </para>
/// <para>
/// The fan needs 30 s after a start before the numbers are steady ("Circuit Attentions", 4): until then <see cref="Read"/>
/// says false (<see cref="WarmingUp"/>), or true with <c>early: true</c>. The time counts from <see cref="Open"/> and
/// <see cref="Wake"/>. The laser and the fan last about 3 years of running (the manual's MTTF), so a sensor that is
/// asked once in ten minutes can sleep in between: <see cref="Sleep"/> and <see cref="Wake"/> send the manual's
/// commands (appendix II), which it does not answer.
/// </para>
/// <para>
/// <see cref="Pm1"/>, <see cref="Pm25"/> and <see cref="Pm10"/> are the numbers "under atmospheric environment", for
/// the air of a room; <see cref="StandardPm1"/> and its two sisters those for the maker's test particles ("CF=1", for a
/// factory), to which the manual's ±10 µg/m³ or 10 % are; <see cref="Particles"/> counts the grains in 0.1 l of air.
/// There is no calibration.
/// </para>
/// <para>
/// It runs on 5 V (its fan), and its pins are 3.3 V logic: from a 5 V board such as the Uno, its RX needs a level
/// shifter or a divider. On the Uno the one serial port is the console's too, at 9600 baud then; the sensor must be off
/// it while the board is flashed.
/// </para>
/// <para>
/// A struct of 76 bytes, no heap: nothing allocates and nothing stops the program. Every wait ends: <see cref="Open"/>
/// waits for a first frame, for 5 s unless told, so an interrupt handler cannot call it; the rest do not wait. The
/// logic is <see cref="Pms5003Core{TLine}"/>, which runs on .NET too. Left out: the passive mode, in which the sensor
/// speaks only when asked, and the pins SET and RESET (leave them open).
/// </para>
/// </remarks>
public struct Pms5003
{
    private Pms5003Core<SerialLine> _core;

    /// <summary>The sensor on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has opened at 9600 baud. Nothing is sent yet.</summary>
    public Pms5003(int port) => _core = new Pms5003Core<SerialLine>(new SerialLine(port));

    /// <summary>
    /// Wakes the sensor, in case it slept, and waits for a whole frame, for <paramref name="milliseconds"/> at most
    /// (5000 unless told). True when one came; false when none did, and then <see cref="Read"/> says false. The first
    /// reading to trust comes 30 s later.
    /// </summary>
    public bool Open(int milliseconds = 5000) => _core.Open(milliseconds);

    /// <summary>
    /// Takes in what the sensor has sent, without waiting. True when a new measurement was in it; false when none was,
    /// before <see cref="Open"/> and in the 30 s after it, and then the values stay as they were. With
    /// <paramref name="early"/> it takes those of the first 30 s too, which are often too low. Call it at least once a second: the port keeps 256 bytes.
    /// </summary>
    public bool Read(bool early = false) => _core.Read(early);

    /// <summary>Whether the fan is still getting up to speed: true from <see cref="Open"/> or <see cref="Wake"/> until a <see cref="Read"/> 30 s later, and while it sleeps.</summary>
    public readonly bool WarmingUp => _core.WarmingUp;

    /// <summary>The dust of up to 1 µm (PM1) the last <see cref="Read"/> took, in micrograms in a cubic meter.</summary>
    public readonly int Pm1 => _core.Word(3);

    /// <summary>The dust of up to 2.5 µm (PM2.5), in micrograms in a cubic meter: the fine dust that gets deep into the lungs.</summary>
    public readonly int Pm25 => _core.Word(4);

    /// <summary>The dust of up to 10 µm (PM10), in micrograms in a cubic meter.</summary>
    public readonly int Pm10 => _core.Word(5);

    /// <summary>PM1 reckoned for the maker's test particles (the manual's "CF=1").</summary>
    public readonly int StandardPm1 => _core.Word(0);

    /// <summary>PM2.5 reckoned for the maker's test particles (the manual's "CF=1").</summary>
    public readonly int StandardPm25 => _core.Word(1);

    /// <summary>PM10 reckoned for the maker's test particles (the manual's "CF=1").</summary>
    public readonly int StandardPm10 => _core.Word(2);

    /// <summary>How many grains larger than <paramref name="size"/> were in 0.1 l of air.</summary>
    public readonly int Particles(Pms5003Size size) => (uint)size < 6 ? _core.Word(6 + (int)size) : 0;

    /// <summary>Stops the fan and the laser (0.2 mA). It needs the board's TX on the sensor's RX; the sensor does not answer.</summary>
    public void Sleep() => _core.Sleep();

    /// <summary>Starts the fan and the laser again after <see cref="Sleep"/>: <see cref="Read"/> says true 30 s later.</summary>
    public void Wake() => _core.Wake();
}

/// <summary>The sizes a <see cref="Pms5003"/> counts grains above.</summary>
public enum Pms5003Size
{
    /// <summary>Larger than 0.3 µm.</summary>
    Above300Nanometers = 0,

    /// <summary>Larger than 0.5 µm.</summary>
    Above500Nanometers = 1,

    /// <summary>Larger than 1 µm.</summary>
    Above1Micrometer = 2,

    /// <summary>Larger than 2.5 µm.</summary>
    Above2500Nanometers = 3,

    /// <summary>Larger than 5 µm.</summary>
    Above5Micrometers = 4,

    /// <summary>Larger than 10 µm.</summary>
    Above10Micrometers = 5,
}

/// <summary>
/// The logic of <see cref="Pms5003"/> over any <see cref="ISerialLine"/>: its frames, their sums, and the time its fan
/// needs. <see cref="Pms5003"/> runs it over a <see cref="SerialLine"/>; a test on .NET runs it over a fake sensor. Its
/// members do what <see cref="Pms5003"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each line type as a template, with no heap and no boxing (<c>where TLine : struct</c>).
/// </remarks>
public struct Pms5003Core<TLine> where TLine : struct, ISerialLine
{
    // a frame (the manual, appendix I): 0x42 0x4D, the length of what follows (28), 13 words, the sum of the 30 bytes
    // before it
    private const int Start1 = 0x42;
    private const int Start2 = 0x4D;
    private const int Following = 28;
    private const int FrameSize = 32;

    // the commands (appendix II)
    private const int SleepSet = 0xE4;          // 0 sleeps, 1 wakes
    private const int ChangeMode = 0xE1;        // 1: it sends by itself

    private const uint FanMicroseconds = 30_000_000;

    private TLine _line;
    private Bytes32 _frame;                     // the frame that comes
    private Bytes32 _taken;                     // the last one that was whole and right
    private int _from;                          // when it was started
    private byte _at;                           // how many bytes of the frame have come
    private bool _open;
    private bool _steady;

    /// <summary>The logic over <paramref name="line"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Pms5003Core(TLine line) => _line = line;

    /// <inheritdoc cref="Pms5003.WarmingUp"/>
    public readonly bool WarmingUp => _open && !_steady;

    /// <inheritdoc cref="Pms5003.Open"/>
    public bool Open(int milliseconds = 5000)
    {
        _open = false;
        _at = 0;
        Wake();
        Send(ChangeMode, 1);
        var limit = milliseconds <= 0 ? 0u : (uint)Math.Min(milliseconds, 60_000) * 1000;
        while (true)
        {
            if (TakeIn())
            {
                _open = true;
                return true;
            }

            if ((uint)(_line.Microseconds() - _from) >= limit)
            {
                return false;
            }

            _line.Wait(1000);
        }
    }

    /// <inheritdoc cref="Pms5003.Read"/>
    public bool Read(bool early = false)
    {
        // the time first: a frame that is there already may be older than the 30 s
        var came = _open && TakeIn();
        if (!_steady && (uint)(_line.Microseconds() - _from) >= FanMicroseconds)
        {
            _steady = true;
        }

        return came && (_steady || early);
    }

    /// <summary>Number <paramref name="index"/> (0 to 12) of the last whole frame, in the manual's order.</summary>
    public readonly int Word(int index) => _taken[4 + 2 * index] << 8 | _taken[5 + 2 * index];

    /// <inheritdoc cref="Pms5003.Sleep"/>
    public void Sleep()
    {
        Send(SleepSet, 0);
        _steady = false;
    }

    /// <inheritdoc cref="Pms5003.Wake"/>
    public void Wake()
    {
        Send(SleepSet, 1);
        _from = _line.Microseconds();
        _steady = false;
    }

    /// <summary>Takes in what has come, the port's 256 bytes at most: whether a whole frame ended in it.</summary>
    private bool TakeIn()
    {
        var came = false;
        for (var count = 0; count < 256; count++)
        {
            var next = _line.ReadByte();
            if (next < 0)
            {
                break;
            }

            came |= Feed(next);
        }

        return came;
    }

    /// <summary>
    /// Takes the next byte: true when it ends a frame whose length and sum are right, then in _taken. A byte that does
    /// not fit starts the search for the next frame.
    /// </summary>
    private bool Feed(int value)
    {
        var fits = _at switch
        {
            0 => value == Start1,
            1 => value == Start2,
            2 => value == 0,
            3 => value == Following,
            _ => true,
        };
        if (!fits)
        {
            // it may itself be the first byte of a frame
            _at = 0;
            if (value != Start1)
            {
                return false;
            }
        }

        _frame[_at++] = (byte)value;
        if (_at < FrameSize)
        {
            return false;
        }

        _at = 0;
        var sum = 0;
        for (var i = 0; i < FrameSize - 2; i++)
        {
            sum += _frame[i];
        }

        if (sum != (_frame[FrameSize - 2] << 8 | _frame[FrameSize - 1]))
        {
            return false;
        }

        _taken = _frame;
        return true;
    }

    /// <summary>Sends a command: 0x42 0x4D, the command, a 16-bit value and the sum of those five bytes.</summary>
    private void Send(int command, int value)
    {
        var sum = Start1 + Start2 + command + value;
        _line.WriteByte(Start1);
        _line.WriteByte(Start2);
        _line.WriteByte((byte)command);
        _line.WriteByte(0);
        _line.WriteByte((byte)value);
        _line.WriteByte((byte)(sum >> 8));
        _line.WriteByte((byte)sum);
    }
}
