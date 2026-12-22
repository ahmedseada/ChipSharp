using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Maxim (Analog Devices) MAX30102 pulse oximeter and heart-rate sensor on an I2C bus, at address 0x57, its only one: a
/// red and an infrared LED and a photodiode, whose samples wait in a FIFO of 32. Make one, <see cref="Open"/> it, then
/// take the samples as they come (100 a second) with <see cref="Read()"/>; <see cref="HeartBeat"/> finds the beats in the
/// infrared:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var finger = new Max30102(bus: 0);
/// var pulse = new HeartBeat(samplesPerSecond: 100);
/// finger.Open();
/// while (true)
/// {
///     while (finger.Read())                       // every sample waiting
///     {
///         if (pulse.Add(finger.Infrared)) Console.WriteLine(pulse.BeatsPerMinute);
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Maxim's datasheet ("MAX30102 High-Sensitivity Pulse Oximeter and Heart-Rate Sensor for Wearable
/// Health", 19-7740) has it, its register map (table 1) and their descriptions: the FIFO's write pointer, overflow
/// counter and read pointer at 0x04 to 0x06 and its data at 0x07 (a read of it does not move the register pointer: each
/// three bytes are one LED's sample, its bits 17 to 0, and in SpO2 mode a sample is the red LED's three and the infrared
/// LED's three); the FIFO configuration at 0x08 (SMP_AVE bits 7:5, FIFO_ROLLOVER_EN bit 4); the mode at 0x09 (SHDN bit
/// 7, RESET bit 6, MODE bits 2:0, 011 SpO2: both LEDs); the SpO2 configuration at 0x0A (SPO2_ADC_RGE bits 6:5,
/// SPO2_SR bits 4:2, LED_PW bits 1:0); the LEDs' currents at 0x0C (red) and 0x0D (infrared), 0.2 mA a step; the die
/// temperature at 0x1F (whole degrees, signed) and 0x20 (sixteenths), started by 0x21's TEMP_EN, which clears itself
/// when it is done; the part id at 0xFF
/// (0x15). <see cref="Open"/> reads the part id (another: false), resets the chip (and waits for RESET to clear), then
/// writes: 4 samples averaged (0x40), SpO2 mode, the range 4096 nA with 400 samples a second of 411 µs (0x2F: only that
/// pulse gives 18 bits, and 400 is the most it allows in table 11), both LEDs' currents, and the FIFO's pointers 0. So
/// the FIFO gets 100 samples a second: read them at least every 0.3 s. A full FIFO (32 samples) keeps what it has and
/// loses the new ones, which its overflow counter counts: with FIFO_ROLLOVER_EN on, a full FIFO's pointers would say
/// the same as an empty one's.
/// </para>
/// <para>
/// <see cref="Available"/> is (write pointer - read pointer) mod 32 (32 when the overflow counter is not 0).
/// <see cref="Read()"/> takes the oldest sample out (6 bytes) into <see cref="Red"/> and <see cref="Infrared"/>, 0 to
/// 262143; <see cref="Read(Span{int}, Span{int})"/> takes as many as wait and fit. A finger on the sensor reads some
/// 100000 or more in the infrared; the pulse is a swing of a few hundred to a few thousand on that.
/// <see cref="ReadTemperature"/> measures the die's temperature (about 29 ms). SpO2 itself (the ratio of the two LEDs'
/// swings against a calibration of the sensor's own) is left out: <see cref="Red"/> is there for a program's own.
/// </para>
/// <para>
/// Not a medical device: neither this driver nor <see cref="HeartBeat"/> is made, tested or approved for one. Do not use
/// what they read to diagnose, treat or watch over anybody.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates
/// and nothing stops the program: before <see cref="Open"/> (or after one that said false) the reads say false (-1,
/// <see cref="int.MinValue"/>), and a read that fails leaves the values as they were. <see cref="Open"/> waits up to
/// 10 ms for the reset and <see cref="ReadTemperature"/> up to 50 ms; the FIFO's reads do not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToSample"/> runs on .NET too.
/// </para>
/// </remarks>
public struct Max30102
{
    /// <summary>The MAX30102's address, which it cannot change.</summary>
    public const int Address = 0x57;

