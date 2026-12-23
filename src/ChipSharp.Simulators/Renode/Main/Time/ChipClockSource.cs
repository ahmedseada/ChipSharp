namespace ChipSharp.Simulators.Renode.Time;

/// <summary>
/// ChipSharp's own (not a port): Renode's machine clock source (<see cref="BaseClockSource"/>, ported unchanged) driven by
/// a chip's simulated time instead of Renode's time sources. In Renode the CPU's time sink advances the clock source as
/// virtual time passes, cut at its nearest limit so that every timer fires at its exact time; here the chip's time is the
/// virtual time: before each use of an entry (a timer's value read, a limit changed) the clock source is advanced to the
/// chip's <see cref="SimulatedChip.Nanoseconds"/>, and an alarm of the chip (<see cref="SimulatedChip.Schedule"/>) is kept
/// at its nearest limit, so that a limit is reached, and its handler runs, when the chip's time gets there. The handler
/// runs at the limit's exact time in the clock source's own count (Advance cuts at each limit, as in Renode); what it does
/// to the chip (an interrupt pending) is seen at the chip's next step, as late as the chip's alarms are (a tick of chipsim's
/// 16 MHz clock at most, or none for a chip that schedules in its own cycles).
/// </summary>
public sealed class ChipClockSource : BaseClockSource
{
    private readonly SimulatedChip _chip;
    private readonly Devices.DeviceAlarm _alarm;
    private ulong _last; // the chip's time, in whole nanoseconds, the clock source was last advanced to
    private ulong? _alarmAt; // when the alarm is set for, in the same nanoseconds; null when it is not set
    private int _depth; // calls in progress: the alarm is set again once the outermost one ends

    /// <summary>A clock source for <paramref name="chip"/>, starting at its time now.</summary>
    public ChipClockSource(SimulatedChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _chip = chip;
        _alarm = chip.CreateAlarm(OnAlarm);
        _last = Now();
    }

    /// <summary>The chip's time in whole nanoseconds (Renode's time is whole nanoseconds too: TimeInterval's ticks).</summary>
    private ulong Now()
    {
        // a thousandth of a nanosecond up, so that a time a double cannot hold exactly (999.9999999) counts as the whole
        // nanosecond it is meant to be; never back, should the chip's time step back by a rounding
        var now = (ulong)Math.Floor(Math.Max(0, _chip.Nanoseconds) + 1e-3);
        return Math.Max(now, _last);
    }

    /// <summary>
    /// Raised when a model asks the CPU running now to leave its block (Renode's RequestReturnOnCurrentCpu and
    /// Machine.ScheduleAction: IControllableCPU.RequestReturn), so that a changed limit is timed from there.
    /// </summary>
    public event Action? ReturnRequested;

    /// <summary>A model asks the CPU running now to leave its block (<see cref="ReturnRequested"/>).</summary>
    public void RequestReturn() => ReturnRequested?.Invoke();

    /// <summary>Advances the clock source to the chip's time: the limits reached on the way run their handlers.</summary>
    public void Synchronize() => Run(() => { });

    public override void ExecuteInLock(Action action) => Run(() => base.ExecuteInLock(action));

    public override void AddClockEntry(ClockEntry entry) => Run(() => base.AddClockEntry(entry));

    public override void ExchangeClockEntryWith(Action handler, Func<ClockEntry, ClockEntry> visitor,
        Func<ClockEntry>? factoryIfNonExistent = null) =>
        Run(() => base.ExchangeClockEntryWith(handler, visitor, factoryIfNonExistent!));

    public override ClockEntry GetClockEntry(Action handler)
    {
        ClockEntry result = default;
        Run(() => result = base.GetClockEntry(handler));
        return result;
    }

    public override void GetClockEntryInLockContext(Action handler, Action<ClockEntry> visitor) =>
        Run(() => base.GetClockEntryInLockContext(handler, visitor));

    public override bool TryRemoveClockEntry(Action handler)
    {
        var result = false;
        Run(() => result = base.TryRemoveClockEntry(handler));
        return result;
    }

    public override IEnumerable<ClockEntry> EjectClockEntries()
    {
        IEnumerable<ClockEntry> result = [];
        Run(() => result = base.EjectClockEntries());
        return result;
    }

    /// <summary>The time the clock source has counted: the chip's, once advanced to it.</summary>
    public override TimeInterval CurrentValue
    {
        get
        {
            Synchronize();
            return base.CurrentValue;
        }
    }

    private void Run(Action action)
    {
        _depth++;
        try
        {
            var now = Now();
            if (now > _last)
            {
                // set _last first: a handler that reads a timer comes back here, and must not advance the time again
                var elapsed = now - _last;
                _last = now;
                Advance(TimeInterval.FromTicks(elapsed));
            }

            action();
        }
        finally
        {
            if (--_depth == 0)
            {
                Rearm();
            }
        }
    }

    private void Rearm()
    {
        // no enabled entry leaves the limit at Maximal, or a little under it once time has passed (Renode subtracts the
        // time from it): anything past half of it is no limit
        var nearest = NearestLimitIn;
        if (nearest.Ticks >= ulong.MaxValue / 2 || !HasEntries)
        {
            if (_alarmAt is not null)
            {
                _alarm.Cancel();
                _alarmAt = null;
            }
            return;
        }

        var at = _last + nearest.Ticks;
        if (_alarmAt == at)
        {
            return;
        }

        _alarmAt = at;
        _alarm.Schedule(nearest.Ticks);
    }

    private void OnAlarm()
    {
        _alarmAt = null;
        Synchronize();
    }
}
