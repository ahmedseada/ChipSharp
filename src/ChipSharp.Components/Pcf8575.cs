using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A PCF8575 I/O expander on an I2C bus: sixteen more pins (P00 to P07 and P10 to P17, here 0 to 15), outputs or inputs,
/// at 0x20 to 0x27 as its A2, A1 and A0 pins choose: the <see cref="Pcf8574"/>'s sixteen-pin sibling, driven the same way.
/// Make one, <see cref="I2c.Open"/> the bus, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var port = new Pcf8575(bus: 0);                 // or new Pcf8575(bus: 0, AddressPins.A0)
/// port.Open();                                    // every pin high: all inputs
/// port.Write(0, false);                           // P00 low: an LED from 3.3 V lights
/// bool button = !port.Read(15);                   // P17 an input, pulled low by a button to GND
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it works, as TI's datasheet ("PCF8575 Remote 16-Bit I2C and SMBus Low-Power I/O Expander With Interrupt Output",
/// SCPS121I) has it, its "Detailed Description": a write is two bytes, P07 to P00 (bit 0 for P00) then P17 to P10, and
/// sets all sixteen pins; a read is two bytes in the same order, the pins' levels. Its pins are quasi-bidirectional, as
/// the PCF8574's: a 0 drives the pin low (and sinks up to 25 mA), a 1 only pulls it up weakly, so a pin written 1 is an
/// input too; it powers up with every pin 1. <see cref="Open"/> writes 0xFFFF; the pins it drives low are those it writes
/// 0 later. Its INT pin (open drain) goes low when an input changes, until the next read. Its bus: up to 400 kHz.
/// </para>
/// <para>
/// A struct of 4 bytes, no heap: several at once (0x20 to 0x27 are the PCF8574's and the MCP23017's too). It keeps what
/// it last wrote (<see cref="Outputs"/>), so that <see cref="Write(int, bool)"/> changes one pin and leaves the others:
/// keep it in one place and pass it with <c>ref</c>. Nothing waits, so an interrupt handler can call it; nothing
/// allocates; nothing stops the program: a transfer says false (a read -1) when nothing answers, a pin outside 0 to 15 is
/// ignored, and an expander made with <c>default</c> (no address) answers nothing.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.Read"/>. <see cref="With"/> and <see cref="Bit"/> run on .NET
/// too.
/// </para>
/// </remarks>
public struct Pcf8575
{
    /// <summary>The address of a PCF8575 whose A0, A1 and A2 are low; up to 0x27 with them high.</summary>
    public const int Address = 0x20;

    private readonly byte _bus;
    private readonly byte _address;            // 0 (made with default): no expander
    private ushort _outputs;                   // what was last written

    /// <summary>
    /// A PCF8575 at <paramref name="address"/> (0x20 to 0x27) on <paramref name="bus"/>, which <see cref="I2c.Open"/> has
    /// set up. It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pcf8575(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _outputs = 0xFFFF;
    }

    /// <summary>
    /// The PCF8575 on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low (TI's
    /// datasheet, the address reference: 0100 A2 A1 A0): <c>new Pcf8575(bus: 0, AddressPins.A0)</c>. It only keeps them:
    /// <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pcf8575(int bus, AddressPins pins)
        : this(bus, Address | ((int)pins & 7))
    {
    }

    /// <summary>What was last written: bit 0 for P00 to bit 15 for P17, 1 for a pin high or an input (0xFFFF before any).</summary>
    public readonly ushort Outputs => _outputs;

    /// <summary>Writes every pin high (an input, as at power-on). True when the chip answered; false when nothing answers.</summary>
    public bool Open() => Write(0xFFFF);

    /// <summary>
    /// Sets the sixteen pins to <paramref name="value"/>, bit 0 for P00 to bit 15 for P17: a 0 drives the pin low, a 1 lets
    /// it up (an input). True when the chip took it.
    /// </summary>
    public bool Write(ushort value)
    {
        _outputs = value;
        return _address != 0 && I2c.Write(_bus, _address, stackalloc byte[] { (byte)value, (byte)(value >> 8) });
    }

    /// <summary>
    /// Drives <paramref name="pin"/> (0 to 15) low, or lets it up, the others as last written. True when the chip took it;
    /// false for a pin outside 0 to 15 or when nothing answers.
    /// </summary>
    public bool Write(int pin, bool high) => (uint)pin < 16 && Write(With(_outputs, pin, high));

    /// <summary>The sixteen pins' levels, bit 0 for P00 to bit 15 for P17; -1 when nothing answers.</summary>
    public readonly int Read()
    {
        if (_address == 0)
        {
            return -1;
        }

        Span<byte> two = stackalloc byte[2];
        return I2c.Read(_bus, _address, two) ? two[1] << 8 | two[0] : -1;
    }

    /// <summary>Whether <paramref name="pin"/> (0 to 15) is high; false for any other pin, or when nothing answers.</summary>
    public readonly bool Read(int pin)
    {
        var levels = Read();
        return levels >= 0 && Bit(levels, pin);
    }

    /// <summary>
    /// <paramref name="value"/> with the bit of <paramref name="pin"/> (0 to 15) set when <paramref name="high"/>, clear when
    /// not; as it is for any other pin.
    /// </summary>
    public static ushort With(ushort value, int pin, bool high)
    {
        if ((uint)pin > 15)
        {
            return value;
        }

        var bit = 1 << pin;
        return (ushort)(high ? value | bit : value & ~bit);
    }

    /// <summary>Whether the bit of <paramref name="pin"/> (0 to 15) is set in <paramref name="levels"/>; false for any other pin.</summary>
    public static bool Bit(int levels, int pin) => (uint)pin < 16 && ((levels >> pin) & 1) != 0;
}
