using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The chip's pins as a test sees them, on .NET: what a <see cref="FakePins"/> hands each call to. <see cref="PinLog"/>
/// records every call; <see cref="Ds1302Model"/> answers as a DS1302 would.
/// </summary>
internal interface IPinModel
{
    void Output(int pin);

    void Release(int pin);

    void Write(int pin, bool high);

    bool Read(int pin);

    void Wait(int microseconds);
}

/// <summary>
/// The <see cref="IPins"/> a part's logic runs over on .NET: a struct (as the parts' constraint wants) that hands every
/// call to a model, a class, so that every copy reaches the same pins.
/// </summary>
internal readonly struct FakePins(IPinModel model) : IPins
{
    public void Output(int pin) => model.Output(pin);

    public void Release(int pin) => model.Release(pin);

    public void Write(int pin, bool high) => model.Write(pin, high);

    public bool Read(int pin) => model.Read(pin);

    public void Wait(int microseconds) => model.Wait(microseconds);
}

/// <summary>
/// Pins that record each call as text, in order ("out 2" an output, "2+" high, "2-" low, "rel 7" let go, "read 7"), and
/// keep the time the waits add up to, in nanoseconds: the time of the tests, with no clock of the PC's.
/// </summary>
internal class PinLog : IPinModel
{
    private readonly Dictionary<int, bool> _levels = [];

    /// <summary>Every call, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The time the waits so far add up to, in nanoseconds.</summary>
    public long Nanoseconds { get; private set; }

    /// <summary>The pins made outputs and not let go since.</summary>
    public HashSet<int> Outputs { get; } = [];

    /// <summary>The level last written to <paramref name="pin"/> (false before any).</summary>
    public bool Level(int pin) => _levels.GetValueOrDefault(pin);

    public virtual void Output(int pin)
    {
        Calls.Add($"out {pin}");
        Outputs.Add(pin);
    }

    public virtual void Release(int pin)
    {
        Calls.Add($"rel {pin}");
        Outputs.Remove(pin);
    }

    public virtual void Write(int pin, bool high)
    {
        Calls.Add($"{pin}{(high ? '+' : '-')}");
        _levels[pin] = high;
    }

    public virtual bool Read(int pin)
    {
        Calls.Add($"read {pin}");
        return Level(pin);
    }

    public void Wait(int microseconds) => Nanoseconds += 1000L * microseconds;

    /// <summary>Forgets the calls so far (the levels, outputs and time stay).</summary>
    public void Clear() => Calls.Clear();
}
