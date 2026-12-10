namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of pulse counters (see <see cref="SerialAnalogRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.PulseCounter on a target without a counter of a pin's edges in hardware (no
    /// <c>"pulseCounter"</c> in its file, or false): "the target 'uno' has none".
    /// </summary>
    public static Unsupported NoPulseCounter(string target) => Rule(
        $"ChipSharp.Hardware.PulseCounter needs a counter of a pin's edges in hardware, and the target '{target}' has " +
        "none (no \"pulseCounter\" in its file)",
        "Build the program for a chip that has one (docs/hardware/pulse-counter.md lists them). A slow signal, a few " +
        "kHz, can be counted in C# instead: Pin.WatchRising and an [Interrupt(Event.Pin)] method that adds 1.");
}
