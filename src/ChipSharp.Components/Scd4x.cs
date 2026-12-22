using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Sensirion SCD4x CO2, temperature and humidity sensor (the SCD40, SCD41 and SCD43) on an I2C bus, at address 0x62, its
/// only one. Make one, <see cref="Open"/> it, then <see cref="Read"/> says true each time it has a new measurement, every
/// 5 seconds:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var air = new Scd4x(bus: 0);
/// air.Open();
/// while (true)
/// {
///     if (air.Read()) Console.WriteLine($"{air.Ppm} ppm");        // 500 ppm: outside air has some 420
///     Timing.DelayMilliseconds(100);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A hobby sensor, not a safety alarm: do not trust anybody's life to it, or to this driver. It measures the CO2 of a room
/// (the SCD40 to ±50 ppm and 5 % between 400 and 2000 ppm), as a sign of how stale its air is. It does not see carbon
/// monoxide, smoke or a lack of oxygen.
/// </para>
/// <para>
/// What it does, as Sensirion's datasheet ("SCD4x", Version 1.7, April 2025) has it: its commands are 16 bits, the most
/// significant byte first, and each 16-bit word of an answer or a parameter has its CRC after it, the
/// <see cref="Crc8.Sensirion"/> (sections 3.3 and 3.12). <see cref="Open"/> waits its power-up time (30 ms, table 7), stops
/// a measurement that may still run from before the program started (0x3F86, then the 500 ms after which it answers again,
/// section 3.6.3), reads its serial number (0x3682, 1 ms, three words, section 3.10.2) to see that a sensor answers whose
/// CRCs are right, and starts it measuring every 5 s (0x21B1) or, for less current, every 30 s (0x21AC). Each
/// <see cref="Read"/> asks whether a measurement waits (0xE4B8: the word's low 11 bits are not 0, section 3.9.2), and only
/// then reads it (0xEC05: CO2, temperature, humidity, section 3.6.2), which empties the sensor's buffer.
/// </para>
/// <para>
/// CO2 is the first word in ppm; the temperature is -45 + 175 × word / 65535 °C and the humidity 100 × word / 65535 %
/// (section 3.6.2), worked out in hundredths in 32-bit integers, cut toward 0. The sensor warms itself, and takes 4 °C off
/// for that unless told another <see cref="TemperatureOffset"/>.
/// </para>
/// <para>
/// Self-calibration (section 3.8): the sensor comes with it on, and this driver leaves it so. It takes the lowest CO2
/// it saw in a week of running for the 400 ppm of fresh air. So air the room out, for more than 3 minutes at least once
/// a week; in a place that never gets fresh air (a greenhouse, a cellar) turn it off (<see cref="SelfCalibration"/>),
/// or its readings drift low. <see cref="Recalibrate"/> sets it to a value you know at once, from another meter: it
/// changes the sensor for good, so nothing calls it but the program, and it refuses until the sensor has measured for 3
/// minutes. The CO2 reading follows a change with a time constant of 60 s (table 1), so the first few are not yet the
/// room's.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing
/// allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and one that has nothing new, no answer or a CRC that does not match says false and leaves the values as
/// they were. <see cref="Open"/> and the settings wait about half a second, <see cref="Recalibrate"/> 0.9 s and
/// <see cref="Read"/> 2 ms, so an interrupt handler cannot call them. The sensor takes 2.4 to 5.5 V and draws up to 205
/// mA at its peaks (table 4): a weak supply gives wrong readings.
/// </para>
/// <para>
/// Left out: writing the settings into the sensor's EEPROM (2000 writes in its life; a program that starts gives them
/// again), the single measurements of the SCD41 and SCD43, the self-test and the factory reset. Plain C# over
/// <see cref="I2c"/> and <see cref="Timing"/>; the conversions run on .NET too.
/// </para>
/// </remarks>
public struct Scd4x
{
    /// <summary>The SCD4x's address, which it cannot change.</summary>
    public const int Address = 0x62;

