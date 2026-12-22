using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Microchip MCP9808 temperature sensor (±0.25 °C typical, ±0.5 °C at most from -20 to 100 °C) on an I2C bus, at
/// 0x18 (A0, A1 and A2 low, the modules' usual wiring) to 0x1F as its three address pins choose. Make one,
/// <see cref="Open"/> it, then each <see cref="Read"/> takes the latest temperature (it converts on its own, every
/// 250 ms at the finest resolution):
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var air = new Mcp9808(bus: 0);                  // or new Mcp9808(bus: 0, AddressPins.A0)
/// if (air.Open() &amp;&amp; air.Read())
/// {
///     Console.WriteLine(air.CelsiusHundredths);   // 2462: 24.62 °C
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Microchip's datasheet (DS20005095B) has it, section 5.1 ("Registers"): 16-bit registers, the most
/// significant byte first. CONFIG at 0x01 (SHDN, bit 8: shut down); the ambient temperature T_A at 0x05 (bits 15 to 13
/// the alert flags, bit 12 the sign, bits 11 to 0 the temperature in sixteenths of a degree: a 13-bit two's
/// complement); the manufacturer's id at 0x06 (0x0054); the device id and revision at 0x07 (0x04 in the upper byte);
/// the resolution at 0x08 (bits 1:0: 0.5, 0.25, 0.125 or 0.0625 °C, converting in 30, 65, 130 or 250 ms, typical times:
/// the datasheet gives no longest ones). <see cref="Open"/> reads the manufacturer's id (anything but 0x0054: false),
/// sets the resolution asked for and wakes the chip (CONFIG 0: continuous conversion, the alert output off), then waits
/// one conversion and a quarter of one; each <see cref="Read"/> reads T_A.
/// </para>
/// <para>
/// <see cref="CelsiusHundredths"/> is the sixteenths × 100 / 16, cut toward 0 (<see cref="ToCelsiusHundredths"/>);
/// <see cref="CelsiusSixteenths"/> keeps the chip's own steps; <see cref="Celsius"/> is a <c>double</c>, worked out when
/// read. <see cref="Sleep"/> shuts the chip down (0.1 µA) and <see cref="Wake"/> starts it again.
/// </para>
/// <para>
/// A struct of 6 bytes and no heap: up to eight on a bus. Keep it in a local or a static field that is not
/// <c>readonly</c>. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said
/// false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails leaves the temperature as it was.
/// <see cref="Open"/> waits up to 313 ms, so an interrupt handler cannot call it; <see cref="Read"/>
/// does not wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToCelsiusSixteenths"/> and
/// <see cref="ToCelsiusHundredths"/> run on .NET too.
/// </para>
/// </remarks>
public struct Mcp9808
{
    /// <summary>The address of an MCP9808 whose A0, A1 and A2 are low; up to 0x1F with them high.</summary>
    public const int Address = 0x18;

    // the registers (datasheet section 5.1, the register summary)
    private const int ConfigurationRegister = 0x01;
    private const int AmbientRegister = 0x05;
    private const int ManufacturerRegister = 0x06;
    private const int ResolutionRegister = 0x08;

    private const int Microchip = 0x0054;      // the manufacturer's id
    private const int Shutdown = 0x0100;       // CONFIG's SHDN

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private byte _resolution;
    private short _sixteenths;

    /// <summary>
    /// The MCP9808 at <paramref name="address"/> (0x18 to 0x1F) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mcp9808(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The MCP9808 on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low
    /// (the datasheet's address byte: 0011 A2 A1 A0): <c>new Mcp9808(bus: 0, AddressPins.A0 | AddressPins.A2)</c>.
    /// Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mcp9808(int bus, AddressPins pins)
        : this(bus, Address | ((int)pins & 7))
    {
    }

