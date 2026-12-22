using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Renode.Core.USB;

/// <summary>
/// ChipSharp's own code, not a port: the part of a Renode time source the USB models use, its actions run "in a synced
/// state" (renode-infrastructure src/Emulator/Main/Time/TimeSourceBase.cs at commit
/// 137582ff0564c25f0bf3ea24870018c87a66f88c: ExecuteInSyncedState, ExecuteInNearestSyncedState,
/// CancelActionToExecuteInSyncedState and ExecuteSyncPhase), with the time in a TimeInterval (Renode's TimeStamp also
/// carries a time domain, of which a chip has one).
/// <para>
/// Renode runs a time source's queued actions at its sync points: the end of each of its quanta (100 microseconds by
/// default, counted from the start of each <c>emulation RunFor</c>) and the end of each RunFor, after the CPU has run up
/// to it. Each sync phase takes the actions whose time has come (at or before the sync point) as they are then, and runs
/// them in the order of their time, then of their queueing, each given the sync point's time; an action queued while they
/// run waits for the next sync phase, whatever its time. ExecuteInNearestSyncedState queues an action for the next sync
/// phase (its time 0), or runs it at once when asked to from within a sync phase.
/// </para>
/// <para>
/// A chip calls <see cref="SyncPoint"/> at each of those sync points (through <see cref="USBTimeSources.SyncPoint"/>, its
/// machine's). <see cref="ElapsedVirtualTime"/> is the time an action's delay counts from: Renode's time source reads its
/// sinks' reported progress, which is the CPU's time as of its last report (the start of its current block of
/// instructions while it runs one, the sync point within a sync phase, the end of a RunFor between two).
/// </para>
/// </summary>
public sealed class SyncedStateTimeSource
{
    private readonly Func<TimeInterval> _elapsedVirtualTime;
    private readonly SortedSet<DelayedTask> _delayedActions = [];
    private ulong _delayedTaskId;

    /// <summary>A time source whose time is <paramref name="elapsedVirtualTime"/>'s.</summary>
    public SyncedStateTimeSource(Func<TimeInterval> elapsedVirtualTime)
    {
        ArgumentNullException.ThrowIfNull(elapsedVirtualTime);
        _elapsedVirtualTime = elapsedVirtualTime;
    }

    /// <summary>The time source's time: what an action's delay counts from.</summary>
    public TimeInterval ElapsedVirtualTime => _elapsedVirtualTime();

    /// <summary>True while a sync phase runs its actions (Renode's IsOnSyncPhaseThread).</summary>
    public bool IsOnSyncPhaseThread { get; private set; }

    /// <summary>How many sync phases have run (Renode's NumberOfSyncPoints).</summary>
    public long NumberOfSyncPoints { get; private set; }

    /// <summary>
    /// Queues <paramref name="what"/> for the next sync phase, or runs it at once when <paramref name="executeImmediately"/>
    /// and a sync phase is running; the action's number (for <see cref="CancelActionToExecuteInSyncedState"/>), or null
    /// when it ran at once.
    /// </summary>
    public ulong? ExecuteInNearestSyncedState(Action<TimeInterval> what, bool executeImmediately = false)
    {
        if(IsOnSyncPhaseThread && executeImmediately)
        {
            what(ElapsedVirtualTime);
            return null;
        }

        var id = ++_delayedTaskId;
        _delayedActions.Add(new DelayedTask(what, TimeInterval.Empty, id));
        return id;
    }

    /// <summary>
    /// Queues <paramref name="what"/> for the first sync phase at or after <paramref name="when"/>; its number (for
    /// <see cref="CancelActionToExecuteInSyncedState"/>).
    /// </summary>
    public ulong ExecuteInSyncedState(Action<TimeInterval> what, TimeInterval when)
    {
        var id = ++_delayedTaskId;
        _delayedActions.Add(new DelayedTask(what, when, id));
        return id;
    }

    /// <summary>Takes the queued action numbered <paramref name="actionId"/> back; whether it was queued.</summary>
    public bool CancelActionToExecuteInSyncedState(ulong actionId) =>
        _delayedActions.RemoveWhere(action => action.Id == actionId) == 1;

    /// <summary>
    /// A sync point (Renode's ExecuteSyncPhase, without its sync hook): the actions whose time has come, as queued now,
    /// in the order of their time, then of their queueing, each given the time of the sync point.
    /// </summary>
    public void SyncPoint()
    {
        var timeNow = ElapsedVirtualTime;
        var tasksToExecute = _delayedActions.GetViewBetween(DelayedTask.Zero, new DelayedTask(null, timeNow, _delayedTaskId));
        var tasksAsArray = tasksToExecute.ToArray();
        tasksToExecute.Clear();

        IsOnSyncPhaseThread = true;
        foreach(var task in tasksAsArray)
        {
            task.What!(timeNow);
        }

        IsOnSyncPhaseThread = false;
        NumberOfSyncPoints++;
    }

    // Renode's DelayedTask: ordered by its time, then by its number
    private readonly struct DelayedTask : IComparable<DelayedTask>
    {
        public DelayedTask(Action<TimeInterval>? what, TimeInterval when, ulong id)
        {
            What = what;
            When = when;
            Id = id;
        }

        public static DelayedTask Zero => default;

        public Action<TimeInterval>? What { get; }

        public TimeInterval When { get; }

        public ulong Id { get; }

        public int CompareTo(DelayedTask other)
        {
            var result = When.CompareTo(other.When);
            return result != 0 ? result : Id.CompareTo(other.Id);
        }
    }
}
