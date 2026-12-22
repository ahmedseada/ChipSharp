using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A ScioSense ENS160 air-quality sensor on an I2C bus, at address 0x52 (its ADDR pin low) or 0x53 (high): an index of the
/// air from 1 (best) to 5, the volatile organic compounds (VOCs) in it, and the CO2 that would go with them. Make one,
/// <see cref="Open"/> it, then <see cref="Read"/> says true each time it has a new reading, about once a second:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var air = new Ens160(bus: 0, Ens160Address.AddrHigh);        // what most modules have; or new Ens160(bus: 0)
/// air.Open();
/// while (true)
/// {
///     if (air.Read()) Console.WriteLine($"{air.AirQuality} {air.Tvoc} ppb, {air.EquivalentCo2} ppm");
///     Timing.DelayMilliseconds(500);                           // false for its first 3 minutes: air.Status says why
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A hobby sensor, not a safety alarm: its datasheet says it is not made for safety-critical or life-protecting use, it
/// does not know one gas from another, and <see cref="EquivalentCo2"/> is worked out from VOCs and hydrogen, not
/// measured. For real CO2 there is the <see cref="Scd4x"/>.
/// </para>
/// <para>
/// It says itself how far its readings can be trusted (<see cref="Status"/>, sections 10 and 11): after each power-up it
/// warms up for 3 minutes, and a new sensor needs an hour the first time, which it only counts as done after 24 hours
/// without a break. <see cref="Read"/> says false until then, or true with <c>early: true</c>, for a program that wants the
/// numbers all the same. What it takes for clean air it works out and keeps by itself (section 8.1): there is no
/// calibration to do.
/// </para>
/// <para>
/// What it does, as ScioSense's datasheet ("ENS160", Version 1.3, SC-001224-DS-9, 2023-03-29) has it, its registers of
/// section 16, two-byte ones least significant byte first: PART_ID at 0x00 (0x0160), OPMODE at 0x10 (2: measuring),
/// TEMP_IN at 0x13 (kelvin × 64) and RH_IN at 0x15 (percent × 512), DEVICE_STATUS at 0x20 (bit 6 an error, bits 3:2 the
/// validity, bit 1 new data), DATA_AQI at 0x21 (bits 2:0), DATA_TVOC at 0x22, DATA_ECO2 at 0x24. <see cref="Open"/> reads
/// the part number (another: false; it asks for up to 50 ms, as the datasheet gives no start-up time) and starts it
/// measuring, unless it already does, as after a reset of the board alone: starting it again would start its warm-up again.
/// Each <see cref="Read"/> reads the status and the three values in one transfer of six bytes, which clears the
/// new-data bit.
/// </para>
/// <para>
/// The chip keeps a checksum of the bytes read from 0x20 to 0x37, DATA_MISR at 0x38 (section 16.2.14: a CRC of the
/// polynomial 0x1D over every byte, never started again), which <see cref="Read"/> compares: it reads the checksum before
/// and after, and a reading it does not fit is dropped. The datasheet's own C code for it has a slip (it tests <c>misr
/// &amp; 0x80 == 0</c>, which C reads as <c>misr &amp; 0</c>), so this follows its text; and as no real chip has
/// confirmed that yet, <see cref="Open"/> tries the checksum on two registers whose reading changes nothing, and uses
/// it only when it fits (<see cref="Checked"/>). Whatever it says, a reading outside the datasheet's ranges is dropped
/// (the index 1 to 5, the CO2 400 to 65000, the VOCs 0 to 65000).
/// </para>
/// <para>
/// A struct of 10 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that has nothing new or fails says false and leaves the values as they were. <see cref="Open"/>
/// waits 50 ms at most, <see cref="Read"/> does not wait. The chip takes 1.8 V: use a module with a regulator, and
/// level shifters on a 5 V board.
/// </para>
/// <para>
/// Left out: the interrupt pin, the raw resistances, deep sleep and the chip's SPI port. Plain C# over <see cref="I2c"/>;
/// the conversions and <see cref="Misr"/> run on .NET too.
/// </para>
/// </remarks>
public struct Ens160
{
    /// <summary>The ENS160's address with its ADDR pin low; 0x53 with it high, as most modules have it.</summary>
    public const int Address = 0x52;

    // the registers (datasheet table 16)
    private const int PartIdRegister = 0x00;
    private const int OperatingMode = 0x10;
    private const int TemperatureIn = 0x13;     // then RH_IN at 0x15
    private const int DeviceStatus = 0x20;      // then DATA_AQI (0x21), DATA_TVOC (0x22), DATA_ECO2 (0x24)
    private const int DataTemperature = 0x30;   // then DATA_RH (0x32): what it reckons with
    private const int DataMisr = 0x38;

