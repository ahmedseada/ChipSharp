using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The board's pins, analog inputs and waits as a select-pin multiplexer's logic reaches them: outputs for the select
/// and enable pins, and the common pin as a digital input, an output or an analog input. <see cref="MuxPins"/> is the
/// real one; <see cref="AnalogMuxCore{TPins}"/> takes the pins as a type argument (<c>where TPins : struct,
/// IMuxPins</c>), so ChipSharp calls the struct's methods directly, with no heap, and a test on .NET gives the same core
/// fake pins with a model of the chip behind them.
/// </summary>
public interface IMuxPins
{
    /// <summary>Makes <paramref name="pin"/> an output, at the level last written to it (<see cref="Pin.Output"/>).</summary>
    void Output(int pin);

    /// <summary>Makes <paramref name="pin"/> a digital input with no pull (<see cref="Pin.Input(int)"/>).</summary>
    void Input(int pin);

    /// <summary>Drives <paramref name="pin"/> high or low; on a pin that is not an output, the level <see cref="Output"/> starts it at.</summary>
    void Write(int pin, bool high);

    /// <summary>True when <paramref name="pin"/> is high.</summary>
    bool Read(int pin);

    /// <summary>Makes <paramref name="pin"/> an analog input (<see cref="Adc.Input"/>).</summary>
    void AnalogInput(int pin);

    /// <summary>The ADC's reading of <paramref name="pin"/> (<see cref="Adc.Read"/>): 0 to 1023 on the Uno, 0 to 4095 on the Pico.</summary>
    int AnalogRead(int pin);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>
/// The board's own pins, through <see cref="Pin"/>, <see cref="Adc"/> and <see cref="Timing.DelayMicroseconds"/>: what
/// <see cref="AnalogMux"/> drives on a chip.
/// </summary>
/// <remarks>
/// A struct with no fields of its own (C# gives it one byte), so <c>default</c> is the board's pins. Nothing allocates.
/// On .NET itself its methods reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct MuxPins : IMuxPins
{
    /// <summary><see cref="Pin.Output"/>.</summary>
    public void Output(int pin) => Pin.Output(pin);

    /// <summary><see cref="Pin.Input(int)"/>: no pull.</summary>
    public void Input(int pin) => Pin.Input(pin);

    /// <summary><see cref="Pin.Write"/>.</summary>
    public void Write(int pin, bool high) => Pin.Write(pin, high);

    /// <summary><see cref="Pin.Read"/>.</summary>
    public bool Read(int pin) => Pin.Read(pin);

    /// <summary><see cref="Adc.Input"/>.</summary>
    public void AnalogInput(int pin) => Adc.Input(pin);

    /// <summary><see cref="Adc.Read"/>.</summary>
    public int AnalogRead(int pin) => Adc.Read(pin);

    /// <summary><see cref="Timing.DelayMicroseconds"/>.</summary>
    public void Wait(int microseconds) => Timing.DelayMicroseconds(microseconds);
}
