using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A MAX6675 on an SPI bus: a type K thermocouple's temperature, 0 to 1023.75 °C in steps of 0.25 °C, with the chip's
/// own temperature already added (cold-junction compensation). <see cref="Spi.Open"/> the bus, make one, then each
/// <see cref="Read"/> takes the last measurement:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var oven = new Max6675(bus: 0, cs: 17);            // CS high: it starts to measure
/// if (oven.Read())                                   // the first waits for the first measurement, up to 0.22 s
/// {
///     Console.WriteLine(oven.CelsiusQuarters / 4);   // whole degrees; CelsiusHundredths: 2575 is 25.75 °C
/// }
/// else if (oven.IsOpen)
/// {
///     Console.WriteLine("no thermocouple");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Maxim's datasheet has it (MAX6675, 19-2235, Rev 1, 3/02, "Serial Interface", figure 2;
/// https://cdn-shop.adafruit.com/datasheets/MAX6675.pdf): CS low, 16 bits out of the chip, the most significant first,
/// CS high. Bit 15 is a dummy sign bit, always 0; bits 14 to 3 are the temperature in quarters of a degree; bit 2 is 1
/// while the thermocouple is open; bit 1 is always 0; bit 0 is not driven. The chip takes no commands, so the bus's TX
/// is not wired to it. SPI mode 0, at most 4.3 MHz.
/// </para>
/// <para>
/// A measurement takes 0.17 s, at most 0.22 s (Electrical Characteristics), and starts when CS goes high; CS going low
/// stops the one under way. A program that read it faster than that would stop every measurement before its end and
/// read the same temperature for ever. So a <see cref="Read"/> sooner than 0.22 s after the last touches nothing, says
/// what the last said and keeps its values; the first one waits for what is left of the 0.22 s since the part was made.
/// </para>
/// <para>
/// The chip sees an open thermocouple only with its T- pin tied to ground ("Open Thermocouple"); the usual modules tie
/// it. It measures no temperature below 0 °C: for those, or for the other kinds of thermocouple, take a
/// <see cref="Max31855"/>. The two bits that are always 0 tell a missing chip from a measurement when the RX line reads
/// high; one whose RX line reads low all the time (some chips pull it down) cannot be told from 0 °C.
/// </para>
/// <para>
/// It takes 3.0 to 5.5 V: power it from the board's own logic voltage, 3.3 V or 5 V.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap: several converters at once, on a chip without a heap too, one chip select each.
/// Keep it in a local or a static field that is not <c>readonly</c>: <see cref="Read"/> changes it. One made with
/// <c>default</c> has no chip select, and <see cref="Read"/> says false. Nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's bits and conversion time. Not yet tried on a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Read"/>, <see cref="Pin"/>, <see cref="Timing.DelayMilliseconds"/> and
/// <see cref="Environment.TickCount"/>: ChipSharp compiles what a program calls of it with the program, and nothing of
/// it into one that does not. <see cref="Decode"/> runs on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Max6675
{
    /// <summary>
    /// The milliseconds between two measurements: the datasheet's 0.22 s at most, and one for the count's rounding.
    /// </summary>
    public const int ConversionMilliseconds = 221;

    private const int DummySign = 0x8000;      // bit 15, always 0
    private const int DeviceId = 0x0002;       // bit 1, always 0
    private const int OpenInput = 0x0004;      // bit 2: 1 while the thermocouple is open

    private readonly byte _bus;
    private readonly byte _select;             // the CS pin + 1; 0 (made with default): no converter
    private bool _tried;                       // a Read has run, so _ok means something
    private bool _ok;                          // what that Read said
    private bool _open;                        // the chip said that its thermocouple is open
    private short _quarters;
    private int _last;                         // when CS last went high: Environment.TickCount

    /// <summary>
    /// The converter on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/>: makes that pin an output, high, which starts the first measurement.
    /// </summary>
    public Max6675(int bus, int cs)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        Pin.Write(_select - 1, true);
        Pin.Output(_select - 1);
        _last = Environment.TickCount;
    }

    /// <summary>The temperature the last good <see cref="Read"/> read, in quarters of a degree Celsius: 103 is 25.75 °C.</summary>
    public readonly int CelsiusQuarters => _quarters;

    /// <summary>The temperature in hundredths of a degree Celsius: 2575 is 25.75 °C.</summary>
    public readonly int CelsiusHundredths => _quarters * 25;

    /// <summary>The temperature in degrees Celsius.</summary>
    public readonly double Celsius => _quarters / 4.0;

    /// <summary>
    /// True when the last <see cref="Read"/> found the chip and no thermocouple on it, or a broken one; false when it
    /// read a temperature, or found no chip.
    /// </summary>
    public readonly bool IsOpen => _open;

    /// <summary>
    /// Reads the last measurement and starts the next. True with a temperature; false, with the values as they were,
    /// when the thermocouple is open (<see cref="IsOpen"/>), no chip answers, or the part was made with <c>default</c>.
    /// Sooner than <see cref="ConversionMilliseconds"/> after the last, says what the last said; the first waits for
    /// what is left of that time since the part was made.
    /// </summary>
    public bool Read()
    {
        if (_select == 0)
        {
            return false;
        }

        var since = Environment.TickCount - _last;
        if ((uint)since < ConversionMilliseconds)
        {
            if (_tried)
            {
                return _ok;
            }

            Timing.DelayMilliseconds(ConversionMilliseconds - since);
        }

        Span<byte> answer = stackalloc byte[2];
        Pin.Write(_select - 1, false);
        Spi.Read(_bus, answer);
        Pin.Write(_select - 1, true);
        _last = Environment.TickCount;
        _tried = true;
        _ok = Decode(answer, out var quarters, out _open);
        if (_ok)
        {
            _quarters = (short)quarters;
        }

        return _ok;
    }

    /// <summary>
    /// Takes the chip's two bytes apart. True with the temperature in <paramref name="quarters"/> of a degree (0 to
    /// 4095); false, with 0, when <paramref name="open"/> (bit 2), or when the bits that are always 0 (15 and 1) are not:
    /// no MAX6675 sent it. Bit 0 does not matter.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> answer, out int quarters, out bool open)
    {
        var word = answer[0] << 8 | answer[1];
        var there = (word & (DummySign | DeviceId)) == 0;
        open = there && (word & OpenInput) != 0;
        quarters = there && !open ? word >> 3 : 0;
        return there && !open;
    }
}
