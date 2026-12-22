using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An MCP23017 I/O expander on an I2C bus: sixteen more pins, GPA0 to GPA7 (pins 0 to 7 here) and GPB0 to GPB7 (8 to
/// 15), each an input (with a pull-up if asked) or a push-pull output, at 0x20 to 0x27 as its A2, A1 and A0 pins
/// choose. Make one, <see cref="I2c.Open"/> the bus, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var pins = new Mcp23017(bus: 0);              // A0 to A2 to GND
/// pins.Open();                                // every pin an input, as at power-on
/// pins.Output(0);                             // GPA0 an output, low
/// pins.Write(0, true);                        // GPA0 high
/// pins.Input(8, pullUp: true);                // GPB0 an input, pulled up: a button to GND reads false
/// bool released = pins.Read(8);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it drives it, as Microchip's datasheet (MCP23017/MCP23S17, DS20001952C, table 3-3 and section 3.5) has it, with
/// its registers as at power-on (IOCON.BANK 0): each register of port A followed by port B's, IODIR (0x00, 0x01; 1 an
/// input), IPOL (0x02), GPINTEN (0x04), DEFVAL (0x06), INTCON (0x08), IOCON (0x0A, also 0x0B), GPPU (0x0C, the 100
/// kOhm pull-ups), INTF (0x0E), INTCAP (0x10), GPIO (0x12, the pins' levels) and OLAT (0x14, the outputs' latches); the
/// register pointer goes up after each byte (IOCON.SEQOP 0), so a write of a register and its port B's is one
/// transfer. A pin's register is the port A one + 0 or + 1 (<see cref="Register"/>), its bit 1 &lt;&lt; (pin &amp; 7)
/// (<see cref="Bit"/>). <see cref="Open"/> writes IOCON 0, then from IODIR to GPPU every pin an input, no pull-up, no
/// inverted input, no interrupt, and OLAT 0. The outputs are written to OLAT, the pins read from GPIO.
/// </para>
/// <para>
/// GPA7 and GPB7 (pins 7 and 15) are outputs only on the chips made since that revision of the datasheet (2022): an
/// input there can corrupt SDA. <see cref="Input"/> refuses them (false); they are still inputs after
/// <see cref="Open"/>, as at power-on, so make them outputs or leave them unconnected. RESET must be high (the modules
/// pull it up); the bus takes up to 1.7 MHz, so 100 or 400 kHz.
/// </para>
/// <para>
/// <see cref="WatchChanges"/> makes the pins given interrupt on any change (GPINTEN, INTCON 0: against their last level)
/// with INTA and INTB as one (IOCON.MIRROR), active low, push-pull: watch INTA with <see cref="Pin.WatchFalling"/> and
/// call <see cref="Changed"/> in <c>Main</c>, which reads INTF (the pins that changed) and INTCAP (their levels then),
/// which lets INTA go high again.
/// </para>
/// <para>
/// A struct of 8 bytes, no heap: several at once, on a chip without a heap too. It keeps what it last wrote of IODIR,
/// OLAT and GPPU, so that a method changes one pin and leaves the others: keep it in one place (a local, or a static
/// field that is not readonly) and pass it with <c>ref</c>, as a copy keeps its own. Nothing waits, so an interrupt
/// handler can call it; nothing allocates; nothing stops the program: a transfer says false when nothing answers (-1
/// for the reads that give a number), a pin outside 0 to 15 is ignored (false), and an expander made with
/// <c>default</c> (no address) answers nothing. 0x20 to 0x27 are the PCF8574's addresses too.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="Register"/>, <see cref="Bit"/> and <see cref="With"/> (each of the 16
/// pins' registers and bits) against table 3-3; and <c>chipsharp check</c> passes it, with no heap, in a program for
/// the Uno (on the PC too). Builds, sizes and runs on each chip, in the simulators and on boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>: ChipSharp compiles what a program calls of it
/// with the program. <see cref="Register"/>, <see cref="Bit"/> and <see cref="With"/> run on .NET too; the rest
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Mcp23017
{
    // the port A registers (IOCON.BANK 0); port B's are the next ones
    private const int Direction = 0x00;        // IODIR: 1 an input
    private const int InterruptEnable = 0x04;  // GPINTEN
    private const int InterruptControl = 0x08; // INTCON: 0 against the pin's last level
    private const int Configuration = 0x0A;    // IOCON
    private const int PullUp = 0x0C;           // GPPU
    private const int InterruptFlags = 0x0E;   // INTF, then INTCAP at 0x10
    private const int Levels = 0x12;           // GPIO
    private const int Latch = 0x14;            // OLAT

    private const int Mirror = 0x40;           // IOCON.MIRROR: INTA and INTB as one

    private const int FirstAddress = 0x20;     // A2, A1 and A0 low (datasheet section 3.3.1)

    private readonly byte _bus;
    private readonly byte _address;            // 0 (made with default): no expander
    private ushort _direction;                 // IODIR as last written, port B in bits 8 to 15
    private ushort _latch;                     // OLAT
    private ushort _pullUp;                    // GPPU

    /// <summary>
    /// An MCP23017 at <paramref name="address"/> (0x20 to 0x27) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// has set up. It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Mcp23017(int bus, int address = 0x20)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _direction = 0xFFFF;
        _latch = 0;
        _pullUp = 0;
    }

    /// <summary>
    /// The MCP23017 on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low:
    /// <c>new Mcp23017(bus: 0, AddressPins.A0 | AddressPins.A1)</c> for A0 and A1 high, A2 low (Microchip's datasheet,
    /// DS20001952C, section 3.3.1: 0100 A2 A1 A0). It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Mcp23017(int bus, AddressPins pins)
        : this(bus, FirstAddress | ((int)pins & 7))
    {
    }

    /// <summary>
    /// Sets the chip up as at power-on: IOCON 0; every pin an input with no pull-up, no inverted input and no interrupt;
    /// the outputs' latches 0. True when it answered; false when nothing answers.
    /// </summary>
    public bool Open()
    {
        _direction = 0xFFFF;
        _latch = 0;
        _pullUp = 0;

        // IOCON first, so that the pointer goes up through the rest: IODIRA 0xFF, IODIRB 0xFF, then 0 from IPOLA to GPPUB
        Span<byte> registers = stackalloc byte[15];
        registers.Clear();
        registers[0] = Configuration;
        if (!Send(registers[..2]))
        {
            return false;
        }

        registers[0] = Direction;
        registers[1] = 0xFF;
        registers[2] = 0xFF;
        return Send(registers) && WritePair(Latch, 0);
    }

    /// <summary>
    /// Makes <paramref name="pin"/> (0 to 15) an output, at the level last written to it (low at first). True when the
    /// chip took it; false for a pin outside 0 to 15 or when nothing answers.
    /// </summary>
    public bool Output(int pin)
    {
        if ((uint)pin > 15)
        {
            return false;
        }

        _direction = With(_direction, pin, false);
        return WriteOne(Direction, pin, _direction);
    }

    /// <summary>
    /// Makes <paramref name="pin"/> (0 to 15, but 7 and 15) an input, with its 100 kOhm pull-up when
    /// <paramref name="pullUp"/>. True when the chip took it; false for 7 and 15 (outputs only on today's chips), a pin
    /// outside 0 to 15, or when nothing answers.
    /// </summary>
    public bool Input(int pin, bool pullUp = false)
    {
        if ((uint)pin > 15 || (pin & 7) == 7)
        {
            return false;
        }

        _pullUp = With(_pullUp, pin, pullUp);
        _direction = With(_direction, pin, true);
        return WriteOne(PullUp, pin, _pullUp) && WriteOne(Direction, pin, _direction);
    }

    /// <summary>
    /// Drives <paramref name="pin"/> (0 to 15) high or low (its latch, which an input keeps until it is an output). True
    /// when the chip took it; false for a pin outside 0 to 15 or when nothing answers.
    /// </summary>
    public bool Write(int pin, bool high)
    {
        if ((uint)pin > 15)
        {
            return false;
        }

        _latch = With(_latch, pin, high);
        return WriteOne(Latch, pin, _latch);
    }

    /// <summary>Whether <paramref name="pin"/> (0 to 15) is high; false for any other pin, or when nothing answers.</summary>
    public readonly bool Read(int pin)
    {
        if ((uint)pin > 15)
        {
            return false;
        }

        Span<byte> level = stackalloc byte[1];
        return ReadFrom(Register(Levels, pin), level) && (level[0] & Bit(pin)) != 0;
    }

    /// <summary>
    /// Writes all sixteen latches at once, <paramref name="value"/>'s bit 0 for GPA0 to bit 15 for GPB7 (the outputs
    /// show theirs). True when the chip took them.
    /// </summary>
    public bool WritePorts(ushort value)
    {
        _latch = value;
        return WritePair(Latch, value);
    }

    /// <summary>All sixteen pins' levels, bit 0 for GPA0 to bit 15 for GPB7; -1 when nothing answers.</summary>
    public readonly int ReadPorts()
    {
        Span<byte> levels = stackalloc byte[2];
        return ReadFrom(Levels, levels) ? levels[0] | (levels[1] << 8) : -1;
    }

    /// <summary>
    /// Makes the pins whose bits are set in <paramref name="pins"/> (bit 0 for GPA0 to bit 15 for GPB7) interrupt on any
    /// change, the others not, with INTA and INTB as one, active low. True when the chip took it.
    /// </summary>
    public readonly bool WatchChanges(ushort pins)
    {
        Span<byte> mirror = stackalloc byte[2];
        mirror[0] = Configuration;
        mirror[1] = Mirror;
        return WritePair(InterruptControl, 0) && Send(mirror) && WritePair(InterruptEnable, pins);
    }

    /// <summary>
    /// The pins that changed since the last call (INTF, bit 0 for GPA0 to bit 15 for GPB7; 0 for none); it reads their
    /// levels then (INTCAP) too, which lets INTA go high again. -1 when nothing answers.
    /// </summary>
    public readonly int Changed()
    {
        Span<byte> flags = stackalloc byte[4];
        return ReadFrom(InterruptFlags, flags) ? flags[0] | (flags[1] << 8) : -1;
    }

    /// <summary>
    /// The register of <paramref name="pin"/> (0 to 15) whose port A register is <paramref name="portA"/> (IOCON.BANK
    /// 0): <paramref name="portA"/> for pins 0 to 7, the next one for 8 to 15 (GPIOA 0x12 and GPIOB 0x13).
    /// </summary>
    public static int Register(int portA, int pin) => portA + ((pin >> 3) & 1);

    /// <summary>The bit of <paramref name="pin"/> (0 to 15) in its port's register: 1 &lt;&lt; (pin &amp; 7).</summary>
    public static int Bit(int pin) => 1 << (pin & 7);

    /// <summary>
    /// <paramref name="value"/> (both ports, port B in bits 8 to 15) with the bit of <paramref name="pin"/> (0 to 15)
    /// set when <paramref name="set"/>, clear when not; as it is for any other pin.
    /// </summary>
    public static ushort With(ushort value, int pin, bool set)
    {
        if ((uint)pin > 15)
        {
            return value;
        }

        var bit = 1 << pin;
        return (ushort)(set ? value | bit : value & ~bit);
    }

    /// <summary>Writes the byte of <paramref name="pin"/>'s port of <paramref name="value"/> to its register of <paramref name="portA"/>.</summary>
    private readonly bool WriteOne(int portA, int pin, ushort value)
    {
        Span<byte> register = stackalloc byte[2];
        register[0] = (byte)Register(portA, pin);
        register[1] = (byte)(pin < 8 ? value : value >> 8);
        return Send(register);
    }

    /// <summary>Writes <paramref name="value"/> to the register <paramref name="portA"/> (its low byte) and the next (its high byte).</summary>
    private readonly bool WritePair(int portA, int value)
    {
        Span<byte> registers = stackalloc byte[3];
        registers[0] = (byte)portA;
        registers[1] = (byte)value;
        registers[2] = (byte)(value >> 8);
        return Send(registers);
    }

    private readonly bool Send(ReadOnlySpan<byte> bytes) => _address != 0 && I2c.Write(_bus, _address, bytes);

    private readonly bool ReadFrom(int register, Span<byte> values)
    {
        if (_address == 0)
        {
            return false;
        }

        Span<byte> pointer = stackalloc byte[1];
        pointer[0] = (byte)register;
        return I2c.WriteRead(_bus, _address, pointer, values);
    }
}