    // the registers (datasheet table 1)
    private const int InterruptEnable1 = 0x02;
    private const int FifoWritePointer = 0x04; // then OVF_COUNTER, FIFO_RD_PTR
    private const int FifoData = 0x07;
    private const int FifoConfiguration = 0x08; // then MODE (0x09) and SPO2 (0x0A)
    private const int ModeConfiguration = 0x09;
    private const int RedCurrent = 0x0C;       // then the infrared's at 0x0D
    private const int TemperatureInteger = 0x1F; // then the fraction at 0x20
    private const int TemperatureConfiguration = 0x21;
    private const int PartIdRegister = 0xFF;

    private const int PartId = 0x15;
    private const int Reset = 0x40;            // MODE's RESET
    private const int Shutdown = 0x80;         // MODE's SHDN
    private const int SpO2Mode = 0x03;
    private const int Average4 = 0x40;         // SMP_AVE 010 (4 samples), FIFO_ROLLOVER_EN 0
    private const int Range4096Rate400Width411 = 0x2F; // SPO2_ADC_RGE 01, SPO2_SR 011, LED_PW 11
    private const int TemperatureEnable = 0x01; // TEMP_EN

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _current;                     // the LEDs' current, 0.2 mA a step
    private int _red;
    private int _infrared;

    /// <summary>
    /// The MAX30102 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Max30102(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks the part id, resets the chip and starts it sampling both LEDs, 100 samples a second into the FIFO, each LED
    /// at <paramref name="ledMilliamps"/> mA (0 to 51; 7 unless said). True when a
    /// MAX30102 answered; false when nothing answers or another chip does, and then the reads say false.
    /// </summary>
    public bool Open(int ledMilliamps = 7)
    {
        _open = false;
        _current = (byte)(Math.Clamp(ledMilliamps, 0, 51) * 5);
        Span<byte> bytes = stackalloc byte[4];
        if (!I2cRegisters.Read(_bus, _address, PartIdRegister, bytes[..1]) || bytes[0] != PartId
            || !I2cRegisters.Write(_bus, _address, ModeConfiguration, Reset))
        {
            return false;
        }

        for (var wait = 0; ; wait++)
        {
            Timing.DelayMilliseconds(1);
            if (!I2cRegisters.Read(_bus, _address, ModeConfiguration, bytes[..1]))
            {
                return false;
            }

            if ((bytes[0] & Reset) == 0)
            {
                break;
            }

            if (wait == 9)
            {
                return false;
            }
        }

        bytes[0] = FifoConfiguration;
        bytes[1] = Average4;
        bytes[2] = SpO2Mode;
        bytes[3] = Range4096Rate400Width411;
        if (!I2cRegisters.Write(_bus, _address, InterruptEnable1, 0) || !I2c.Write(_bus, _address, bytes))
        {
            return false;
        }

        bytes[0] = RedCurrent;
        bytes[1] = _current;
        bytes[2] = _current;
        if (!I2c.Write(_bus, _address, bytes[..3]))
        {
            return false;
        }

        bytes[0] = FifoWritePointer;
        bytes[1] = 0;
        bytes[2] = 0;
        bytes[3] = 0;
        _open = I2c.Write(_bus, _address, bytes);
        return _open;
    }

    /// <summary>
    /// How many samples wait in the FIFO, 0 to 32 (32 once a full one has lost a sample); -1 before <see cref="Open"/>
    /// or when the chip does not answer.
    /// </summary>
    public readonly int Available()
    {
        Span<byte> pointers = stackalloc byte[3];
        if (!_open || !I2cRegisters.Read(_bus, _address, FifoWritePointer, pointers))
        {
            return -1;
        }

        return pointers[1] != 0 ? 32 : (pointers[0] - pointers[2]) & 31;
    }

