using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DHT22 (AM2302) or DHT11 temperature and humidity sensor on one pin, its data line, which it and the chip share
/// (open drain, with a pull-up: the modules have one). Make one with its pin, then each <see cref="Read"/> measures:
/// <code>
/// var air = new Dht(pin: 15);                        // a DHT22; new Dht(15, dht11: true) for a DHT11
/// if (air.Read())                                    // false: no answer, or a checksum that does not match
/// {
///     Console.WriteLine($"{air.CelsiusTenths} {air.HumidityTenths}");   // 235 450: 23.5 °C, 45.0 %
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol as Aosong's AM2302 datasheet (section 7) and DHT11 datasheet have it, and Adafruit's DHT library does
/// it. The chip pulls the line low (1.1 ms for a DHT22, 20 ms for a DHT11: at least 1 and 18 ms) and lets it go; 20 to
/// 40 us later the sensor answers low 80 us and high 80 us, then sends 40 bits, most significant first, each a low of
/// 50 us and a high of 26 to 28 us (a 0) or 70 us (a 1), and lets go after a last low of 50 us. The five bytes are the
/// humidity, the temperature and a checksum, the low byte of the four bytes' sum; <see cref="Decode"/> takes them
/// apart: a DHT22's humidity and temperature are tenths in 16 bits, the temperature's top bit its sign (01 C2 00 EB: 45.0 %,
/// 23.5 °C; 80 65: -10.1 °C); a DHT11's are a byte of whole units and a byte of tenths each, bit 7 of the temperature's
/// tenths its sign (on the newer ones, which measure below 0 °C).
/// </para>
/// <para>
/// Each bit is decided as Adafruit's driver decides it, on any chip: the loop that waits on the line counts its turns in
/// the bit's low and in its high, and a high longer than its own 50 us low is a 1 (<see cref="Bit"/>). It decides each
/// bit as it comes, keeping no counts. The turns are short enough everywhere: about 146 / 280 / 393 turns for a high of
/// 26 us, a low of 50 and a high of 70 on the Pico, 25 / 48 / 67 on the ESP32; on the Uno (3.6 / 6.9 / 9.6) and the
/// STM8S103 (3.2 / 6.1 / 8.6) the margin is about 3 turns, enough but no more. Each phase is bounded by four times the
/// turns of the sensor's 80 us answer, so a sensor that stops halfway is a failure, not a hang. Nothing turns
/// interrupts off: a timer, a serial port or the program's own event that runs inside a bit can turn it into the other
/// one, which the checksum catches (on the Uno, Timer1's interrupt every 32.8 ms lands in about one reading in seven);
/// then <see cref="Read"/> tries once more, 10 ms later. The timing is in one small method, which <c>Interrupts.Off</c>
/// and <c>Pin.PulseIn</c> take over once ChipSharp.Hardware has them.
/// </para>
/// <para>
/// A DHT22 measures once every 2 s, a DHT11 once a second: a <see cref="Read"/> sooner than that after the last says what
/// the last said and keeps its values, touching nothing (as Adafruit's does). Give the sensor a second or two after
/// power-up before the first. A failed <see cref="Read"/> leaves the values as they were.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap: several sensors at once, on a chip without a heap too. Keep it in a local or a static
/// field that is not <c>readonly</c>: <see cref="Read"/> changes it. A sensor made with <c>default</c> rather than
/// <c>new</c> has no pin, and <see cref="Read"/> says false. <see cref="Read"/> waits (about 4 to 6 ms for a DHT22, 23 to 25 ms
/// for a DHT11, twice that and 10 ms more on a retry), so an interrupt handler cannot call it. The sensors take 3.3 to 5.5 V: power the
/// module from the board's own logic voltage, so its pull-up goes there (3.3 V on every board here but the Uno and the
/// Nano).
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, the bit decision over the turns each chip counts, the bytes of both kinds
/// (the AM2302 datasheet's examples, negative temperatures, a checksum that does not match). Builds for each chip, runs
/// in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Input(int, Pull)"/>, <see cref="Pin.Read"/>,
/// <see cref="Timing"/> and <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and
/// nothing of it into one that does not. <see cref="Decode"/> and <see cref="Bit"/> run on .NET too; <see cref="Read"/>
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Dht
{
    private const int Dht22StartMicroseconds = 1_100;   // the start's low for a DHT22: at least 1 ms
    private const int Dht11StartMilliseconds = 20;      // and for a DHT11: at least 18 ms
    private const int AnswerMicroseconds = 1_000;       // how long the sensor may take to answer the start
    private const int PhaseTurns = 20_000;              // a bound on the answer's 80 us phases: a line stuck, on any chip
    private const int RetryMilliseconds = 10;           // before the second try, past the end of a broken answer

    // what Exchange says
    private const int NoAnswer = 0;
    private const int Answered = 1;
    private const int Broken = 2;

    private readonly byte _pin;            // the pin + 1, so that 0 (default) is no pin
    private readonly bool _dht11;
    private bool _tried;                   // a Read has run, so _last and _ok mean something
    private bool _ok;                      // what that Read said
    private short _celsius;                // tenths
    private short _humidity;               // tenths
    private int _last;                     // when it ran: Environment.TickCount

    /// <summary>
    /// The sensor on <paramref name="pin"/>, a DHT22 (AM2302) unless <paramref name="dht11"/>: lets the line go (an input
    /// with the pull-up), so that the sensor sees it high until <see cref="Read"/>.
    /// </summary>
    public Dht(int pin, bool dht11 = false)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _dht11 = dht11;
        Pin.Input(_pin - 1, Pull.Up);
    }

    /// <summary>The temperature the last good <see cref="Read"/> measured, in tenths of a degree Celsius: 235 is 23.5 °C.</summary>
    public readonly int CelsiusTenths => _celsius;

    /// <summary>The relative humidity the last good <see cref="Read"/> measured, in tenths of a percent: 450 is 45.0 %.</summary>
    public readonly int HumidityTenths => _humidity;

    /// <summary>The temperature, in degrees Celsius.</summary>
    public readonly double Celsius => _celsius / 10.0;

    /// <summary>The relative humidity, in percent.</summary>
    public readonly double Humidity => _humidity / 10.0;

    /// <summary>
    /// Measures once. True when the sensor answered with a checksum that matches (on the first try or the second); false
    /// when it did not answer, its answer stopped or did not match twice, or it has no pin. Sooner than 2 s (a DHT11: 1 s)
    /// after the last, says what the last said, with the values as they were.
    /// </summary>
    public bool Read()
    {
        if (_pin == 0)
        {
            return false;
        }

        var now = Environment.TickCount;
        if (_tried && now - _last < (_dht11 ? 1_000 : 2_000))
        {
            return _ok;
        }

        _tried = true;
        _last = now;
        _ok = false;
        Span<byte> five = stackalloc byte[5];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                Timing.DelayMilliseconds(RetryMilliseconds);
            }

            var answer = Exchange(_pin - 1, _dht11, five);
            if (answer == NoAnswer)
            {
                return false;
            }

            if (answer == Answered && Decode(five, _dht11, out var celsius, out var humidity))
            {
                _celsius = (short)celsius;
                _humidity = (short)humidity;
                _ok = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// One bit of the sensor's answer from the turns a loop counted in its low and in its high: 1 when the high was
    /// longer (70 us against 50), 0 when not (26 to 28 us against 50), as Adafruit's driver decides it.
    /// </summary>
    public static int Bit(int lowTurns, int highTurns) => highTurns > lowTurns ? 1 : 0;

    /// <summary>
    /// The temperature and humidity in tenths of the five bytes a sensor sends, a DHT22's or (with
    /// <paramref name="dht11"/>) a DHT11's; true when the fifth is the low byte of the four's sum. A DHT22's are 16 bits
    /// each, the humidity then the temperature, whose top bit is its sign: 01 C2 00 EB AE is 45.0 % and 23.5 °C. A DHT11's
    /// are a byte of whole units then a byte of tenths each, bit 7 of the temperature's tenths its sign. False, with 0s,
    /// for fewer than five bytes.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> five, bool dht11, out int celsiusTenths, out int humidityTenths)
    {
        if (five.Length < 5)
        {
            celsiusTenths = 0;
            humidityTenths = 0;
            return false;
        }

        int celsius;
        bool negative;
        if (dht11)
        {
            humidityTenths = five[0] * 10 + five[1];
            celsius = five[2] * 10 + (five[3] & 0x0F);
            negative = (five[3] & 0x80) != 0;
        }
        else
        {
            humidityTenths = five[0] << 8 | five[1];
            celsius = (five[2] & 0x7F) << 8 | five[3];
            negative = (five[2] & 0x80) != 0;
        }

        celsiusTenths = negative ? -celsius : celsius;
        return (byte)(five[0] + five[1] + five[2] + five[3]) == five[4];
    }

    /// <summary>
    /// The timing: the start, then the sensor's answer into <paramref name="five"/>. <see cref="NoAnswer"/> when the
    /// line did not go low within about 1 ms of the start's end; <see cref="Broken"/> when a phase outlasted its bound.
    /// </summary>
    private static int Exchange(int pin, bool dht11, Span<byte> five)
    {
        // the start: low (Pin.Output drives it low), then let go, for the pull-up to take it high
        Pin.Output(pin);
        if (dht11)
        {
            Timing.DelayMilliseconds(Dht11StartMilliseconds);
        }
        else
        {
            Timing.DelayMicroseconds(Dht22StartMicroseconds);
        }

        Pin.Input(pin, Pull.Up);

        // the sensor takes the line low 20 to 40 us later; the clock only every 16th turn (16-18 us a read on the
        // CH32V003 and the STM8S103), and a chip's Stopwatch counts microseconds
        var start = Stopwatch.GetTimestamp();
        var turns = 0;
        while (Pin.Read(pin))
        {
            if ((++turns & 15) == 0 && Stopwatch.GetTimestamp() - start > AnswerMicroseconds)
            {
                return NoAnswer;
            }
        }

        // its answer, low 80 us and high 80 us: the high's turns, times four, bound every phase after it
        if (Turns(pin, false, PhaseTurns) >= PhaseTurns)
        {
            return Broken;
        }

        var answer = Turns(pin, true, PhaseTurns);
        if (answer >= PhaseTurns)
        {
            return Broken;
        }

        var bound = answer * 4 + 16;
        var value = 0;
        for (var bit = 0; bit < 40; bit++)
        {
            var low = Turns(pin, false, bound);
            var high = Turns(pin, true, bound);
            if (low >= bound || high >= bound)
            {
                return Broken;
            }

            value = value << 1 | Bit(low, high);
            if ((bit & 7) == 7)
            {
                five[bit >> 3] = (byte)value;
            }
        }

        return Answered;
    }

    /// <summary>The turns of a loop that reads <paramref name="pin"/> while it is at <paramref name="level"/>: <paramref name="bound"/> at most.</summary>
    private static int Turns(int pin, bool level, int bound)
    {
        var turns = 0;
        while (turns < bound && Pin.Read(pin) == level)
        {
            turns++;
        }

        return turns;
    }
}
