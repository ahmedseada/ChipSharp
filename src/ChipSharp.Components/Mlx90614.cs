using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Melexis MLX90614 infrared thermometer (the GY-906 modules) on an I2C bus of at most 100 kHz, at address 0x5A: the
/// temperature of what it looks at, without touching it, and its own. Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> takes the latest:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);       // no faster: the MLX90614 is an SMBus part
/// var heat = new Mlx90614(bus: 0);
/// if (heat.Open() &amp;&amp; heat.Read())
/// {
///     Console.WriteLine($"{heat.ObjectHundredths} {heat.AmbientHundredths}");    // 2875 2437: 28.75 °C, 24.37 °C
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Not a medical thermometer: neither this driver nor the usual modules are made, tested or approved to take anybody's
/// temperature. Skin is colder than the body, and the sensor sees a wide cone (90° on the common MLX90614xAA) of
/// which a forehead is only a part.
/// </para>
/// <para>
/// What it does, as Melexis's datasheet ("MLX90614", 3901090614, Rev 021) has it. It speaks SMBus: a word is read as a
/// command byte (the RAM's address, section 4.1.4.3.6), a repeated start, the word's low byte, its high byte and a PEC
/// (section 4.1.4.3.7), the CRC-8 of every byte of the transfer, both address bytes included (<see cref="Pec"/>; the
/// polynomial x^8 + x^2 + x + 1). A word whose PEC does not match is read again once, then dropped. The temperatures are
/// T_A at 0x06 and T_OBJ1 at 0x07 (table 14), in fiftieths of a kelvin: <see cref="ToHundredths"/>. Bit 15 is an error
/// flag of the chip, and a word below its lowest temperature is no measurement: its RAM is empty until the first, 0.25
/// s after power-up (T_valid; the datasheet gives no longest). So <see cref="Open"/> asks every 50 ms until both are
/// there, for 1 s at most.
/// </para>
/// <para>
/// Every reading takes the object to be a perfect radiator (an emissivity of 1, the chip's own setting). Matt paint, wood,
/// paper, skin and water are near that (0.9 to 0.98); a shiny metal shows mostly the room it mirrors. The emissivity
/// and the address are in the chip's EEPROM, and this driver changes neither, on purpose: the datasheet asks not to
/// alter the emissivity without Melexis's tools, as the factory's calibration goes with it (the note under table 9),
/// and a write of the address that is cut short leaves a chip that no address finds. A chip whose address was changed
/// elsewhere is found with <c>new Mlx90614(bus: 0, address)</c>.
/// </para>
/// <para>
/// A struct of 8 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates and
/// nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and
/// one that fails (no answer, a wrong PEC, the chip's error flag) says false and leaves the values as they were.
/// <see cref="Open"/> waits up to 1 s; <see cref="Read"/> does not wait. Read it a few times a second at most: the
/// datasheet warns that a bus that never rests disturbs the reading (section 4.1.4.3.13). There are 3 V and 5 V
/// versions (the Bxx and Dxx, and the Axx): see which your module has.
/// </para>
/// <para>
/// Left out: the second sensor of the dual-zone parts, sleep, the PWM output and every EEPROM write. Plain C# over
/// <see cref="I2c.WriteRead"/>; <see cref="Pec"/> and the conversion run on .NET too.
/// </para>
/// </remarks>
public struct Mlx90614
{
    /// <summary>The address every MLX90614 leaves the factory with.</summary>
    public const int Address = 0x5A;

    // the RAM's cells, as commands (datasheet tables 14 and 15)
    private const int AmbientCell = 0x06;       // T_A
    private const int ObjectCell = 0x07;        // T_OBJ1

    private const int LowestObject = 0x27AD;    // -70.01 °C (section 4.1.8.2)
    private const int LowestAmbient = 0x2DE4;   // -38.2 °C (section 4.1.8.1)
    private const int Flag = 0x8000;            // a temperature's error flag (section 4.1.8.2)