    private const int PartId = 0x0160;
    private const int Standard = 0x02;          // OPMODE's gas sensing
    private const int Idle = 0x01;
    private const int ErrorBit = 0x40;          // DEVICE_STATUS's STATER
    private const int NewData = 0x02;           // DEVICE_STATUS's NEWDAT

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Ens160() is the usual one on bus 0
    private bool _open;
    private bool _checked;
    private byte _status;
    private byte _index;
    private ushort _tvoc;
    private ushort _co2;

    /// <summary>
    /// The ENS160 at <paramref name="address"/> (0x52 or 0x53) on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets
    /// up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ens160(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    /// <summary>
    /// The ENS160 on <paramref name="bus"/> whose ADDR pin is wired as <paramref name="address"/> says:
    /// <c>new Ens160(bus: 0, Ens160Address.AddrHigh)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ens160(int bus, Ens160Address address)
        : this(bus, (int)address)
    {
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Finds the sensor and starts it measuring. True when an ENS160 answered; false when nothing answers or another chip
    /// does, and then <see cref="Read"/> says false. The first reading to trust comes 3 minutes after its power (an hour
    /// after, for a new one).
    /// </summary>
    public bool Open()
    {
        _open = false;
        _checked = false;
        _status = (byte)Ens160Status.NoReading;
        Span<byte> bytes = stackalloc byte[2];
        for (var attempt = 0; !I2cRegisters.Read(_bus, At, PartIdRegister, bytes) || (bytes[1] << 8 | bytes[0]) != PartId; attempt++)
        {
            if (attempt == 5)
            {
                return false;
            }

            Timing.DelayMilliseconds(10);
        }

        if (!I2cRegisters.Read(_bus, At, OperatingMode, bytes[..1])
            || (bytes[0] != Standard && !I2cRegisters.Write(_bus, At, OperatingMode, Standard)))
        {
            return false;
        }

        _open = true;
        Span<byte> data = stackalloc byte[4];
        _checked = Fetch(DataTemperature, data, out var fits) && fits;
        return true;
    }

    /// <summary>
    /// Takes the newest reading, if there is one since the last call and the sensor says it is good. True when it did;
    /// false when there is none, while the sensor warms up or says its readings are not valid (<see cref="Status"/>),
    /// before <see cref="Open"/>, when it does not answer or the reading's checksum does not fit, and then the values
    /// stay as they were. With <paramref name="early"/> it takes the readings of the warm-up and of the first hour too,
    /// which may be far off.
    /// </summary>
    public bool Read(bool early = false)
    {
        Span<byte> data = stackalloc byte[6];
        if (!_open || !Fetch(DeviceStatus, data, out var fits) || (_checked && !fits))
        {
            return false;
        }

        // the validity's 0 to 3 are Ok to Invalid (datasheet table 10)
        _status = (data[0] & ErrorBit) != 0 ? (byte)Ens160Status.Invalid : (byte)((int)Ens160Status.Ok + (data[0] >> 2 & 3));
        var index = data[1] & 7;
        var tvoc = data[3] << 8 | data[2];
        var co2 = data[5] << 8 | data[4];
        if ((data[0] & NewData) == 0 || _status == (byte)Ens160Status.Invalid || (_status != (byte)Ens160Status.Ok && !early)
            || index < 1 || index > 5 || tvoc > 65_000 || co2 < 400 || co2 > 65_000)
        {
            return false;
        }

        _index = (byte)index;
        _tvoc = (ushort)tvoc;
        _co2 = (ushort)co2;
        return true;
    }

    /// <summary>How far the readings can be trusted, as the sensor said at the last <see cref="Read"/>.</summary>
    public readonly Ens160Status Status => (Ens160Status)_status;

    /// <summary>
    /// The air-quality index the last <see cref="Read"/> took, after the German Environment Agency's: 1 the best to 5 the
    /// worst; 0 before one.
    /// </summary>
    public readonly int AirQuality => _index;

    /// <summary>The volatile organic compounds the last <see cref="Read"/> took, in parts per billion: 0 to 65000.</summary>
    public readonly int Tvoc => _tvoc;

    /// <summary>The CO2-equivalent the last <see cref="Read"/> took, in parts per million, 400 to 65000: worked out, not CO2; 0 before one.</summary>
    public readonly int EquivalentCo2 => _co2;

    /// <summary>Whether <see cref="Read"/> compares the chip's checksum of each reading: <see cref="Open"/> found that it fits.</summary>
    public readonly bool Checked => _checked;

    /// <summary>
    /// Tells the sensor the air's temperature and relative humidity, in hundredths (2500 and 5000: 25 °C, 50 %), as an
    /// <see cref="Aht20"/> on the same module gives them, for its own correction. True when it took them; false before
    /// <see cref="Open"/> or when it does not answer. Tell it again when they change; until told, it reckons with 25 °C
    /// and 50 %.
    /// </summary>
    public readonly bool Climate(int celsiusHundredths, int humidityHundredths)
    {
        var temperature = ToTemperatureIn(celsiusHundredths);
        var humidity = ToHumidityIn(humidityHundredths);
        Span<byte> bytes = stackalloc byte[5];
        bytes[0] = TemperatureIn;
        bytes[1] = (byte)temperature;           // the low byte first: the high one makes it take the value (16.2.5)
        bytes[2] = (byte)(temperature >> 8);
        bytes[3] = (byte)humidity;
        bytes[4] = (byte)(humidity >> 8);
        return _open && I2c.Write(_bus, At, bytes);
    }

    /// <summary>Stops the sensor measuring (2.5 mA at most); <see cref="Open"/> starts it again, with its warm-up. True when it took it.</summary>
    public bool Sleep()
    {
        var taken = _open && I2cRegisters.Write(_bus, At, OperatingMode, Idle);
        _open = false;
        return taken;
    }

    /// <summary>
    /// A temperature in hundredths of a degree Celsius as TEMP_IN takes it, kelvin × 64, cut toward 0, from -40 to 85
    /// °C: 2500 is 0x4A89 (the datasheet's example rounds to 0x4A8A).
    /// </summary>
    public static int ToTemperatureIn(int celsiusHundredths) => (Math.Clamp(celsiusHundredths, -4000, 8500) + 27315) * 16 / 25;

    /// <summary>A relative humidity in hundredths of a percent as RH_IN takes it, percent × 512, from 0 to 100 %: 5000 is 0x6400 (the datasheet's example).</summary>
    public static int ToHumidityIn(int humidityHundredths) => Math.Clamp(humidityHundredths, 0, 10_000) * 128 / 25;

    /// <summary>
    /// What <paramref name="data"/> makes of the chip's checksum <paramref name="misr"/>, a byte after another: shifted
    /// left once, the byte XORed in, and 0x1D when a 1 fell out (datasheet section 16.2.14, x^8 + x^4 + x^3 + x^2 + 1).
    /// </summary>
    public static byte Misr(byte misr, params ReadOnlySpan<byte> data)
    {
        int value = misr;
        for (var i = 0; i < data.Length; i++)
        {
            value = (value << 1 ^ data[i] ^ ((value & 0x80) != 0 ? 0x1D : 0)) & 0xFF;
        }

        return (byte)value;
    }

    /// <summary>
    /// Reads the registers from <paramref name="register"/> on (0x20 to 0x37) into <paramref name="data"/>, and whether the
    /// chip's checksum of them <paramref name="fits"/>. False when the chip does not answer.
    /// </summary>
    private readonly bool Fetch(int register, Span<byte> data, out bool fits)
    {
        fits = false;
        Span<byte> misr = stackalloc byte[1];
        if (!I2cRegisters.Read(_bus, At, DataMisr, misr) || !I2cRegisters.Read(_bus, At, register, data))
        {
            return false;
        }

        var expected = Misr(misr[0], data);
        fits = I2cRegisters.Read(_bus, At, DataMisr, misr) && misr[0] == expected;
        return true;
    }
}

/// <summary>How far an <see cref="Ens160"/>'s readings can be trusted, as it says itself (datasheet table 10).</summary>
public enum Ens160Status
{
    /// <summary>It has not been read since <see cref="Ens160.Open"/>.</summary>
    NoReading = 0,

    /// <summary>Its readings are good.</summary>
    Ok = 1,

    /// <summary>It warms up, for 3 minutes after its power came on.</summary>
    WarmingUp = 2,

    /// <summary>A new sensor's first hour; again after each power-up until it has once run for 24 hours without a break.</summary>
    FirstHour = 3,

    /// <summary>Its readings are not valid: far too high or too low, or it found an error of its own.</summary>
    Invalid = 4,
}

/// <summary>Where an ENS160 answers, by the level of its ADDR (MISO) pin (ScioSense's datasheet, section 14.1).</summary>
public enum Ens160Address
{
    /// <summary>ADDR low: address 82, which modules write 0x52 (<see cref="Ens160.Address"/>).</summary>
    AddrLow = 0x52,

    /// <summary>ADDR high: address 83 (0x53), as most modules have it.</summary>
    AddrHigh = 0x53,
}
