using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An Aosong (ASAIR) AHT20 temperature and humidity sensor on an I2C bus, at address 0x38, which it cannot change (also
/// on the "AHT20 + BMP280" boards, whose BMP280 is at 0x77). Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> measures once:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
/// var air = new Aht20(bus: 1);
/// if (air.Open() &amp;&amp; air.Read())
/// {
///     Console.WriteLine($"{air.CelsiusHundredths} {air.HumidityHundredths}");     // 2500 4499: 25.00 °C, 44.99 %
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Aosong's AHT20 datasheet (English edition, sections 7.4 and 8) and Adafruit's AHTX0 library have
/// it. <see cref="Open"/> waits the 40 ms the sensor needs after power-on and reads its status byte (bit 7 busy, bit 3
/// calibrated); a sensor that says it is not calibrated gets the initialization command, 0xBE 0x08 0x00, and 10 ms.
/// Each <see cref="Read"/> sends the measurement command, 0xAC 0x33 0x00, waits the 80 ms the measurement takes and
/// reads seven bytes: the status, 20 bits of humidity, 20 bits of temperature and a CRC of the six bytes before it
/// (<see cref="Crc8.Sensirion"/>: 0x31, from 0xFF); while the status says busy it waits 10 ms more and reads again, up
/// to five times. <see cref="Decode"/> takes the seven bytes apart.
/// </para>
/// <para>
/// The relative humidity is S_RH / 2^20 × 100 % and the temperature S_T / 2^20 × 200 - 50 °C (datasheet section 8):
/// <see cref="ToHumidityHundredths"/> and <see cref="ToCelsiusHundredths"/> work them out in hundredths, in 32-bit
/// integers (S × 625 >> 16, and S × 625 >> 15 - 5000), cut off, not rounded; <see cref="Humidity"/> and
/// <see cref="Celsius"/> are <c>double</c>s, worked out when read, so a program that reads only the integers has no
/// floating point of them. These run on .NET too.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap, on a chip without a heap too. Keep it in a local or a static field that is not
/// <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a <c>readonly</c> field would
/// forget what they read. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one
/// that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails (no answer, still busy, a CRC
/// that does not match) says false and leaves the values as they were. <see cref="Open"/> waits 40 ms (50 for a new
/// sensor) and <see cref="Read"/> 80 ms, so an interrupt handler cannot call them.
/// </para>
/// <para>
/// How it is tested: its commands, its decoding, its CRC and its conversions on .NET, against values worked out with
/// the datasheet's formulas; built for the Pico, the Uno, the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3; on
/// the Pico's simulated bus only with nothing there and with a device that holds the clock low (false, at once). No
/// simulator has an AHT20, so it has not measured anything yet: a board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Read"/>, <see cref="I2c.Write"/> and <see cref="Timing"/>: ChipSharp compiles what a
/// program calls of it with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Aht20
{
    /// <summary>The AHT20's address, which it cannot change.</summary>
    public const int Address = 0x38;

    private const int Busy = 0x80;             // status bit 7: measuring
    private const int Calibrated = 0x08;       // status bit 3

    private readonly byte _bus;
    private bool _open;
    private int _humidity;                     // S_RH, 20 bits
    private int _temperature;                  // S_T, 20 bits

    /// <summary>The AHT20 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until <see cref="Open"/>.</summary>
    public Aht20(int bus)
    {
        _bus = (byte)bus;
    }

    /// <summary>The command that starts a measurement: 0xAC 0x33 0x00 (datasheet 7.4, step 3).</summary>
    public static ReadOnlySpan<byte> MeasureCommand => [0xAC, 0x33, 0x00];

    /// <summary>The command that initializes (calibrates) a sensor whose status says it is not: 0xBE 0x08 0x00.</summary>
    public static ReadOnlySpan<byte> InitializeCommand => [0xBE, 0x08, 0x00];

    /// <summary>
    /// Waits for the sensor to be ready after power-on (40 ms), and initializes it when its status says it is not
    /// calibrated. True when it answered and is calibrated; false otherwise, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        Timing.DelayMilliseconds(40);
        Span<byte> status = stackalloc byte[1];
        if (!I2c.Read(_bus, Address, status))
        {
            return false;
        }

        if ((status[0] & Calibrated) == 0)
        {
            if (!I2c.Write(_bus, Address, InitializeCommand))
            {
                return false;
            }

            Timing.DelayMilliseconds(10);
            if (!I2c.Read(_bus, Address, status) || (status[0] & Calibrated) == 0)
            {
                return false;
            }
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Measures once, in about 80 ms. True when it did; false before <see cref="Open"/>, when the sensor does not
    /// answer, stays busy or sends a CRC that does not match, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open || !I2c.Write(_bus, Address, MeasureCommand))
        {
            return false;
        }

        Timing.DelayMilliseconds(80);
        Span<byte> data = stackalloc byte[7];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (!I2c.Read(_bus, Address, data))
            {
                return false;
            }

            if ((data[0] & Busy) == 0)
            {
                if (!Decode(data, out var humidity, out var temperature))
                {
                    return false;
                }

                _humidity = humidity;
                _temperature = temperature;
                return true;
            }

            Timing.DelayMilliseconds(10);
        }

        return false;
    }

    /// <summary>The temperature the last <see cref="Read"/> measured, in hundredths of a degree Celsius: 2500 is 25.00 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>The relative humidity the last <see cref="Read"/> measured, in hundredths of a percent: 4499 is 44.99 %.</summary>
    public readonly int HumidityHundredths => ToHumidityHundredths(_humidity);

    /// <summary>The temperature, in degrees Celsius: S_T / 2^20 × 200 - 50.</summary>
    public readonly double Celsius => _temperature * (200.0 / 1048576) - 50;

    /// <summary>The relative humidity, in percent: S_RH / 2^20 × 100.</summary>
    public readonly double Humidity => _humidity * (100.0 / 1048576);

    /// <summary>
    /// The raw humidity S_RH and temperature S_T (20 bits each) of the seven bytes the sensor sends: the status, S_RH's
    /// upper 16 bits, a byte of S_RH's lower 4 and S_T's upper 4 bits, S_T's lower 16 bits, the CRC of the six before it.
    /// False when the status says busy, the CRC does not match or there are fewer than seven bytes.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> data, out int humidity, out int temperature)
    {
        if (data.Length < 7)
        {
            humidity = 0;
            temperature = 0;
            return false;
        }

        humidity = data[1] << 12 | data[2] << 4 | data[3] >> 4;
        temperature = (data[3] & 0x0F) << 16 | data[4] << 8 | data[5];
        return (data[0] & Busy) == 0 && Crc8.Sensirion(data.Slice(0, 6)) == data[6];
    }

    /// <summary>A raw temperature S_T (20 bits) in hundredths of a degree Celsius, cut off: 0x60000 is 2500 (25.00 °C), 0 is -5000.</summary>
    public static int ToCelsiusHundredths(int raw) => ((raw * 625) >> 15) - 5000;

    /// <summary>A raw humidity S_RH (20 bits) in hundredths of a percent, cut off: 0x73333 is 4499 (44.99 %), 0xFFFFF is 9999.</summary>
    public static int ToHumidityHundredths(int raw) => (raw * 625) >> 16;
}
