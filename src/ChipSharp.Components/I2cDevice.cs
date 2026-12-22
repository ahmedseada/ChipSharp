using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A chip on an I2C bus as a part's logic reaches it: transfers to and from its address, the one pin of its own it has
/// besides (the TCA9548A's RESET), and waits. <see cref="I2cDevice"/> is the real one; a part's core
/// (<see cref="I2cMuxCore{TDevice}"/>) takes the device as a type argument (<c>where TDevice : struct, II2cDevice</c>), so
/// ChipSharp calls the struct's methods directly, with no heap, and a test on .NET gives the same core a fake chip instead.
/// </summary>
public interface II2cDevice
{
    /// <summary>
    /// Sends <paramref name="bytes"/> to the chip, from a start to a stop (<see cref="I2c.Write"/>). True when the chip
    /// answered its address and took every byte.
    /// </summary>
    bool Write(params ReadOnlySpan<byte> bytes);

    /// <summary>
    /// Reads as many bytes as <paramref name="bytes"/> holds from the chip (<see cref="I2c.Read"/>). True when the chip
    /// answered; then every byte is the chip's.
    /// </summary>
    bool Read(Span<byte> bytes);

    /// <summary>Sets the chip's own pin (the TCA9548A's RESET) high or low; nothing when it has none.</summary>
    void Enable(bool high);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>
/// A chip on an I2C bus of the board, through <see cref="I2c"/> and <see cref="Pin"/>: its bus, its 7-bit address, and an
/// optional pin of its own (the TCA9548A's active-low RESET). <see cref="I2c.Open"/> the bus first; then a part made with
/// its address (<c>new I2cMux(bus: 0, address: 0x70)</c>) makes one of these.
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var chip = new I2cDevice(bus: 0, address: 112, pin: 6);      // pin 6 an output, high
/// bool answered = chip.Write(1);                               // the bytes themselves, on the stack
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A readonly struct of 3 bytes: the bus, the address, and the pin + 1, so that one made with <c>default</c> has none
/// and is no chip: an address of 0 (or above 127) makes one whose transfers say false and touch no bus, and whose waits
/// do nothing. The pin, when there is one, is written high before it is made an output, so it never drives low for a
/// moment (a RESET is held off). Nothing allocates, nothing stops the program.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.Read"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>; on .NET itself those reach ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct I2cDevice : II2cDevice
{
    private readonly byte _bus;
    private readonly byte _address;            // 0 (made with default): no chip
    private readonly byte _pin;                // the chip's own pin + 1; 0: none

    /// <summary>
    /// The chip at <paramref name="address"/> (1 to 127) on the I2C <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// has set up, and its own pin, if one is wired, on <paramref name="pin"/> (made an output, high; -1 for none).
    /// </summary>
    public I2cDevice(int bus, int address, int pin = -1)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        if (_pin != 0)
        {
            Pin.Write(pin, true);
            Pin.Output(pin);
        }
    }

    /// <summary>Sends <paramref name="bytes"/>, from a start to a stop; false, and nothing sent, from one with no address.</summary>
    public bool Write(params ReadOnlySpan<byte> bytes) => _address != 0 && I2c.Write(_bus, _address, bytes);

    /// <summary>Reads <paramref name="bytes"/>; false, and nothing read, from one with no address.</summary>
    public bool Read(Span<byte> bytes) => _address != 0 && I2c.Read(_bus, _address, bytes);

    /// <summary>Sets the chip's own pin high or low; nothing when it has none.</summary>
    public void Enable(bool high)
    {
        if (_pin != 0)
        {
            Pin.Write(_pin - 1, high);
        }
    }

    /// <summary>Waits at least <paramref name="microseconds"/> (<see cref="Timing.DelayMicroseconds"/>); nothing for one with no address.</summary>
    public void Wait(int microseconds)
    {
        if (_address != 0)
        {
            Timing.DelayMicroseconds(microseconds);
        }
    }
}
