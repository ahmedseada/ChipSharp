namespace ChipSharp.Hardware;

/// <summary>
/// A pulse counter: the chip counts the rising edges of a signal on a pin in hardware, up to a few MHz, while the
/// program does other things. <see cref="Open"/> starts counting from 0, <see cref="Read"/> gives the count,
/// <see cref="Measure"/> counts for an exact time (a frequency), and <see cref="Gate"/> holds another pin high for an
/// exact number of the signal's periods, in step with it:
/// <code>
/// PulseCounter.Open(18);
/// var hertz = PulseCounter.Measure(18, 10_000) * 100;   // the edges in 10 ms, times 100: per second
/// PulseCounter.Gate(18, output: 21, periods: 16, timeoutMicroseconds: 1_000_000);
/// var edges = PulseCounter.Read(18);                    // every rising edge since Open
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Only a chip with a counter of a pin's edges in hardware has it: its target file says <c>"pulseCounter"</c> (how
/// many pins can count at once) among its capabilities and <c>"pinFunctions"."pulseCounter"</c> (which pins), and
/// <c>chipsharp check</c> refuses the class on every other target, and a constant pin the target does not list.
/// docs/hardware/pulse-counter.md says which chips have it, how each counts, its highest rate, and how each makes
/// <see cref="Gate"/>.
/// </para>
/// <para>
/// A pin, number or time the chip cannot take, a pin used before <see cref="Open"/>, and a pin more than the chip can
/// count at once stop the program with a message saying why.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class PulseCounter
{
    /// <summary>
    /// Makes <paramref name="pin"/> an input and starts counting its rising edges, from 0 (again from 0 on a pin that
    /// counts already). A pull the program gave the pin with <see cref="Pin.Input(int, Pull)"/> stays.
    /// </summary>
    public static void Open(int pin) => throw ChipOnly.Method("PulseCounter.Open");

    /// <summary>
    /// The rising edges counted on <paramref name="pin"/> since <see cref="Open"/> or <see cref="Clear"/>, after
    /// 4294967295 at 0 again. It does not wait, and an interrupt handler can call it.
    /// </summary>
    public static uint Read(int pin) => throw ChipOnly.Method("PulseCounter.Read");

    /// <summary>The count of <paramref name="pin"/> back to 0: it counts on from there.</summary>
    public static void Clear(int pin) => throw ChipOnly.Method("PulseCounter.Clear");

    /// <summary>
    /// Waits <paramref name="microseconds"/> (above 0) and returns the rising edges <paramref name="pin"/> had in exactly
    /// that time, which the chip's own timer measures: a frequency in hertz is the result times 1000000 divided by
    /// <paramref name="microseconds"/>. <see cref="Read"/>'s count goes on meanwhile.
    /// </summary>
    public static int Measure(int pin, int microseconds) => throw ChipOnly.Method("PulseCounter.Measure");

    /// <summary>
    /// Waits for a falling edge on <paramref name="pin"/>, drives <paramref name="output"/> high, and drives it low
    /// again right after <paramref name="periods"/> (above 0) more falling edges, so that a part clocked by the signal
    /// on <paramref name="pin"/> sees <paramref name="output"/> high in exactly <paramref name="periods"/> of its cycles.
    /// <paramref name="output"/> is a plain output, low, before and after. True once done; false, with
    /// <paramref name="output"/> low, when the signal had no edge for <paramref name="timeoutMicroseconds"/> (above 0).
    /// </summary>
    public static bool Gate(int pin, int output, int periods, int timeoutMicroseconds) =>
        throw ChipOnly.Method("PulseCounter.Gate");

    /// <summary>
    /// Stops counting on <paramref name="pin"/>: its counter is free for another pin, and the pin stays an input.
    /// Nothing for a pin that does not count.
    /// </summary>
    public static void Close(int pin) => throw ChipOnly.Method("PulseCounter.Close");
}
