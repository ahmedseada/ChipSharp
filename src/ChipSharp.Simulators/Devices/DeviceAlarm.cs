namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An alarm of the simulated time for a device (an LCD that prints what it shows once it settles), as rp2040js's clock
/// has them: <see cref="Schedule"/> runs the callback once, that many nanoseconds from now, unless
/// <see cref="Cancel"/> or another Schedule comes first. It wakes no sleeping chip: it is the device's, not the program's.
/// The chip times it (<see cref="SimulatedChip.Schedule"/>): chipsim's 16 MHz ticks round it to the nearest tick, a half
/// up, and to at least one tick, as tools/avr-sim/run.mjs's clock rounds it to the CPU's cycles
/// (Math.max(1, Math.round(...))); a chip that keeps its own time (its cycles, rp2040js's nanoseconds) times it so.
/// </summary>
public sealed class DeviceAlarm(SimulatedChip chip, Action callback)
{
    private int _version;
    private Action? _pending; // what the chip runs for the schedule not run yet, to take back on a cancel

    /// <summary>
    /// Whether the alarm is a signal's (pin-waves.mjs's alarm.signal, which the ADS1115's conversions and the Padauk
    /// socket's alarms set): one that does not keep a program that has finished running.
    /// </summary>
    public bool Signal { get; set; }

    public void Schedule(double nanoseconds)
    {
        Cancel();
        var version = _version;
        Action? pending = null;
        pending = () =>
        {
            if (ReferenceEquals(_pending, pending))
            {
                _pending = null;
            }

            if (version == _version)
            {
                callback();
            }
        };
        _pending = pending;
        chip.Schedule(nanoseconds, pending, Signal);
    }

    public void Cancel()
    {
        _version++;
        if (_pending is { } pending)
        {
            _pending = null;
            chip.Unschedule(pending);
        }
    }
}

/// <summary>
/// The events of the options that change something from a time on (an --adc's, a --wave's): from the start, or that many
/// milliseconds after it.
/// </summary>
internal static class OptionTime
{
    /// <summary>
    /// Runs <paramref name="action"/> at <paramref name="milliseconds"/> of simulated time, or as soon as the chip's
    /// time allows when that has come (0: before the program's first instruction, as an event at the start always has).
    /// </summary>
    public static void At(SimulatedChip chip, double milliseconds, Action action, bool signal = false)
    {
        var nanoseconds = milliseconds * 1e6 - chip.Nanoseconds;
        if (nanoseconds > 0)
        {
            chip.Schedule(nanoseconds, action, signal);
        }
        else
        {
            chip.RunSoon(action);
        }
    }
}

/// <summary>
/// A chip's analog inputs: the pins (by name: "PD3") an --adc may set, and the volts the full scale would read (the
/// reference). Each starts at 0 V; <see cref="Set"/> changes one, as the --adc timeline does.
/// </summary>
public sealed class AnalogInputs(IReadOnlyList<string> pins, double referenceVolts, int fullScale)
{
    private readonly Dictionary<string, double> _volts = pins.ToDictionary(pin => pin, _ => 0.0, StringComparer.Ordinal);
    private readonly Dictionary<string, Func<double>> _followed = new(StringComparer.Ordinal);

    /// <summary>The pins with an analog input.</summary>
    public IReadOnlyList<string> Pins { get; } = pins;

    /// <summary>The volts of the reference, which a reading of <see cref="FullScale"/> would be.</summary>
    public double ReferenceVolts { get; } = referenceVolts;

    /// <summary>One more than the highest reading: 1024 for 10 bits.</summary>
    public int FullScale { get; } = fullScale;

    public double Volts(string pin) => _followed.TryGetValue(pin, out var volts) ? volts() : _volts.GetValueOrDefault(pin);

    /// <summary>
    /// Has <paramref name="pin"/> read what <paramref name="volts"/> gives at each conversion, over what --adc set: a
    /// device's output on the pin that changes with the run (the Padauk socket's supply, through a divider).
    /// </summary>
    public void Follow(string pin, Func<double> volts) => _followed[pin] = volts;

    public void Set(string pin, double volts) => _volts[pin] = volts;

    /// <summary>The reading of a pin's voltage, the full scale's fraction it is, rounded down, 0 to the highest.</summary>
    public int Reading(string pin) =>
        (int)Math.Clamp(Math.Floor(Volts(pin) / ReferenceVolts * FullScale), 0, FullScale - 1);
}
