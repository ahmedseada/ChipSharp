using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An ams (TAOS) TCS34725 colour sensor (the TCS34721 too: the same chip) on an I2C bus, at address 0x29, its only one:
/// red, green, blue and clear light, behind an infrared filter. Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> takes the latest measurement, which <see cref="Color"/> gives as an <see cref="Rgb"/>:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var eye = new Tcs34725(bus: 0);                 // 50 ms, gain 4x
/// if (eye.Open() &amp;&amp; eye.Read())
/// {
///     leds.Fill(eye.Color);                       // a WS2812 chain shows the colour it sees
///     Console.WriteLine($"{eye.Red} {eye.Green} {eye.Blue} {eye.Clear}");
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as the datasheet ("TCS3472 Color Light-to-Digital Converter with IR Filter", TAOS135) has it: every
/// transfer starts with the command byte (the "Command Register": bit 7 set, bits 6:5 01 for registers one after another,
/// bits 4:0 the register). ENABLE at 0x00 (PON, bit 0: the oscillator on; AEN, bit 1: the converters on); ATIME at 0x01
/// (256 - the integration's cycles of 2.4 ms each); CONTROL at 0x0F (AGAIN, bits 1:0: 1x, 4x, 16x, 60x); the id at 0x12
/// (0x44 on a TCS34721 or TCS34725, 0x4D on a TCS34723 or TCS34727; 0x10, which the datasheet does not have, is taken
/// too, because Adafruit's TCS34725 library takes it from some boards); STATUS at 0x13 (AVALID, bit 0: a measurement has
/// finished); the clear, red, green and blue counts at 0x14 to 0x1B, each 16 bits, the least significant byte first.
/// <see cref="Open"/> reads the id (another: false), writes ATIME and CONTROL, powers the chip on, waits the 2.4 ms its
/// oscillator needs, turns the converters on and waits one integration. Each <see cref="Read"/> reads STATUS and the
/// eight counts in one transfer.
/// </para>
/// <para>
/// <see cref="Color"/> is each of red, green and blue × 255 / clear, at most 255: the colour of the light, whatever its
/// brightness, black when clear is 0. A count of 65535 (or the
/// integration's largest, 1024 a cycle) is saturated: a shorter integration or a lower gain then.
/// </para>
/// <para>
/// A struct of 14 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says
/// false, and a <see cref="Read"/> that fails (no answer, or no measurement finished yet) says false and leaves the
/// counts as they were. <see cref="Open"/> waits one integration (up to 707 ms); <see cref="Read"/> does not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToColor"/> and
/// <see cref="IntegrationCycles"/> run on .NET too.
/// </para>
/// </remarks>
public struct Tcs34725
{
    /// <summary>The TCS34725's address, which it cannot change.</summary>
    public const int Address = 0x29;

    // the registers, each with the command byte's bit 7 and auto-increment (bits 6:5 01)
    private const int Command = 0xA0;
    private const int Enable = 0x00;
    private const int Atime = 0x01;            // ATIME
    private const int Control = 0x0F;          // AGAIN
    private const int Id = 0x12;
    private const int Status = 0x13;           // then CDATAL at 0x14 to BDATAH at 0x1B

    private const int PowerOn = 0x01;          // ENABLE's PON
    private const int ConvertersOn = 0x02;     // ENABLE's AEN
    private const int Valid = 0x01;            // STATUS's AVALID

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private ushort _clear, _red, _green, _blue;

