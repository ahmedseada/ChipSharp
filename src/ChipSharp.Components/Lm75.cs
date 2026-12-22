using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An LM75 temperature sensor (NXP's LM75B, TI's LM75A and the many LM75 clones; the CJMCU-75 modules) on an I2C bus,
/// at 0x48 (A0, A1 and A2 low) to 0x4F as its three address pins choose. Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> takes the latest temperature (it converts on its own, every 100 ms on an LM75B):
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var board = new Lm75(bus: 0);                   // or new Lm75(bus: 0, AddressPins.A0 | AddressPins.A1)
/// if (board.Open() &amp;&amp; board.Read())
/// {
///     Console.WriteLine(board.CelsiusHundredths); // 2312: 23.12 °C (23.125 on an LM75B)
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as NXP's LM75B datasheet ("LM75B, Digital temperature sensor and thermal watchdog", Rev. 6.1, section
/// 7.4) has it: the temperature at 0x00, two bytes, the most significant first, a two's complement whose top 11 bits are
/// the temperature in eighths of a degree; the configuration at 0x01 (bit 0, SHUTDOWN); T_hyst at 0x02 and T_os at 0x03,
/// the thresholds of its OS output. TI's LM75A (SNOS808P, section 7.6) and the first LM75 have 9 bits, in halves of a
/// degree, and their bits below are "undefined": <see cref="Lm75Resolution.Half"/> drops them. It has no id register:
/// <see cref="Open"/> writes the configuration 0 (converting, OS as a comparator, active low, as at power-on), which
/// says whether something answers, reads the temperature once and drops it (the first one after power-on is wrong, NXP's
/// datasheet says), and waits for a conversion: 130 ms for an LM75B (100 ms is its typical time), 300 ms for a 9-bit
/// chip (the LM75A's longest). Each <see cref="Read"/> reads the temperature register. Leave 300 ms between reads: TI's
/// datasheet says that an LM75A read again and again without a pause never finishes a conversion.
/// </para>
/// <para>
/// The register as a 16-bit two's complement is the temperature in 256ths of a degree; <see cref="CelsiusHundredths"/>
/// is that × 100 / 256, cut toward 0 (<see cref="ToCelsiusHundredths"/>). <see cref="Celsius"/> is a <c>double</c>,
/// worked out when read. <see cref="Sleep"/> shuts the chip down; <see cref="Wake"/> starts it again.
/// </para>
/// <para>
/// A struct of 6 bytes and no heap: up to eight on a bus. 0x48 to 0x4B are the ADS1115's addresses too. Keep it in a
/// local or a static field that is not <c>readonly</c>. Nothing allocates and nothing stops the program: before
/// <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails
/// leaves the temperature as it was. <see cref="Open"/> waits 130 or 300 ms;
/// <see cref="Read"/> does not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToCelsiusHundredths"/> runs on .NET
/// too.
/// </para>
/// </remarks>
public struct Lm75
{
    /// <summary>The address of an LM75 whose A0, A1 and A2 are low; up to 0x4F with them high.</summary>
    public const int Address = 0x48;

    // the registers (the LM75B datasheet's register list)
    private const int TemperatureRegister = 0x00;
    private const int ConfigurationRegister = 0x01;

    private const int Shutdown = 0x01;         // the configuration's SHUTDOWN
    private const int EighthBits = 0xFFE0;     // the temperature's 11 bits; the 5 below are to be ignored
    private const int HalfBits = 0xFF80;       // a 9-bit chip's

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private bool _half;                        // 9 bits, in halves of a degree
    private short _register;

    /// <summary>
    /// The LM75 at <paramref name="address"/> (0x48 to 0x4F) on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets
    /// up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Lm75(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The LM75 on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low (the
    /// LM75B datasheet's slave address: 1001 A2 A1 A0): <c>new Lm75(bus: 0, AddressPins.A2)</c>. Nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Lm75(int bus, AddressPins pins)
        : this(bus, Address | ((int)pins & 7))
    {
    }

    /// <summary>
    /// Starts the chip converting (its configuration as at power-on) and waits for a first temperature (130 ms, or 300 ms
    /// for a 9-bit chip), of which <see cref="Read"/> keeps the bits <paramref name="resolution"/> says (eighths of a
    /// degree, an LM75B's, unless said; halves for a 9-bit LM75A or LM75). True when it answered; false when nothing
    /// answers, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Lm75Resolution resolution = Lm75Resolution.Eighth)
    {
        _open = false;
        _half = resolution == Lm75Resolution.Half;
        if (!I2cRegisters.Write(_bus, _address, ConfigurationRegister, 0)
            || !I2cRegisters.ReadWord(_bus, _address, TemperatureRegister, out _))
        {
            return false;
        }

        Timing.DelayMilliseconds(_half ? 300 : 130);
        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest temperature. True when it did; false before <see cref="Open"/> or when the chip does not answer,
    /// and then the temperature stays as it was.
    /// </summary>
    public bool Read()
    {
        if (!_open || !I2cRegisters.ReadWord(_bus, _address, TemperatureRegister, out var register))
        {
            return false;
        }

        _register = (short)(register & (_half ? HalfBits : EighthBits));
        return true;
    }

    /// <summary>Shuts the chip down: it stops converting until <see cref="Wake"/>. True when it took it; false before <see cref="Open"/>.</summary>
    public readonly bool Sleep() => _open && I2cRegisters.Write(_bus, _address, ConfigurationRegister, Shutdown);

    /// <summary>Starts the chip converting again (a first temperature one conversion later). True when it took it; false before <see cref="Open"/>.</summary>
    public readonly bool Wake() => _open && I2cRegisters.Write(_bus, _address, ConfigurationRegister, 0);

    /// <summary>The temperature register the last <see cref="Read"/> read, as a 16-bit two's complement (256ths of a degree), its unused bits 0.</summary>
    public readonly int Raw => _register;

    /// <summary>The temperature the last <see cref="Read"/> read, in hundredths of a degree Celsius, cut toward 0: 2312 is 23.12 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_register);

    /// <summary>The temperature, in degrees Celsius: the register / 256.</summary>
    public readonly double Celsius => _register / 256.0;

    /// <summary>
    /// The temperature register's value (16 bits, a two's complement of 256ths of a degree) in hundredths, cut toward 0:
    /// 0x1900 is 2500 (25 °C), 0x7E20 is 12612 (126.125 °C), 0xC920 is -5487 (-54.875 °C), of the LM75B datasheet's
    /// table 10.
    /// </summary>
    public static int ToCelsiusHundredths(int register) => (short)register * 100 / 256;
}

/// <summary>How many bits of an LM75's temperature mean something: the chips differ, and no register says which one it is.</summary>
public enum Lm75Resolution
{
    /// <summary>Eighths of a degree, 11 bits: NXP's LM75B (and LM75A), and chips that copy it.</summary>
    Eighth = 0,

    /// <summary>Halves of a degree, 9 bits: TI's LM75A and the first LM75, whose bits below are undefined.</summary>
    Half = 1,
}
