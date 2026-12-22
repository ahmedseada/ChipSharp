using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Sensirion SHT31 temperature and humidity sensor (an SHT30 or SHT35 too: the same commands) on an I2C bus, at
/// address 0x44 (ADDR low, the modules' usual one) or 0x45 (ADDR high). Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> measures once:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
/// var air = new Sht31(bus: 1);                    // or new Sht31(1, Sht31Address.AddrHigh)
/// if (air.Open() &amp;&amp; air.Read())
/// {
///     Console.WriteLine($"{air.CelsiusHundredths} {air.HumidityHundredths}");     // 2499 4499: 24.99 °C, 44.99 %
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Sensirion's SHT3x-DIS datasheet (v6) has it: its commands are two bytes, most significant first.
/// <see cref="Open"/> resets the sensor (0x30 0xA2, section 4.9; then 2 ms, its 1.5 ms of reset and some) and reads
/// its status register (0xF3 0x2D, section 4.11: two bytes and their CRC), to see that a sensor answers whose CRC is
/// right. Each <see cref="Read"/> starts one measurement of high repeatability without clock stretching (0x24 0x00,
/// section 4.3 table 9), waits the 15 ms it takes at most (section 2.2 table 4), and reads six bytes: the temperature's
/// two, their CRC, the humidity's two, their CRC (section 4.4), each CRC the <see cref="Crc8.Sensirion"/> of its two
/// bytes (section 4.12). A sensor that has not finished does not answer a read (no clock stretching): then it waits
/// 2 ms and reads again, up to five times. <see cref="Heater"/> turns the sensor's heater on (0x30 0x6D) or off
/// (0x30 0x66, section 4.10).
/// </para>
/// <para>
/// The temperature is -45 + 175 × S_T / 65535 °C and the humidity 100 × S_RH / 65535 % (section 4.13):
/// <see cref="ToCelsiusHundredths"/> and <see cref="ToHumidityHundredths"/> work them out in hundredths, in 32-bit
/// integers as Adafruit's SHT31 library does ((4375 × S_T >> 14) - 4500, and 625 × S_RH >> 12), cut off, not rounded;
/// <see cref="Celsius"/> and <see cref="Humidity"/> are <c>double</c>s, worked out when read, so a program that reads
/// only the integers has no floating point of them. <see cref="Decode"/> takes the six bytes apart and checks their
/// CRCs; these run on .NET too.
/// </para>
/// <para>
/// A struct of 8 bytes and no heap: two at once (0x44 and 0x45), on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a
/// <c>readonly</c> field would forget what they read. Nothing allocates and nothing stops the program: before
/// <see cref="Open"/> (or after one that said false) <see cref="Read"/> and <see cref="Heater"/> say false, and a
/// <see cref="Read"/> that fails (no answer, a CRC that does not match) says false and leaves the values as they were.
/// <see cref="Open"/> waits 2 ms and <see cref="Read"/> 15 ms, so an interrupt handler cannot call them.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, its commands, its decoding of the six bytes, its CRCs (against the
/// datasheet's example, 0xBE 0xEF: 0x92) and its conversions, against the datasheet's formulas.
/// Builds for each chip, runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.Read"/> and <see cref="Timing"/>: ChipSharp compiles what a
/// program calls of it with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Sht31
{
    /// <summary>The address of an SHT31 whose ADDR is low; 0x45 with ADDR high.</summary>
    public const int Address = 0x44;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private ushort _temperature;               // S_T
    private ushort _humidity;                  // S_RH

    /// <summary>
    /// The SHT31 at <paramref name="address"/> (0x44, or 0x45) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Sht31(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The SHT31 on <paramref name="bus"/> whose ADDR pin is wired as <paramref name="address"/> says:
    /// <c>new Sht31(bus: 0, Sht31Address.AddrHigh)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Sht31(int bus, Sht31Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>The command of one measurement, high repeatability, no clock stretching: 0x24 0x00.</summary>
    public static ReadOnlySpan<byte> MeasureCommand => [0x24, 0x00];

    /// <summary>The command of a soft reset: 0x30 0xA2.</summary>
    public static ReadOnlySpan<byte> ResetCommand => [0x30, 0xA2];

    /// <summary>The command that reads the status register: 0xF3 0x2D.</summary>
    public static ReadOnlySpan<byte> StatusCommand => [0xF3, 0x2D];

    /// <summary>The command that turns the heater on: 0x30 0x6D.</summary>
    public static ReadOnlySpan<byte> HeaterOnCommand => [0x30, 0x6D];

    /// <summary>The command that turns the heater off: 0x30 0x66.</summary>
    public static ReadOnlySpan<byte> HeaterOffCommand => [0x30, 0x66];

    /// <summary>
    /// Resets the sensor and reads its status. True when it answered with a status whose CRC is right; false
    /// otherwise, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        if (!I2c.Write(_bus, _address, ResetCommand))
        {
            return false;
        }

        Timing.DelayMilliseconds(2);
        Span<byte> status = stackalloc byte[3];
        if (!I2c.Write(_bus, _address, StatusCommand) || !I2c.Read(_bus, _address, status)
            || Crc8.Sensirion(status.Slice(0, 2)) != status[2])
        {
            return false;
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Measures once, in about 15 ms. True when it did; false before <see cref="Open"/>, when the sensor does not
    /// answer or sends a CRC that does not match, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open || !I2c.Write(_bus, _address, MeasureCommand))
        {
            return false;
        }

        Timing.DelayMilliseconds(15);
        Span<byte> data = stackalloc byte[6];
        for (var attempt = 0; !I2c.Read(_bus, _address, data); attempt++)
        {
            if (attempt == 4)
            {
                return false;
            }

            Timing.DelayMilliseconds(2);
        }

        if (!Decode(data, out var temperature, out var humidity))
        {
            return false;
        }

        _temperature = (ushort)temperature;
        _humidity = (ushort)humidity;
        return true;
    }

    /// <summary>Turns the sensor's heater on (true) or off, to drive off condensation. True when the sensor took it; false before <see cref="Open"/>.</summary>
    public readonly bool Heater(bool on) => _open && I2c.Write(_bus, _address, on ? HeaterOnCommand : HeaterOffCommand);

    /// <summary>The temperature the last <see cref="Read"/> measured, in hundredths of a degree Celsius: 2499 is 24.99 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>The relative humidity the last <see cref="Read"/> measured, in hundredths of a percent: 4499 is 44.99 %.</summary>
    public readonly int HumidityHundredths => ToHumidityHundredths(_humidity);

    /// <summary>The temperature, in degrees Celsius: -45 + 175 × S_T / 65535.</summary>
    public readonly double Celsius => -45 + 175.0 * _temperature / 65535;

    /// <summary>The relative humidity, in percent: 100 × S_RH / 65535.</summary>
    public readonly double Humidity => 100.0 * _humidity / 65535;

    /// <summary>
    /// The raw temperature S_T and humidity S_RH (16 bits each) of the six bytes the sensor sends: S_T most significant
    /// byte first, its CRC, S_RH, its CRC. False when a CRC does not match or there are fewer than six bytes.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> data, out int temperature, out int humidity)
    {
        if (data.Length < 6)
        {
            temperature = 0;
            humidity = 0;
            return false;
        }

        temperature = data[0] << 8 | data[1];
        humidity = data[3] << 8 | data[4];
        return Crc8.Sensirion(data.Slice(0, 2)) == data[2] && Crc8.Sensirion(data.Slice(3, 2)) == data[5];
    }

    /// <summary>A raw temperature S_T in hundredths of a degree Celsius, cut off: 0x6666 is 2499 (24.99 °C), 0 is -4500, 0xFFFF 12999.</summary>
    public static int ToCelsiusHundredths(int raw) => ((4375 * raw) >> 14) - 4500;

    /// <summary>A raw humidity S_RH in hundredths of a percent, cut off: 0x7333 is 4499 (44.99 %), 0xFFFF 9999.</summary>
    public static int ToHumidityHundredths(int raw) => (625 * raw) >> 12;
}

/// <summary>
/// Where an SHT31 answers, by the level of its ADDR pin (Sensirion's SHT3x-DIS datasheet, table 7, "I2C device
/// addresses").
/// </summary>
public enum Sht31Address
{
    /// <summary>ADDR low (to GND): address 68, which modules write 0x44 (<see cref="Sht31.Address"/>).</summary>
    AddrLow = 0x44,

    /// <summary>ADDR high (to VDD): address 69 (0x45).</summary>
    AddrHigh = 0x45,
}
