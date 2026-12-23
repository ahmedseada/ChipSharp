using ChipSharp.Simulators;

namespace RenodeDiff;

/// <summary>
/// A chip with no CPU whose time is whole nanoseconds, advanced by the steps: the alarms of the Renode framework's clock
/// source (ChipClockSource) run at their exact nanosecond, in the order they were set, as Renode's clock source fires
/// its limits. With <see cref="Coarse"/>, alarms are rounded as chipsim's 16 MHz chips round them (to the nearest 62.5
/// ns, at least one step): the framework differential's coarse run, which shows the one-step slips the contract
/// describes.
/// </summary>
internal sealed class HarnessChip : SimulatedChip
{
    private readonly PriorityQueue<Action, (long Due, long Order)> _queue = new();
    private long _order;
    private long _ns;

    public bool Coarse { get; init; }

    public override string Name => "renodediff";
    public override IReadOnlyList<GpioPort> Ports => [];
    public override int ImageBytes => 0;
    public override byte[] Ram => [];
    public override int ProgramCounter => 0;
    public override double Nanoseconds => _ns;
    public override double EventNanoseconds => _ns;
    protected override bool RunsTickEvents => false;

    /// <summary>The time in whole nanoseconds.</summary>
    public long Now => _ns;

    public override void Schedule(double nanoseconds, Action action, bool signal = false) =>
        _queue.Enqueue(action, (Coarse
            ? _ns + (long)Math.Ceiling(Math.Max(1, Math.Round(nanoseconds * 16 / 1000, MidpointRounding.AwayFromZero)) * 62.5)
            : _ns + (long)Math.Ceiling(Math.Max(0, nanoseconds)), _order++));

    public override void RunSoon(Action action) => Schedule(0, action);

    public override void Unschedule(Action action)
    {
        // DeviceAlarm's version check makes a cancelled alarm run as nothing
    }

    /// <summary>Runs the alarms due within the next <paramref name="nanoseconds"/>, each at its time, then ends there.</summary>
    public void AdvanceBy(long nanoseconds)
    {
        var target = _ns + nanoseconds;
        while (_queue.TryPeek(out _, out var key) && key.Due <= target)
        {
            var action = _queue.Dequeue();
            _ns = Math.Max(_ns, key.Due);
            action();
        }

        _ns = target;
    }

    protected override void Step(long limit)
    {
    }
}