    /// <summary>
    /// The TCS34725 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Tcs34725(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks the id, sets the integration to <paramref name="integrationMilliseconds"/> (2.4 to 614, in steps of 2.4 ms;
    /// 50 unless said) and the gain to <paramref name="gain"/> (4x unless said), turns the chip on and waits one
    /// integration. True when a TCS3472x answered; false when nothing answers or another chip does, and then
    /// <see cref="Read"/> says false.
    /// </summary>
    public bool Open(int integrationMilliseconds = 50, Tcs34725Gain gain = Tcs34725Gain.X4)
    {
        _open = false;
        var cycles = IntegrationCycles(integrationMilliseconds);
        Span<byte> id = stackalloc byte[1];
        if (!I2cRegisters.Read(_bus, _address, Command | Id, id) || (id[0] != 0x44 && id[0] != 0x4D && id[0] != 0x10)
            || !I2cRegisters.Write(_bus, _address, Command | Atime, 256 - cycles)
            || !I2cRegisters.Write(_bus, _address, Command | Control, (int)gain & 3)
            || !I2cRegisters.Write(_bus, _address, Command | Enable, PowerOn))
        {
            return false;
        }

        Timing.DelayMilliseconds(3);
        if (!I2cRegisters.Write(_bus, _address, Command | Enable, PowerOn | ConvertersOn))
        {
            return false;
        }

        // one integration: its cycles at 2.75 ms each (2.4 ms is the cycle's own, but the datasheet's table gives 700 ms
        // for 256 of them), and a few more
        Timing.DelayMilliseconds(cycles * 11 / 4 + 3);
        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest measurement. True when it did; false before <see cref="Open"/>, when the chip does not answer or
    /// has not finished a measurement, and then the counts stay as they were.
    /// </summary>
    public bool Read()
    {
        Span<byte> data = stackalloc byte[9];
        if (!_open || !I2cRegisters.Read(_bus, _address, Command | Status, data) || (data[0] & Valid) == 0)
        {
            return false;
        }

        _clear = (ushort)(data[2] << 8 | data[1]);
        _red = (ushort)(data[4] << 8 | data[3]);
        _green = (ushort)(data[6] << 8 | data[5]);
        _blue = (ushort)(data[8] << 8 | data[7]);
        return true;
    }

    /// <summary>Puts the chip to sleep (PON 0: 2.5 µA). <see cref="Open"/> wakes it again. True when it took it.</summary>
    public readonly bool Sleep() => _open && I2cRegisters.Write(_bus, _address, Command | Enable, 0);

    /// <summary>The clear (unfiltered) count the last <see cref="Read"/> read.</summary>
    public readonly int Clear => _clear;

    /// <summary>The red count the last <see cref="Read"/> read.</summary>
    public readonly int Red => _red;

    /// <summary>The green count the last <see cref="Read"/> read.</summary>
    public readonly int Green => _green;

    /// <summary>The blue count the last <see cref="Read"/> read.</summary>
    public readonly int Blue => _blue;

    /// <summary>The colour the last <see cref="Read"/> saw, whatever its brightness: <see cref="ToColor"/>.</summary>
    public readonly Rgb Color => ToColor(_red, _green, _blue, _clear);

    /// <summary>
    /// The colour of counts <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/> against
    /// <paramref name="clear"/>: each × 255 / clear, at most 255; black when clear is 0. 1200, 600, 300 against 2400 is
    /// (127, 63, 31).
    /// </summary>
    public static Rgb ToColor(int red, int green, int blue, int clear)
    {
        if (clear <= 0)
        {
            return new Rgb(0, 0, 0);
        }

        return new Rgb(Math.Min(red * 255 / clear, 255), Math.Min(green * 255 / clear, 255), Math.Min(blue * 255 / clear, 255));
    }

    /// <summary>
    /// The integration's cycles of 2.4 ms for <paramref name="milliseconds"/>, rounded, 1 to 256: 50 ms is 21 (50.4 ms),
    /// 2 is 1 (2.4 ms), 1000 is 256 (614.4 ms). ATIME is 256 - the cycles.
    /// </summary>
    public static int IntegrationCycles(int milliseconds) => Math.Clamp((Math.Clamp(milliseconds, 0, 1000) * 5 + 6) / 12, 1, 256);
}

/// <summary>The TCS34725's gains (the datasheet's "Control Register", AGAIN).</summary>
public enum Tcs34725Gain
{
    /// <summary>1x.</summary>
    X1 = 0,

    /// <summary>4x.</summary>
    X4 = 1,

    /// <summary>16x.</summary>
    X16 = 2,

    /// <summary>60x.</summary>
    X60 = 3,
}