    private readonly byte _bus;
    private readonly byte _at;                  // its address - Address, so that new Mlx90614() is the usual one on bus 0
    private bool _open;
    private ushort _object;
    private ushort _ambient;

    /// <summary>
    /// The MLX90614 at <paramref name="address"/> on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up, at
    /// 100 kHz at most: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mlx90614(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _at = (byte)(address - Address);
    }

    private readonly int At => (byte)(_at + Address);

    /// <summary>
    /// Waits until the sensor has measured, for 1 s at most. True when it has; false when nothing answers with a right PEC
    /// (after 0.3 s), or it has measured nothing in that time, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        var answered = false;
        for (var attempt = 0; ; attempt++)
        {
            if (Take(out var answers))
            {
                _open = true;
                return true;
            }

            answered |= answers;
            if (attempt == 20 || (attempt == 6 && !answered))
            {
                return false;
            }

            Timing.DelayMilliseconds(50);
        }
    }

    /// <summary>
    /// Takes the latest temperatures. True when it did; false before <see cref="Open"/>, when the sensor does not
    /// answer, sends a PEC that does not match or flags an error, and then the values stay as they were.
    /// </summary>
    public bool Read() => _open && Take(out _);

    /// <summary>The temperature of what the sensor looks at, in hundredths of a degree Celsius: 2875 is 28.75 °C. The mean over all its cone sees.</summary>
    public readonly int ObjectHundredths => ToHundredths(_object);

    /// <summary>The sensor's own temperature, in hundredths of a degree Celsius.</summary>
    public readonly int AmbientHundredths => ToHundredths(_ambient);

    /// <summary>The temperature of what the sensor looks at, in degrees Celsius.</summary>
    public readonly double ObjectCelsius => _object * 0.02 - 273.15;

    /// <summary>The sensor's own temperature, in degrees Celsius.</summary>
    public readonly double AmbientCelsius => _ambient * 0.02 - 273.15;

    /// <summary>A raw temperature, in fiftieths of a kelvin, in hundredths of a degree Celsius: 0x3AF7 is 2875 (28.75 °C, the datasheet's example), 0x27AD -7001.</summary>
    public static int ToHundredths(int raw) => (raw & 0x7FFF) * 2 - 27315;

    /// <summary>
    /// The SMBus packet error code of <paramref name="bytes"/>: the CRC-8 of the polynomial x^8 + x^2 + x + 1 from 0,
    /// the most significant bit first. 0x30 for B4 07 B5 D2 3A, the datasheet's example of a read (figure 6).
    /// </summary>
    public static byte Pec(params ReadOnlySpan<byte> bytes)
    {
        var crc = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            crc ^= bytes[i];
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc << 1 ^ ((crc & 0x80) != 0 ? 0x07 : 0)) & 0xFF;
            }
        }

        return (byte)crc;
    }

    /// <summary>Reads and keeps both temperatures, if both are measurements; whether the chip <paramref name="answers"/> at all.</summary>
    private bool Take(out bool answers)
    {
        answers = Word(ObjectCell, out var seen);
        if (!answers || !Word(AmbientCell, out var own) || seen < LowestObject || own < LowestAmbient || (seen | own) >= Flag)
        {
            return false;
        }

        _object = seen;
        _ambient = own;
        return true;
    }

    /// <summary>Reads the RAM's <paramref name="cell"/>, again once when its PEC does not match. False when the chip does not answer or both PECs are wrong.</summary>
    private readonly bool Word(int cell, out ushort word)
    {
        // what goes over the wire: the address to write to, the cell, the address to read from, the low byte, the high byte
        Span<byte> bytes = stackalloc byte[6];
        bytes[0] = (byte)(At << 1);
        bytes[1] = (byte)cell;
        bytes[2] = (byte)(At << 1 | 1);
        word = 0;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (I2c.WriteRead(_bus, At, bytes[1..2], bytes[3..6]) && Pec(bytes[..5]) == bytes[5])
            {
                word = (ushort)(bytes[4] << 8 | bytes[3]);
                return true;
            }
        }

        return false;
    }
}