    /// <summary>
    /// Takes the oldest sample out of the FIFO into <see cref="Red"/> and <see cref="Infrared"/>. True when it did; false
    /// when none waits, before <see cref="Open"/> or when the chip does not answer, and then they stay as they were.
    /// </summary>
    public bool Read()
    {
        if (Available() <= 0)
        {
            return false;
        }

        Span<byte> sample = stackalloc byte[6];
        if (!I2cRegisters.Read(_bus, _address, FifoData, sample))
        {
            return false;
        }

        _red = ToSample(sample[0], sample[1], sample[2]);
        _infrared = ToSample(sample[3], sample[4], sample[5]);
        return true;
    }

    /// <summary>
    /// Takes as many samples out of the FIFO as wait and fit in both <paramref name="red"/> and
    /// <paramref name="infrared"/>, oldest first, the last of them kept as <see cref="Read()"/> keeps one. The number
    /// taken; -1 before <see cref="Open"/> or when the chip does not answer.
    /// </summary>
    public int Read(Span<int> red, Span<int> infrared)
    {
        var count = Available();
        if (count < 0)
        {
            return -1;
        }

        count = Math.Min(count, Math.Min(red.Length, infrared.Length));
        Span<byte> sample = stackalloc byte[6];
        for (var i = 0; i < count; i++)
        {
            if (!I2cRegisters.Read(_bus, _address, FifoData, sample))
            {
                return -1;
            }

            _red = red[i] = ToSample(sample[0], sample[1], sample[2]);
            _infrared = infrared[i] = ToSample(sample[3], sample[4], sample[5]);
        }

        return count;
    }

    /// <summary>
    /// Measures the die's temperature, in about 29 ms: hundredths of a degree Celsius (2550 for 25.5 °C), cut toward 0;
    /// <see cref="int.MinValue"/> before <see cref="Open"/>, when the chip does not answer or has not finished in 50 ms.
    /// </summary>
    public readonly int ReadTemperature()
    {
        Span<byte> bytes = stackalloc byte[2];
        if (!_open || !I2cRegisters.Write(_bus, _address, TemperatureConfiguration, TemperatureEnable))
        {
            return int.MinValue;
        }

        for (var wait = 0; ; wait++)
        {
            Timing.DelayMilliseconds(5);
            if (!I2cRegisters.Read(_bus, _address, TemperatureConfiguration, bytes[..1]))
            {
                return int.MinValue;
            }

            if ((bytes[0] & TemperatureEnable) == 0)
            {
                break;
            }

            if (wait == 9)
            {
                return int.MinValue;
            }
        }

        return I2cRegisters.Read(_bus, _address, TemperatureInteger, bytes)
            ? (sbyte)bytes[0] * 100 + (bytes[1] & 0x0F) * 25 / 4
            : int.MinValue;
    }

    /// <summary>Shuts the chip down (SHDN: the LEDs off, 0.7 µA); <see cref="Wake"/> starts it again. True when it took it.</summary>
    public readonly bool Sleep() => _open && I2cRegisters.Write(_bus, _address, ModeConfiguration, Shutdown | SpO2Mode);

    /// <summary>Starts the chip sampling again after <see cref="Sleep"/>. True when it took it.</summary>
    public readonly bool Wake() => _open && I2cRegisters.Write(_bus, _address, ModeConfiguration, SpO2Mode);

    /// <summary>The red LED's sample the last read took: 0 to 262143.</summary>
    public readonly int Red => _red;

    /// <summary>The infrared LED's sample the last read took: 0 to 262143; some 100000 or more with a finger on the sensor.</summary>
    public readonly int Infrared => _infrared;

    /// <summary>The LEDs' current <see cref="Open"/> set, in tenths of a milliamp (70 for 7 mA).</summary>
    public readonly int LedTenthsOfMilliamp => _current * 2;

    /// <summary>
    /// One LED's sample from its three FIFO bytes, the first the most significant: bits 17 to 0 (the rest are not used).
    /// 0x01, 0x86, 0xA0 is 100000.
    /// </summary>
    public static int ToSample(byte first, byte second, byte third) => (first << 16 | second << 8 | third) & 0x3FFFF;
}

