using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The chip's pins as a part's logic reaches them: outputs, inputs with the pull-up, levels and waits. A part that
/// drives its chip bit by bit on plain pins (<see cref="Ds1302"/>'s 3-wire bus) or lights LEDs one group after another
/// (<see cref="SevenSegmentDigits"/>, <see cref="LedMatrix"/>) takes the pins as a type argument (<c>where TPins :
/// struct, IPins</c>), so ChipSharp calls the struct's methods directly, with no heap: <see cref="BoardPins"/> on a
/// chip, or on .NET (in tests) fake pins that record each change and answer as the part's chip would.
/// </summary>
public interface IPins
{
    /// <summary>Makes <paramref name="pin"/> an output, at the level last written to it (<see cref="Pin.Output"/>).</summary>
    void Output(int pin);

    /// <summary>
    /// Lets go of <paramref name="pin"/>: an input with the chip's pull-up (<see cref="Pin.Release"/>), so it reads high
    /// unless something drives it low.
    /// </summary>
    void Release(int pin);

    /// <summary>Drives <paramref name="pin"/> high or low; on a pin that is not an output, the level <see cref="Output"/> starts it at.</summary>
    void Write(int pin, bool high);

    /// <summary>True when <paramref name="pin"/> is high.</summary>
    bool Read(int pin);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>
/// The board's own pins, through <see cref="Pin"/> and <see cref="Timing.DelayMicroseconds"/>: what
/// <see cref="Ds1302"/>, <see cref="SevenSegmentDigits"/> and <see cref="LedMatrix"/> drive on a chip.
/// </summary>
/// <remarks>
/// A struct with no fields of its own (C# gives it one byte), so <c>default</c> is the board's pins. A pin the chip does
/// not have is ignored, as <see cref="Pin"/> ignores it. Nothing allocates. On .NET itself its methods reach
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct BoardPins : IPins
{
    /// <summary><see cref="Pin.Output"/>.</summary>
    public void Output(int pin) => Pin.Output(pin);

    /// <summary><see cref="Pin.Release"/>: an input with the chip's pull-up.</summary>
    public void Release(int pin) => Pin.Release(pin);

    /// <summary><see cref="Pin.Write"/>.</summary>
    public void Write(int pin, bool high) => Pin.Write(pin, high);

    /// <summary><see cref="Pin.Read"/>.</summary>
    public bool Read(int pin) => Pin.Read(pin);

    /// <summary><see cref="Timing.DelayMicroseconds"/>.</summary>
    public void Wait(int microseconds) => Timing.DelayMicroseconds(microseconds);
}
