using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A MAX31855 on an SPI bus: a thermocouple's temperature, below 0 °C too, in steps of 0.25 °C, the chip's own
/// temperature (the cold junction, already added to the first), and what is wrong with the thermocouple when something
/// is: open, or shorted to ground or to the supply. <see cref="Spi.Open"/> the bus, make one, then <see cref="Read"/>:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var kiln = new Max31855(bus: 0, cs: 17);
/// if (kiln.Read())
/// {
///     Console.WriteLine(kiln.CelsiusHundredths);              // -2575 is -25.75 °C
///     Console.WriteLine(kiln.ColdJunctionHundredths);         // the chip itself: 2506 is 25.0625 °C
/// }
/// else
/// {
///     Console.WriteLine(kiln.Faults);                         // Open, ShortToGround, ShortToSupply; None: no chip
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it talks to it, as Maxim's datasheet has it (MAX31855, 19-5793, Rev 2, 2/12, "Serial Interface", tables 2 to 5;
/// https://cdn-shop.adafruit.com/datasheets/MAX31855.pdf): CS low, 32 bits out of the chip, the most significant first,
/// CS high. Bits 31 to 18 are the thermocouple's temperature, signed, in quarters of a degree; bit 17 is always 0; bit
/// 16 is 1 for any fault; bits 15 to 4 are the chip's own temperature, signed, in sixteenths of a degree; bit 3 is
/// always 0; bits 2, 1 and 0 are the faults: shorted to VCC, shorted to GND, open. The chip takes no commands, so the
/// bus's TX is not wired to it. SPI mode 0, at most 5 MHz.
/// </para>
/// <para>
/// It measures by itself, all the time, every 70 to 100 ms, and hands a result over only while CS is high, so
/// <see cref="Read"/> never waits, and reading faster than that reads the same measurement again. The first one after
/// power-up needs 200 ms (Electrical Characteristics, tCONV_PU).
/// </para>
/// <para>
/// The chip is made for one kind of thermocouple, by the letter in its name (table 1): MAX31855K, J, N, T, S, R or E;
/// this driver reads them all alike, and the range is the kind's (a K: -200 to 1350 °C). The chip takes the
/// thermocouple's voltage as a straight line of its temperature, which no thermocouple is ("Temperature Conversion"):
/// far from room temperature the reading is some degrees off, and correcting it is the program's (NIST's tables).
/// </para>
/// <para>
/// 32 bits that are all 0 are taken as no chip, as a bus with nothing on it reads on many boards; so a probe at 0 °C
/// sharp on a chip at 0 °C sharp reads false too. It is a 3.3 V part (VCC 3.0 to 3.6 V): on a 5 V board such as the Uno
/// it needs a module with a regulator and level shifters.
/// </para>
/// <para>
/// A struct of 8 bytes and no heap: several converters at once, on a chip without a heap too, one chip select each.
/// Keep it in a local or a static field that is not <c>readonly</c>: <see cref="Read"/> changes it. One made with
/// <c>default</c> has no chip select, and <see cref="Read"/> says false. Nothing waits, nothing stops the program.
/// </para>
/// <para>
/// How it is proven, for now: built for the Uno, the Pico, the ESP32-S3 and the nRF52840, and run in the Uno's and the
/// Pico's simulators against a model of the datasheet's bits, faults and temperatures below 0 °C among them. Not yet
/// tried on a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Read"/> and <see cref="Pin"/>: ChipSharp compiles what a program calls of it with the
/// program, and nothing of it into one that does not. <see cref="Decode"/> runs on .NET too; the rest reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Max31855
{
    private const int AlwaysZero = 0x0002_0008;    // bits 17 and 3
    private const int AnyFault = 0x0001_0000;      // bit 16
    private const int FaultBits = 0x0000_0007;     // bits 2 to 0, in Max31855Faults' order

    private readonly byte _bus;
    private readonly byte _select;             // the CS pin + 1; 0 (made with default): no converter
    private Max31855Faults _faults;
    private short _quarters;                   // the thermocouple
    private short _sixteenths;                 // the chip

    /// <summary>
    /// The converter on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/>: makes that pin an output, high.
    /// </summary>
    public Max31855(int bus, int cs)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        Pin.Write(_select - 1, true);
        Pin.Output(_select - 1);
    }

    /// <summary>
    /// The thermocouple's temperature the last good <see cref="Read"/> read, in quarters of a degree Celsius: 403 is
    /// 100.75 °C, -1 is -0.25 °C.
    /// </summary>
    public readonly int CelsiusQuarters => _quarters;

    /// <summary>The thermocouple's temperature in hundredths of a degree Celsius: 10075 is 100.75 °C.</summary>
    public readonly int CelsiusHundredths => _quarters * 25;

    /// <summary>The thermocouple's temperature in degrees Celsius.</summary>
    public readonly double Celsius => _quarters / 4.0;

    /// <summary>
    /// The chip's own temperature, the thermocouple's cold junction, in sixteenths of a degree Celsius: 401 is 25.0625
    /// °C. The last <see cref="Read"/> that found the chip read it, a fault or not.
    /// </summary>
    public readonly int ColdJunctionSixteenths => _sixteenths;

    /// <summary>The chip's own temperature in hundredths of a degree Celsius, cut off toward 0: 2506 is 25.0625 °C.</summary>
    public readonly int ColdJunctionHundredths => _sixteenths * 25 / 4;

    /// <summary>The chip's own temperature in degrees Celsius.</summary>
    public readonly double ColdJunctionCelsius => _sixteenths / 16.0;

    /// <summary>
    /// What the chip said is wrong with the thermocouple at the last <see cref="Read"/>;
    /// <see cref="Max31855Faults.None"/> after a good one, and when no chip answered.
    /// </summary>
    public readonly Max31855Faults Faults => _faults;

    /// <summary>
    /// Reads the last measurement. True with a temperature; false, with the thermocouple's temperature as it was, on a
    /// fault (<see cref="Faults"/> says which), when no chip answers (<see cref="Faults"/> is none), or for a part made
    /// with <c>default</c>.
    /// </summary>
    public bool Read()
    {
        _faults = Max31855Faults.None;
        if (_select == 0)
        {
            return false;
        }

        Span<byte> answer = stackalloc byte[4];
        Pin.Write(_select - 1, false);
        Spi.Read(_bus, answer);
        Pin.Write(_select - 1, true);
        if (!Decode(answer, out var quarters, out var sixteenths, out _faults))
        {
            return false;
        }

        _sixteenths = (short)sixteenths;
        if (_faults != Max31855Faults.None)
        {
            return false;
        }

        _quarters = (short)quarters;
        return true;
    }

    /// <summary>
    /// Takes the chip's four bytes apart: the thermocouple's temperature in <paramref name="quarters"/> of a degree
    /// (which means nothing with a fault), the chip's own in <paramref name="sixteenths"/>, and the
    /// <paramref name="faults"/>. False, with zeros and no fault, when no MAX31855 sent them: all 0, a bit set that is
    /// always 0 (17 and 3), or the fault bit (16) and the three faults that do not agree.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> answer, out int quarters, out int sixteenths, out Max31855Faults faults)
    {
        var word = answer[0] << 24 | answer[1] << 16 | answer[2] << 8 | answer[3];
        if (word == 0 || (word & AlwaysZero) != 0 || (word & AnyFault) != 0 != ((word & FaultBits) != 0))
        {
            quarters = 0;
            sixteenths = 0;
            faults = Max31855Faults.None;
            return false;
        }

        quarters = word >> 18;                 // the sign comes along
        sixteenths = (short)word >> 4;
        faults = (Max31855Faults)(word & FaultBits);
        return true;
    }
}

/// <summary>
/// What a <see cref="Max31855"/> finds wrong with its thermocouple, the bits D2 to D0 of its answer (MAX31855 datasheet,
/// 19-5793, Rev 2, table 3); more than one may be set.
/// </summary>
[Flags]
public enum Max31855Faults : byte
{
    /// <summary>Nothing is wrong (or no chip answered: <see cref="Max31855.Read"/> says false then).</summary>
    None = 0,

    /// <summary>OC: no thermocouple is connected, or its wire is broken.</summary>
    Open = 1,

    /// <summary>SCG: the thermocouple touches ground.</summary>
    ShortToGround = 2,

    /// <summary>SCV: the thermocouple touches the supply, VCC.</summary>
    ShortToSupply = 4,
}
