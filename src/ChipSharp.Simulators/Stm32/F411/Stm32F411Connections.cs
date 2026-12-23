using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;

namespace ChipSharp.Simulators.Stm32.F411;

/// <summary>
/// The connections of a Renode platform, made as Renode's platform loader makes them: each line in the order the
/// platform files give it (<see cref="Line(IGPIO, IGPIOReceiver, int)"/>), and where several sources reach one input of
/// one receiver, a CombinedInput in between (its output to that input, its inputs numbered in the order the sources were
/// given), which the loader adds of itself (the STM32F411's: an EXTI line from the eleven ports' pins of that number, a
/// timer's input from the pins of its channel, NVIC 24 to 26 and 43 to 45 from two timers each, NVIC 41 from EXTI's line
/// 17 and the RTC's alarm). Read from Renode 1.17.1 itself: the endpoints of the Blue Pill's TIM1 update line, USART1's
/// DMA request and TIM4's channel 3 are such combiners, at the inputs this order gives (tools/chipsim-diff/renode, its
/// Platform.cs). Each Connect hands the receiver the line's present level, as Renode's GPIO.Connect does. ChipSharp's own
/// code.
/// </summary>
internal sealed class Stm32F411Connections
{
    private readonly List<(IGPIO Source, IGPIOReceiver Receiver, int Local, int Input)> _lines = [];

    /// <summary>The line <paramref name="source"/> to input <paramref name="input"/> of <paramref name="receiver"/>.</summary>
    public void Line(IGPIO source, IGPIOReceiver receiver, int input) => _lines.Add((source, receiver, -1, input));

    /// <summary>
    /// The line <paramref name="source"/> to input <paramref name="input"/> of the local receiver <paramref name="local"/>
    /// of <paramref name="receiver"/> (a platform file's <c>receiver#local@input</c>: a pin's alternate function).
    /// </summary>
    public void Line(IGPIO source, ILocalGPIOReceiver receiver, int local, int input) =>
        _lines.Add((source, (IGPIOReceiver)receiver.GetLocalReceiver(local), local, input));

    /// <summary>Makes the connections, in the order they were given.</summary>
    public void Connect()
    {
        var groups = _lines.GroupBy(l => (l.Receiver, l.Input), Key.Comparer).ToDictionary(g => g.Key, g => g.ToList(), Key.Comparer);
        var combiners = new Dictionary<(IGPIOReceiver, int), CombinedInput>(Key.Comparer);
        foreach (var line in _lines)
        {
            var key = (line.Receiver, line.Input);
            var sources = groups[key];
            if (sources.Count == 1)
            {
                line.Source.Connect(line.Receiver, line.Input);
                continue;
            }

            if (!combiners.TryGetValue(key, out var combiner))
            {
                combiner = combiners[key] = new CombinedInput(sources.Count);
                combiner.OutputLine.Connect(line.Receiver, line.Input);
            }

            line.Source.Connect(combiner, sources.IndexOf(line));
        }
    }

    // a receiver and its input, the receiver by reference
    private sealed class Key : IEqualityComparer<(IGPIOReceiver Receiver, int Input)>
    {
        public static Key Comparer { get; } = new();

        public bool Equals((IGPIOReceiver Receiver, int Input) x, (IGPIOReceiver Receiver, int Input) y) =>
            ReferenceEquals(x.Receiver, y.Receiver) && x.Input == y.Input;

        public int GetHashCode((IGPIOReceiver Receiver, int Input) obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Receiver), obj.Input);
    }
}