    /// <summary>
    /// Checks the manufacturer's id, sets <paramref name="resolution"/> (a sixteenth of a degree, the chip's own default,
    /// unless said), starts the chip converting and waits for its first temperature. True when an MCP9808 answered; false
    /// when nothing answers or another chip does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open(Mcp9808Resolution resolution = Mcp9808Resolution.Sixteenth)
    {
        _open = false;
        _resolution = (byte)((int)resolution & 3);
        if (!I2cRegisters.ReadWord(_bus, _address, ManufacturerRegister, out var id) || id != Microchip
            || !I2cRegisters.Write(_bus, _address, ResolutionRegister, _resolution)
            || !I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, 0))
        {
            return false;
        }

        // one conversion, and a quarter more: its time is a typical one
        var conversion = ConversionMilliseconds(resolution);
        Timing.DelayMilliseconds(conversion + ((conversion + 3) >> 2));
        _open = true;
        return true;
    }

    /// <summary>
    /// Reads the latest temperature. True when it did; false before <see cref="Open"/> or when the chip does not answer,
    /// and then the temperature stays as it was.
    /// </summary>
    public bool Read()
    {
        if (!_open || !I2cRegisters.ReadWord(_bus, _address, AmbientRegister, out var ambient))
        {
            return false;
        }

        _sixteenths = (short)ToCelsiusSixteenths(ambient);
        return true;
    }

    /// <summary>Shuts the chip down (SHDN): it stops converting and draws 0.1 µA. True when it took it; false before <see cref="Open"/>.</summary>
    public readonly bool Sleep() => _open && I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, Shutdown);

    /// <summary>
    /// Starts the chip converting again; its first temperature comes one conversion later (up to 250 ms). True when it
    /// took it; false before <see cref="Open"/>.
    /// </summary>
    public readonly bool Wake() => _open && I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, 0);

    /// <summary>The resolution <see cref="Open"/> set.</summary>
    public readonly Mcp9808Resolution Resolution => (Mcp9808Resolution)_resolution;

    /// <summary>The temperature the last <see cref="Read"/> read, in sixteenths of a degree Celsius: 394 is 24.625 °C.</summary>
    public readonly int CelsiusSixteenths => _sixteenths;

    /// <summary>The temperature the last <see cref="Read"/> read, in hundredths of a degree Celsius, cut toward 0: 2462 is 24.62 °C.</summary>
    public readonly int CelsiusHundredths => ToCelsiusHundredths(_sixteenths);

    /// <summary>The temperature, in degrees Celsius: the sixteenths / 16.</summary>
    public readonly double Celsius => _sixteenths / 16.0;

    /// <summary>
    /// The T_A register's value in sixteenths of a degree: bits 12 to 0 as a 13-bit two's complement, the alert flags
    /// (bits 15 to 13) dropped. 0xC194 is 404 (25.25 °C, the datasheet's figure 5-5); 0x1FF0 is -16 (-1 °C).
    /// </summary>
    public static int ToCelsiusSixteenths(int register) => (short)(register << 3) >> 3;

    /// <summary>Sixteenths of a degree in hundredths, cut toward 0: 392 is 2450, 394 is 2462, -16 is -100.</summary>
    public static int ToCelsiusHundredths(int sixteenths) => sixteenths * 25 / 4;

    /// <summary>
    /// How long a conversion takes at <paramref name="resolution"/>, in milliseconds (the datasheet's t_CONV, typical): 30,
    /// 65, 130 or 250.
    /// </summary>
    public static int ConversionMilliseconds(Mcp9808Resolution resolution) => ((int)resolution & 3) switch
    {
        0 => 30,
        1 => 65,
        2 => 130,
        _ => 250,
    };
}

/// <summary>The MCP9808's resolutions (Microchip's datasheet, DS20005095B, the resolution register).</summary>
public enum Mcp9808Resolution
{
    /// <summary>0.5 °C, a conversion every 30 ms.</summary>
    Half = 0,

    /// <summary>0.25 °C, every 65 ms.</summary>
    Quarter = 1,

    /// <summary>0.125 °C, every 130 ms.</summary>
    Eighth = 2,

    /// <summary>0.0625 °C, every 250 ms: the chip's default.</summary>
    Sixteenth = 3,
}