    // the commands (datasheet table 9)
    private const int StartPeriodic = 0x21B1;
    private const int StartLowPower = 0x21AC;
    private const int StopPeriodic = 0x3F86;
    private const int ReadMeasurement = 0xEC05;
    private const int DataReady = 0xE4B8;
    private const int SerialNumber = 0x3682;
    private const int Offset = 0x241D;
    private const int SensorAltitude = 0x2427;
    private const int AmbientPressure = 0xE000;
    private const int ForcedRecalibration = 0x362F;
    private const int SelfCalibrationEnabled = 0x2416;

    private const int ReadyBits = 0x07FF;       // of the data ready status (section 3.9.2)
    private const int Failed = 0xFFFF;          // a forced recalibration's answer when it did nothing (section 3.8.1)

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Scd4x() is the usual one on bus 0
    private bool _open;
    private bool _lowPower;
    private byte _readings;                     // since the last start, up to 255
    private ushort _co2;
    private ushort _temperature;
    private ushort _humidity;

    /// <summary>
    /// The SCD4x on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Scd4x(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Finds the sensor and starts it measuring, every 5 s, or with <paramref name="lowPower"/> every 30 s (3 mA instead of
    /// 15). True when one answered with CRCs that are right; false otherwise, and then <see cref="Read"/> says false. It
    /// waits 0.54 s; the first measurement comes 5 (or 30) s later.
    /// </summary>
    public bool Open(bool lowPower = false)
    {
        _open = false;
        _lowPower = lowPower;
        Timing.DelayMilliseconds(30);           // its power-up time, at most (table 7)
        Stop();                                 // it may measure since before the program started; it answers or not
        Span<ushort> serial = stackalloc ushort[3];
        if (!Ask(SerialNumber, serial) || !Start())
        {
            return false;
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Takes the newest measurement, if there is one since the last call. True when it did; false when there is none yet,
    /// before <see cref="Open"/>, when the sensor does not answer or a CRC does not match, and then the values stay as they
    /// were. Call it once a second or so.
    /// </summary>
    public bool Read()
    {
        Span<ushort> words = stackalloc ushort[3];
        if (!_open || !Ask(DataReady, words[..1]) || (words[0] & ReadyBits) == 0 || !Ask(ReadMeasurement, words))
        {
            return false;
        }

        _co2 = words[0];
        _temperature = words[1];
        _humidity = words[2];
        if (_readings < 255)
        {
            _readings++;
        }

        return true;
    }

    /// <summary>The CO2 the last <see cref="Read"/> took, in parts per million: 0 to 40000, 0 before one.</summary>
    public readonly int Ppm => _co2;

    /// <summary>The temperature the last <see cref="Read"/> took, in hundredths of a degree Celsius: 2500 is 25.00 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_temperature);

    /// <summary>The relative humidity the last <see cref="Read"/> took, in hundredths of a percent, 0 to 10000: 3700 is 37.00 %.</summary>
    public readonly int HumidityHundredths => ToHumidityHundredths(_humidity);

    /// <summary>The temperature, in degrees Celsius: -45 + 175 × word / 65535.</summary>
    public readonly double Celsius => -45 + 175.0 * _temperature / 65535;

    /// <summary>The relative humidity, in percent: 100 × word / 65535.</summary>
    public readonly double Humidity => 100.0 * _humidity / 65535;

    /// <summary>
    /// Tells the sensor the air pressure around it, 70000 to 120000 <paramref name="pascals"/> (a barometer's:
    /// <see cref="Bme280.Pascals"/>), which its CO2 depends on; it measures on. 101300 until told. True when it took
    /// it; false for a pressure out of range or before <see cref="Open"/>.
    /// </summary>
    public readonly bool Pressure(int pascals)
    {
        if (!_open || pascals < 70_000 || pascals > 120_000)
        {
            return false;
        }

        var taken = SensirionWords.Command(_bus, At, AmbientPressure, (pascals + 50) / 100);
        Timing.DelayMilliseconds(1);
        return taken;
    }

    /// <summary>
    /// Tells the sensor how high above the sea it is, 0 to 3000 <paramref name="meters"/>, for a program with no barometer
    /// (<see cref="Pressure"/> takes its place). 0 until told. It stops the sensor for half a second and starts it
    /// again. True when it took it; false for a height out of range or before <see cref="Open"/>.
    /// </summary>
    public bool Altitude(int meters) => meters >= 0 && meters <= 3000 && Setting(SensorAltitude, meters);

    /// <summary>
    /// How much warmer the sensor is than the air, in hundredths of a degree (0 to 2000), which it takes off the
    /// temperature it gives and corrects the humidity by: 400 until told. Find it once the thing has run in its case
    /// for an hour: what a good thermometer beside it says less, plus the offset it had. It does not change the CO2. It
    /// stops the sensor for half a second and starts it again. True when it took it; false for one out of range or
    /// before <see cref="Open"/>.
    /// </summary>
    public bool TemperatureOffset(int hundredths) =>
        hundredths >= 0 && hundredths <= 2000 && Setting(Offset, (hundredths * 65535 + 8750) / 17500);

    /// <summary>
    /// Turns the sensor's own calibration on or off (<paramref name="on"/>); it is on until told, whenever the sensor's
    /// power comes on. Turn it off where no fresh air comes at least once a week. It stops the sensor for half a second
    /// and starts it again. True when it took it; false before <see cref="Open"/>.
    /// </summary>
    public bool SelfCalibration(bool on) => Setting(SelfCalibrationEnabled, on ? 1 : 0);

    /// <summary>
    /// Changes the sensor's calibration, for good, so that what it measures now is <paramref name="ppm"/> (400 to
    /// 5000): the CO2 that a meter you trust says, or some 420 in the open air. Only do it when you know the value, in
    /// air that has been still and the same for 3 minutes: a wrong one makes every later reading wrong, and only
    /// another recalibration mends it.
    /// <paramref name="correction"/> is what it changed, in ppm. True when it did; false, and nothing changed, before the
    /// sensor has given 3 minutes of measurements since <see cref="Open"/> (36 at 5 s, 6 at 30 s, each taken with
    /// <see cref="Read"/>), for a value out of range, or when the sensor says it failed. It waits 0.9 s, then measures on.
    /// </summary>
    public bool Recalibrate(int ppm, out int correction)
    {
        correction = 0;
        if (!_open || ppm < 400 || ppm > 5000 || _readings < (_lowPower ? 6 : 36) || !Stop())
        {
            return false;
        }

        Span<ushort> answer = stackalloc ushort[1];
        var done = SensirionWords.Command(_bus, At, ForcedRecalibration, ppm);
        if (done)
        {
            Timing.DelayMilliseconds(400);
            done = SensirionWords.Read(_bus, At, answer) && answer[0] != Failed;
        }

        if (done)
        {
            correction = answer[0] - 0x8000;
        }

        _open = Start();
        return done;
    }

    /// <summary>
    /// Stops the sensor measuring; <see cref="Open"/> starts it again. True when it took it. It waits 0.5 s.
    /// </summary>
    public bool Stop()
    {
        _open = false;
        _readings = 0;
        var taken = SensirionWords.Command(_bus, At, StopPeriodic);
        if (taken)
        {
            Timing.DelayMilliseconds(500);      // it answers nothing before (section 3.6.3)
        }

        return taken;
    }

    /// <summary>A raw temperature in hundredths of a degree Celsius, cut toward 0: 0x6667 is 2500 (25.00 °C), 0 is -4500, 65535 is 13000.</summary>
    public static int ToCelsiusHundredths(int raw) => 17500 * (raw & 0xFFFF) / 65535 - 4500;

    /// <summary>A raw humidity in hundredths of a percent, cut toward 0: 0x5EB9 is 3700 (37.00 %), 65535 is 10000.</summary>
    public static int ToHumidityHundredths(int raw) => 10000 * (raw & 0xFFFF) / 65535;

    /// <summary>Changes a setting, which the sensor only takes while it does not measure (section 3.7).</summary>
    private bool Setting(int command, int word)
    {
        if (!_open || !Stop())
        {
            return false;
        }

        var taken = SensirionWords.Command(_bus, At, command, word);
        Timing.DelayMilliseconds(1);
        _open = Start();
        return taken && _open;
    }

    private readonly bool Start() => SensirionWords.Command(_bus, At, _lowPower ? StartLowPower : StartPeriodic);

    /// <summary>Sends <paramref name="command"/>, waits its 1 ms and reads its words.</summary>
    private readonly bool Ask(int command, Span<ushort> words)
    {
        if (!SensirionWords.Command(_bus, At, command))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);
        return SensirionWords.Read(_bus, At, words);
    }
}