/// <summary>
/// A heart-beat finder for a pulse sensor's infrared samples (<see cref="Max30102.Infrared"/>), heap-free and in whole
/// numbers: add each sample as it comes, and <see cref="Add"/> says true at each beat; <see cref="BeatsPerMinute"/> is
/// the rate of the last few.
/// <code>
/// var pulse = new HeartBeat(samplesPerSecond: 100);
/// if (pulse.Add(sensor.Infrared)) Console.WriteLine(pulse.BeatsPerMinute);   // 72
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it works, plainly: a sample below 50000 is no finger (<see cref="Finger"/> false), and starts it over. Otherwise
/// it takes the slowly moving level away (an average that follows the sample by 1/64 of the difference each sample: a
/// time constant of 0.64 s at 100 a second), smooths what is left (each value 3/4 the last one and 1/4 the new), and
/// counts a beat each time that falls through 0 after it rose above a swing of 20: once each pulse. Beats closer than
/// 0.3 s (200 a minute) are not counted; a gap over 2 s (30 a minute) starts the average of the gaps over.
/// <see cref="BeatsPerMinute"/> is 60 × the samples a second / the average gap (each new gap a quarter of it), rounded;
/// 0 until two beats.
/// </para>
/// <para>
/// A simple finder, for a finger held still: moving, a poor contact or ambient light give it false beats. It is not a
/// medical device: do not use it to diagnose, treat or watch over anybody. A struct of 16 bytes; nothing allocates.
/// </para>
/// </remarks>
public struct HeartBeat
{
    private const int NoFinger = 50000;        // below this, nothing on the sensor
    private const int Swing = 20;              // the least rise above the level before a beat counts

    private readonly ushort _samplesPerSecond; // 0 (new HeartBeat(), which C# makes all zeros): 100
    private int _level;                        // 64 × the slowly moving level
    private short _smooth;                     // the smoothed swing about it
    private short _sinceBeat;                  // samples since the last beat
    private ushort _gap16;                     // 16 × the average gap between beats, in samples
    private bool _above;                       // the swing has risen above Swing since the last beat
    private bool _beat;                        // a beat has been seen since the start
    private bool _finger;

    /// <summary>A finder for samples that come <paramref name="samplesPerSecond"/> times a second (100 as <see cref="Max30102"/> gives them; 10 to 1000).</summary>
    public HeartBeat(int samplesPerSecond = 100)
    {
        _samplesPerSecond = (ushort)Math.Clamp(samplesPerSecond, 10, 1000);
    }

    private readonly int Rate => _samplesPerSecond == 0 ? 100 : _samplesPerSecond;

    /// <summary>Adds the next infrared sample. True when it ends a beat.</summary>
    public bool Add(int infrared)
    {
        if (infrared < NoFinger)
        {
            _level = 0;
            _smooth = 0;
            _sinceBeat = 0;
            _gap16 = 0;
            _above = false;
            _beat = false;
            _finger = false;
            return false;
        }

        if (!_finger)
        {
            _finger = true;
            _level = infrared << 6;
        }

        _level += infrared - (_level >> 6);
        var swing = Math.Clamp(infrared - (_level >> 6), -30000, 30000);
        _smooth = (short)((_smooth * 3 + swing) >> 2);
        if (_sinceBeat < 30000)
        {
            _sinceBeat++;
        }

        if (_smooth > Swing)
        {
            _above = true;
            return false;
        }

        var rate = Rate;
        if (!_above || _smooth >= 0 || _sinceBeat < rate * 3 / 10)
        {
            return false;
        }

        _above = false;
        if (_beat && _sinceBeat <= rate * 2)
        {
            _gap16 = _gap16 == 0 ? (ushort)(_sinceBeat << 4) : (ushort)(_gap16 + ((_sinceBeat << 4) - _gap16) / 4);
        }
        else
        {
            _gap16 = 0;
        }

        _beat = true;
        _sinceBeat = 0;
        return true;
    }

    /// <summary>Whether the last sample was a finger's (50000 or more).</summary>
    public readonly bool Finger => _finger;

    /// <summary>The heart's rate, in beats a minute, from the gaps between the last beats; 0 until two beats.</summary>
    public readonly int BeatsPerMinute => _gap16 == 0 ? 0 : (Rate * 960 + _gap16 / 2) / _gap16;
}
