using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A ROHM BH1750 (BH1750FVI) ambient light sensor (the GY-302 modules) on an I2C bus, at address 0x23 (ADDR low or not
/// wired, the modules' usual one) or 0x5C (ADDR high). Make one, <see cref="Open"/> it, then <see cref="Read"/> it as
/// often as you like (it measures on its own, every 120 ms):
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
/// var light = new Bh1750(bus: 1);                 // or new Bh1750(1, Bh1750Address.AddrHigh)
/// if (light.Open() &amp;&amp; light.Read())
/// {
///     Console.WriteLine(light.Lux);               // 500: a bright room
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as ROHM's BH1750FVI datasheet has it ("Instruction set architecture", "Measurement procedure"):
/// <see cref="Open"/> powers the sensor on (opcode 0x01) and starts it measuring continuously at high resolution (0x10:
/// 1 lx, a measurement every 120 ms, at most 180 ms), then waits the 180 ms of its first measurement, before which it
/// reads 0. Each <see cref="Read"/> reads the latest measurement, two bytes, most significant first: the count, of
/// which a lux is 1.2 at the default measurement time (MTreg 69). <see cref="Lux"/> is the count / 1.2, rounded (the
/// datasheet's example: 0x8390 is 28067 lx), 0 to 54613 lx; <see cref="ToLux"/> is the same, and runs on .NET too.
/// </para>
/// <para>
/// A struct of 6 bytes and no heap: two at once (0x23 and 0x5C), on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a
/// <c>readonly</c> field would forget what they read. Nothing allocates and nothing stops the program: before
/// <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails
/// says false and leaves the count as it was. <see cref="Open"/> waits 180 ms, so an interrupt handler cannot call it;
/// <see cref="Read"/> does not wait (one transfer, about 0.3 ms at 100 kHz).
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, its opcodes and its conversion, against the datasheet's example (0x8390:
/// 28067 lx) and the count / 1.2 for every count. Builds for each chip, runs in the simulators and on a board come
/// later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.Read"/> and <see cref="Timing"/>: ChipSharp compiles what a
/// program calls of it with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Bh1750
{
    /// <summary>The address of a BH1750 whose ADDR is low or not wired; 0x5C with ADDR high.</summary>
    public const int Address = 0x23;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private ushort _count;

    /// <summary>
    /// The BH1750 at <paramref name="address"/> (0x23, or 0x5C) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Bh1750(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The BH1750 on <paramref name="bus"/> whose ADDR pin is wired as <paramref name="address"/> says:
    /// <c>new Bh1750(bus: 0, Bh1750Address.AddrHigh)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Bh1750(int bus, Bh1750Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>The opcode that powers the sensor on: 0x01.</summary>
    public static ReadOnlySpan<byte> PowerOnCommand => [0x01];

    /// <summary>The opcode that starts it measuring continuously at high resolution (1 lx, 120 ms): 0x10.</summary>
    public static ReadOnlySpan<byte> ContinuousCommand => [0x10];

    /// <summary>
    /// Powers the sensor on, starts it measuring and waits 180 ms for its first measurement. True when it answered;
    /// false when nothing answers, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        if (!I2c.Write(_bus, _address, PowerOnCommand) || !I2c.Write(_bus, _address, ContinuousCommand))
        {
            return false;
        }

        Timing.DelayMilliseconds(180);
        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest measurement. True when it did; false before <see cref="Open"/> or when the sensor does not
    /// answer, and then the count stays as it was.
    /// </summary>
    public bool Read()
    {
        Span<byte> count = stackalloc byte[2];
        if (!_open || !I2c.Read(_bus, _address, count))
        {
            return false;
        }

        _count = (ushort)(count[0] << 8 | count[1]);
        return true;
    }

    /// <summary>The count the last <see cref="Read"/> read, as the sensor sends it: 0 to 65535, 1.2 a lux.</summary>
    public readonly int Count => _count;

    /// <summary>The light the last <see cref="Read"/> measured, in lux, rounded: <see cref="Count"/> / 1.2.</summary>
    public readonly int Lux => ToLux(_count);

    /// <summary>A count in lux at the default measurement time, count / 1.2 rounded: 0x8390 is 28067, 600 is 500, 0xFFFF 54613.</summary>
    public static int ToLux(int count) => (count * 5 + 3) / 6;
}

/// <summary>
/// Where a BH1750 answers, by the level of its ADDR pin (ROHM's BH1750FVI datasheet, "Slave Address": 0100011 with ADDR
/// low, 1011100 with ADDR high).
/// </summary>
public enum Bh1750Address
{
    /// <summary>ADDR low or not wired (the GY-302's): address 35, which modules write 0x23 (<see cref="Bh1750.Address"/>).</summary>
    AddrLow = 0x23,

    /// <summary>ADDR high (at least 0.7 VCC): address 92 (0x5C).</summary>
    AddrHigh = 0x5C,
}
