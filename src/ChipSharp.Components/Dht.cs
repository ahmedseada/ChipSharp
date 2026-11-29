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
/// apart: a DHT22's humidity and temperature are tenths in 16 bits, the temperature's top bit its sign (01 C2 00 EB:
/// 45.0 %, 23.5 °C; 80 65: -10.1 °C); a DHT11's are a byte of whole units and a byte of tenths each, bit 7 of the
/// temperature's tenths its sign (on the newer ones, which measure below 0 °C).
/// </para>
/// <para>
/// The answer is timed with interrupts off (<see cref="Interrupts.Off"/>, as Adafruit's driver does) and
/// <see cref="Pin.PulseIn"/>, the runtime's loop over the pin and the chip's timer, right to about a microsecond on
/// every chip: <c>PulseIn</c> low times the sensor's 80 us low (and waits out the line's rise after the release, and
/// the sensor's 20 to 40 us before it), then <c>PulseIn</c> high each bit's high, the 50 us low before it waited out; a
/// high longer than that 50 us low is a 1 (<see cref="Bit"/>), and each bit is decided as it comes, keeping no widths.
/// Each wait is bounded (300 us for the answer, 250 us a bit), so a sensor that stops halfway is a failure, not a hang.
/// With interrupts off no handler can stretch a bit; the price is the answer's 4 to 5 ms with none: a serial port loses
/// the bytes past its hardware FIFO meanwhile (at 115200 baud one comes every 87 us), and the timer event comes late.
/// The checksum still catches a bit the line itself spoiled, and then <see cref="Read"/> tries once more, 10 ms later.
/// Every chip here times pulses but the PFS154, for which <c>chipsharp check</c> refuses <see cref="Pin.PulseIn"/>.
/// </para>
/// <para>
/// A DHT22 measures once every 2 s, a DHT11 once a second: a <see cref="Read"/> sooner than that after the last says
/// what the last said and keeps its values, touching nothing (as Adafruit's does). Give the sensor a second or two
/// after power-up before the first. A failed <see cref="Read"/> leaves the values as they were.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap: several sensors at once, on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Read"/> changes it. A sensor made with <c>default</c> rather
/// than <c>new</c> has no pin, and <see cref="Read"/> says false. <see cref="Read"/> waits (about 4 to 6 ms for a
/// DHT22, 23 to 25 ms for a DHT11, twice that and 10 ms more on a retry), so an interrupt handler cannot call it. The
/// sensors take 3.3 to 5.5 V: power the module from the board's own logic voltage, so its pull-up goes there (3.3 V on
/// every board here but the Uno and the Nano).
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, the bit decision over the widths of a sensor's bits, the bytes of both
/// kinds (the AM2302 datasheet's examples, negative temperatures, a checksum that does not match); and a PC test that
/// checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c> do for the Uno and the CH32V003 (no
/// heap, no floating point). Builds for each chip, runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Low"/>, <see cref="Pin.Release"/>, <see cref="Pin.PulseIn"/>, <see cref="Interrupts"/>
/// and <see cref="Timing"/>: ChipSharp compiles what a program calls of it with the program, and
/// nothing of it into one that does not. <see cref="Decode"/> and <see cref="Bit"/> run on .NET too; <see cref="Read"/>
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Dht
{
    private const int Dht22StartMicroseconds = 1_100;   // the start's low for a DHT22: at least 1 ms
    private const int Dht11StartMilliseconds = 20;      // and for a DHT11: at least 18 ms
    private const int AnswerMicroseconds = 300;         // the line's rise, the sensor's 20-40 us, and its 80 us low
    private const int BitMicroseconds = 250;            // a bit's 50 us low and 70 us high (the first: and 80 us more)
    private const int OneMicroseconds = 50;             // a high longer than the bit's 50 us low is a 1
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
    /// The sensor on <paramref name="pin"/>, a DHT22 (AM2302) unless <paramref name="dht11"/>: lets the line go (an
    /// input with the pull-up), so that the sensor sees it high until <see cref="Read"/>.
    /// </summary>
    public Dht(int pin, bool dht11 = false)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _dht11 = dht11;
        Pin.Release(_pin - 1);
    }

    /// <summary>
    /// The temperature the last good <see cref="Read"/> measured, in tenths of a degree Celsius: 235 is 23.5 °C.
    /// </summary>
    public readonly int CelsiusTenths => _celsius;

    /// <summary>
    /// The relative humidity the last good <see cref="Read"/> measured, in tenths of a percent: 450 is 45.0 %.
    /// </summary>
    public readonly int HumidityTenths => _humidity;

    /// <summary>The temperature, in degrees Celsius.</summary>
    public readonly double Celsius => _celsius / 10.0;

    /// <summary>The relative humidity, in percent.</summary>
    public readonly double Humidity => _humidity / 10.0;

    /// <summary>
    /// Measures once. True when the sensor answered with a checksum that matches (on the first try or the second);
    /// false when it did not answer, its answer stopped or did not match twice, or it has no pin. Sooner than 2 s (a
    /// DHT11: 1 s) after the last, says what the last said, with the values as they were.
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
    /// One bit of the sensor's answer from its high, in microseconds: 1 when it was longer than the 50 us low before it
    /// (70 us), 0 when not (26 to 28 us), as Adafruit's driver decides it.
    /// </summary>
    public static int Bit(int highMicroseconds) => highMicroseconds > OneMicroseconds ? 1 : 0;

    /// <summary>
    /// The temperature and humidity in tenths of the five bytes a sensor sends, a DHT22's or (with
    /// <paramref name="dht11"/>) a DHT11's; true when the fifth is the low byte of the four's sum. A DHT22's are 16
    /// bits each, the humidity then the temperature, whose top bit is its sign: 01 C2 00 EB AE is 45.0 % and 23.5 °C. A
    /// DHT11's are a byte of whole units then a byte of tenths each, bit 7 of the temperature's tenths its sign. False,
    /// with 0s, for fewer than five bytes.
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
    /// The timing: the start, then the sensor's answer into <paramref name="five"/>, with interrupts off.
    /// <see cref="NoAnswer"/> when the sensor did not answer the start; <see cref="Broken"/> when a bit did not come.
    /// </summary>
    private static int Exchange(int pin, bool dht11, Span<byte> five)
    {
        // the start: low, then let go, for the pull-up to take the line high
        Pin.Low(pin);
        if (dht11)
        {
            Timing.DelayMilliseconds(Dht11StartMilliseconds);
        }
        else
        {
            Timing.DelayMicroseconds(Dht22StartMicroseconds);
        }

        var state = Interrupts.Off();
        Pin.Release(pin);
        var answer = Answer(pin, five);
        Interrupts.Restore(state);
        return answer;
    }

    /// <summary>The answer: the sensor's 80 us low, then 40 bits, each decided by its high.</summary>
    private static int Answer(int pin, Span<byte> five)
    {
        // a low pulse: one still going on (the line not yet risen after the release) is waited out first
        if (Pin.PulseIn(pin, false, AnswerMicroseconds) == 0)
        {
            return NoAnswer;
        }

        // each high, the one going on (the answer's 80 us high) waited out first
        var value = 0;
        for (var bit = 0; bit < 40; bit++)
        {
            var high = Pin.PulseIn(pin, true, BitMicroseconds);
            if (high == 0)
            {
                return Broken;
            }

            value = value << 1 | Bit(high);
            if ((bit & 7) == 7)
            {
                five[bit >> 3] = (byte)value;
            }
        }

        return Answered;
    }
}
