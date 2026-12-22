// Ported to C# from wokwi/rp2040js src/clock/clock.ts and src/clock/simulation-clock.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; ClockAlarm.Signal added (rp2040-sim's
// pin-waves.mjs sets alarm.signal on the JS object); NextAlarm and ClockAlarm.Next readable, as rp2040-sim's run.mjs
// and pin-waves.mjs read clock.nextAlarm and alarm.next. Nothing else: the same doubles in the same order, the same
// alarm list (a new alarm goes before those already due at its time).
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace ChipSharp.Simulators.Rp2040;

/// <summary>An alarm of a clock: runs its callback once, that many nanoseconds from now, unless cancelled first.</summary>
public interface IAlarm
{
    void Schedule(double deltaNanos);

    void Cancel();
}

/// <summary>A clock in nanoseconds, which makes alarms.</summary>
public interface IClock
{
    double Nanos { get; }

    IAlarm CreateAlarm(Action callback);
}

/// <summary>An alarm of a <see cref="SimulationClock"/>, kept in its list in time order.</summary>
public sealed class ClockAlarm(SimulationClock clock, Action callback) : IAlarm
{
    /// <summary>The alarm after this one in the clock's list, or null.</summary>
    public ClockAlarm? Next { get; internal set; }

    /// <summary>The time it runs at, in nanoseconds.</summary>
    public double Nanos { get; internal set; }

    /// <summary>Whether it is in the clock's list.</summary>
    public bool Scheduled { get; internal set; }

    /// <summary>
    /// A signal's alarm (a pin wave's): one that does not keep a sleeping program running (rp2040-sim's
    /// pin-waves.mjs, onlySignals). Not rp2040js's: the harness sets it.
    /// </summary>
    public bool Signal { get; set; }

    public Action Callback { get; } = callback;

    public void Schedule(double deltaNanos)
    {
        if (Scheduled)
        {
            Cancel();
        }

        clock.LinkAlarm(deltaNanos, this);
    }

    public void Cancel()
    {
        clock.UnlinkAlarm(this);
        Scheduled = false;
    }
}

/// <summary>
/// rp2040js's clock: the simulated time in nanoseconds (a double), moved on by <see cref="Tick"/>, which runs each alarm
/// due on the way with the time set to the alarm's own.
/// </summary>
public sealed class SimulationClock(double frequency = 125e6) : IClock
{
    private ClockAlarm? _nextAlarm;
    private double _nanosCounter;

    public double Frequency { get; } = frequency;

    public double Nanos => _nanosCounter;

    public double Micros => Nanos / 1000;

    /// <summary>The first alarm in the list (the next to run), or null.</summary>
    public ClockAlarm? NextAlarm => _nextAlarm;

    public IAlarm CreateAlarm(Action callback) => new ClockAlarm(this, callback);

    public ClockAlarm LinkAlarm(double nanos, ClockAlarm alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        alarm.Nanos = Nanos + nanos;
        var alarmListItem = _nextAlarm;
        ClockAlarm? lastItem = null;
        while (alarmListItem is not null && alarmListItem.Nanos < alarm.Nanos)
        {
            lastItem = alarmListItem;
            alarmListItem = alarmListItem.Next;
        }

        if (lastItem is not null)
        {
            lastItem.Next = alarm;
            alarm.Next = alarmListItem;
        }
        else
        {
            _nextAlarm = alarm;
            alarm.Next = alarmListItem;
        }

        alarm.Scheduled = true;
        return alarm;
    }

    public bool UnlinkAlarm(ClockAlarm alarm)
    {
        var alarmListItem = _nextAlarm;
        if (alarmListItem is null)
        {
            return false;
        }

        ClockAlarm? lastItem = null;
        while (alarmListItem is not null)
        {
            if (ReferenceEquals(alarmListItem, alarm))
            {
                if (lastItem is not null)
                {
                    lastItem.Next = alarmListItem.Next;
                }
                else
                {
                    _nextAlarm = alarmListItem.Next;
                }

                return true;
            }

            lastItem = alarmListItem;
            alarmListItem = alarmListItem.Next;
        }

        return false;
    }

    public void Tick(double deltaNanos)
    {
        var targetNanos = _nanosCounter + deltaNanos;
        var alarm = _nextAlarm;
        while (alarm is not null && alarm.Nanos <= targetNanos)
        {
            _nextAlarm = alarm.Next;
            _nanosCounter = alarm.Nanos;
            alarm.Callback();
            alarm = _nextAlarm;
        }

        _nanosCounter = targetNanos;
    }

    public double NanosToNextAlarm => _nextAlarm is not null ? _nextAlarm.Nanos - Nanos : 0;
}
