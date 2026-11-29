namespace ChipSharp.Components;

/// <summary>
/// A 1-Wire bus as the parts on it see it: the reset and its presence pulse, and the time slots that write and read a
/// bit. A struct implements it, and code over it takes the bus as a type argument (<c>where TBus : struct,
/// IOneWireBus</c>), so ChipSharp calls the struct's methods directly, with no heap: <see cref="OneWire"/> on a chip, or
/// on .NET (in tests) a bus of simulated devices.
/// </summary>
public interface IOneWireBus
{
    /// <summary>The reset: true when at least one device answered it with its presence pulse.</summary>
    bool Reset();

    /// <summary>Writes one bit in its own time slot.</summary>
    void WriteBit(bool bit);

    /// <summary>Reads one bit in its own time slot: true for a 1 (no device held the line low).</summary>
    bool ReadBit();

    /// <summary>Writes a byte, least significant bit first.</summary>
    void Write(byte value);

    /// <summary>Reads a byte, least significant bit first.</summary>
    byte Read();
}
