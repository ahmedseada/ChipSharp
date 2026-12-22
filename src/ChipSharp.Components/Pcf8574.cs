using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A PCF8574 (or PCF8574A) I/O expander on an I2C bus: eight more pins (P0 to P7), outputs or inputs, at 0x20 to 0x27
/// (the PCF8574A at 0x38 to 0x3F) as its A2, A1 and A0 pins choose; the chip on most LCD backpacks too. Make one,
/// <see cref="I2c.Open"/> the bus, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
/// var port = new Pcf8574(bus: 0);               // A0 to A2 to GND
/// port.Open();                                // every pin high: all inputs
/// port.Write(0, false);                       // P0 low: an LED from 3.3 V lights
/// bool button = !port.Read(7);                // P7 an input, pulled low by a button to GND
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it works, as NXP's datasheet (PCF8574/PCF8574A, rev. 5, sections 7.1 and 8) has it: a byte written sets all
/// eight pins at once, bit 0 for P0 to bit 7 for P7, and a byte read gives their levels. Its pins are
/// quasi-bidirectional: a 0 drives the pin low and sinks up to 25 mA (an LED from VDD through a resistor lights); a 1
/// only pulls it up, weakly (about 100 uA), so a pin written 1 is an input too, which a button or another chip can pull
/// low. It powers up with every pin 1. So an input is a pin left high: <see cref="Open"/> writes 0xFF, and the pins it
/// drives low are those it writes 0 later. Its INT pin (open drain) goes low when an input changes, until the next read
/// or write: watch it with <see cref="Pin.WatchFalling"/> and read the port in <c>Main</c>. Its bus: 100 kHz at most.
/// </para>
/// <para>
/// A struct of 3 bytes, no heap: several at once, on a chip without a heap too. It keeps the byte it last wrote
/// (<see cref="Outputs"/>), so that <see cref="Write(int, bool)"/> changes one pin and leaves the others: keep it in one
/// place (a local, or a static field that is not readonly) and pass it with <c>ref</c>, as a copy keeps its own. Nothing
/// waits, so an interrupt handler can call it; nothing allocates; nothing stops the program: a transfer says false
/// when nothing answers, a pin outside 0 to 7 is ignored, and an expander made with <c>default</c> (no address) answers
/// nothing. 0x20 to 0x27 are the MCP23017's too, and 0x27 and 0x3F the LCD backpacks' (which <see cref="Lcd"/> drives).
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="With"/> and <see cref="Bit"/> (each pin's bit in the byte) against
/// the datasheet; and <c>chipsharp check</c> passes it, with no heap, in a program for the Uno (on the PC too). Its
/// flash on each chip: the table in docs/components/i2c-spi-parts.md. Runs on each chip, in the simulators and on
/// boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.Read"/>: ChipSharp compiles what a program calls of it with
/// the program. <see cref="With"/> and <see cref="Bit"/> run on .NET too; the rest reaches ChipSharp.Hardware, which
/// throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Pcf8574
{
    private readonly byte _bus;
    private readonly byte _address;            // 0 (made with default): no expander
    private byte _outputs;                     // the byte last written

    /// <summary>
    /// A PCF8574 at <paramref name="address"/> (0x20 to 0x27; 0x38 to 0x3F for a PCF8574A) on <paramref name="bus"/>,
    /// which <see cref="I2c.Open"/> has set up. It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pcf8574(int bus, int address = 0x20)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _outputs = 0xFF;
    }

    /// <summary>
    /// The PCF8574 (a PCF8574A when <paramref name="chip"/> says so) on <paramref name="bus"/> whose address pins
    /// <paramref name="pins"/> names as high, the others low: <c>new Pcf8574(bus: 0, AddressPins.A0)</c> for A0 high and
    /// A1, A2 low. It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pcf8574(int bus, AddressPins pins, Pcf8574Chip chip = Pcf8574Chip.Pcf8574)
        : this(bus, (int)chip | ((int)pins & 7))
    {
    }

    /// <summary>The byte last written: bit 0 for P0 to bit 7 for P7, 1 for a pin high or an input (0xFF before any).</summary>
    public readonly byte Outputs => _outputs;

    /// <summary>
    /// Writes 0xFF, every pin high (an input, as at power-on). True when the chip answered; false when nothing answers.
    /// </summary>
    public bool Open() => Write(0xFF);

    /// <summary>
    /// Sets the eight pins to <paramref name="value"/>, bit 0 for P0 to bit 7 for P7: a 0 drives the pin low, a 1 lets it
    /// up (an input). True when the chip took it.
    /// </summary>
    public bool Write(byte value)
    {
        _outputs = value;
        if (_address == 0)
        {
            return false;
        }

        return I2c.Write(_bus, _address, stackalloc byte[] { value });
    }

    /// <summary>
    /// Drives <paramref name="pin"/> (0 to 7) low, or lets it up (<paramref name="high"/>: high, or an input), the others
    /// as last written. True when the chip took it; false for a pin outside 0 to 7 or when nothing answers.
    /// </summary>
    public bool Write(int pin, bool high) => (uint)pin < 8 && Write(With(_outputs, pin, high));

    /// <summary>The eight pins' levels, bit 0 for P0 to bit 7 for P7; -1 when nothing answers.</summary>
    public readonly int Read()
    {
        if (_address == 0)
        {
            return -1;
        }

        Span<byte> one = stackalloc byte[1];
        return I2c.Read(_bus, _address, one) ? one[0] : -1;
    }

    /// <summary>Whether <paramref name="pin"/> (0 to 7) is high; false for any other pin, or when nothing answers.</summary>
    public readonly bool Read(int pin)
    {
        var levels = Read();
        return levels >= 0 && Bit(levels, pin);
    }

    /// <summary>
    /// <paramref name="value"/> with the bit of <paramref name="pin"/> (0 to 7) set when <paramref name="high"/>, clear
    /// when not; as it is for any other pin.
    /// </summary>
    public static byte With(byte value, int pin, bool high)
    {
        if ((uint)pin > 7)
        {
            return value;
        }

        var bit = 1 << pin;
        return (byte)(high ? value | bit : value & ~bit);
    }

    /// <summary>Whether the bit of <paramref name="pin"/> (0 to 7) is set in <paramref name="levels"/>; false for any other pin.</summary>
    public static bool Bit(int levels, int pin) => (uint)pin < 8 && ((levels >> pin) & 1) != 0;
}

/// <summary>
/// Which of the two chips a <see cref="Pcf8574"/> is: they differ only in their addresses. Each value is the chip's
/// first address, with A0, A1 and A2 low (NXP's PCF8574/PCF8574A datasheet, rev. 5, "Device address": 0100 A2 A1 A0 for
/// the PCF8574, 0111 A2 A1 A0 for the PCF8574A).
/// </summary>
public enum Pcf8574Chip
{
    /// <summary>The PCF8574 (or PCF8574T): addresses 32 to 39, which modules write 0x20 to 0x27.</summary>
    Pcf8574 = 0x20,

    /// <summary>The PCF8574A (or PCF8574AT): addresses 56 to 63, which modules write 0x38 to 0x3F.</summary>
    Pcf8574A = 0x38,
}
