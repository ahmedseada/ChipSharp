// Ported to C# from c1570/rp2350js src/utils/timer32.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: C# names and types (the counter's values, the top, the prescaler, the
// frequency and the times are doubles, as JavaScript's numbers; counter is a uint, as its >>> 0 gives); an
// AlarmCallback is an Action, and the listeners a List<Action>, called in order; Timer32PeriodicAlarmUpdateListener is
// the method OnTimerUpdated given as an Action; console.warn writes to the TextWriter the alarm is given; the clock is
// Rp2040.IClock (rp2350js's SimulationClock keeps alarms in the same list, in the same order, as rp2040js's);
// Math.round is JsText.Round with JavaScript's -0 for a value from -0.5 up to 0; no save-state code (transferState).
// Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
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

using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

public enum TimerMode
{
    Increment,
    Decrement,
    ZigZag,
}

/// <summary>
/// rp2350js's counter in time: its value worked out from the clock's nanoseconds, the frequency and the prescaler,
/// counting up, down, or up and down (ZigZag), to a top.
/// </summary>
public sealed class Timer32(string label, IClock clock, double baseFreq)
{
    private double _baseValue;
    private double _baseNanos;
    private double _topValue = 0xffffffff;
    private double _prescalerValue = 1;
    private TimerMode _timerMode = TimerMode.Increment;
    private bool _enabled = true;
    private double _baseFreq = baseFreq;

    public List<Action> Listeners { get; } = [];

    public string Label { get; } = label;

    public IClock Clock { get; } = clock;

    public void Reset()
    {
        _baseNanos = Clock.Nanos;
        _baseValue = 0;
        Updated();
    }

    public void Set(double value, bool zigZagDown = false)
    {
        _baseValue = zigZagDown ? _topValue * 2 - value : value;
        _baseNanos = Clock.Nanos;
        Updated();
    }

    /// <summary>
    /// Advances the counter by the given amount. Note that this will
    /// decrease the counter if the timer is running in Decrement mode.
    /// </summary>
    /// <param name="delta">The value to add to the counter. Can be negative.</param>
    public void Advance(double delta)
    {
        _baseValue += delta;
    }

    // JavaScript's !x for a number: 0 and NaN are falsy
    private static bool Falsy(double value) => value == 0 || double.IsNaN(value);

    // Math.round (ECMA-262): JsText.Round, but -0 for a value from -0.5 up to 0, as JavaScript gives it
    private static double MathRound(double value) => value < 0 && value >= -0.5 ? double.NegativeZero : JsText.Round(value);

    public double RawCounter
    {
        get
        {
            var baseFreq = _baseFreq;
            var prescalerValue = _prescalerValue;
            var baseNanos = _baseNanos;
            var baseValue = _baseValue;
            var enabled = _enabled;
            var timerMode = _timerMode;
            if (Falsy(baseFreq) || Falsy(prescalerValue) || !enabled)
            {
                return _baseValue;
            }

            var zigzag = timerMode == TimerMode.ZigZag;
            var ticks = ((Clock.Nanos - baseNanos) / 1e9) * (baseFreq / prescalerValue);
            var topModulo = zigzag ? _topValue * 2 : _topValue + 1;
            // `Math.floor(ticks) % m` plus the fraction equals `ticks % m`, in a shape cts2c emits as fmod().
            var delta =
                timerMode == TimerMode.Decrement
                    ? topModulo == 0
                        ? -ticks
                        : topModulo - ((Math.Floor(ticks) % topModulo) + (ticks - Math.Floor(ticks)))
                    : ticks;
            var currentValue = MathRound(baseValue + delta);
            if (_topValue != 0xffffffff)
            {
                currentValue %= topModulo;
            }

            return currentValue;
        }
    }

    public uint Counter
    {
        get
        {
            var currentValue = RawCounter;
            if (_timerMode == TimerMode.ZigZag && currentValue > _topValue)
            {
                currentValue = _topValue * 2 - currentValue;
            }

            return Js.ToUint32(currentValue);
        }
    }

    public double Top
    {
        get => _topValue;
        set
        {
            var counter = Counter;
            _topValue = value;
            Set(counter <= _topValue ? counter : 0);
        }
    }

    public double Frequency
    {
        get => _baseFreq;
        set
        {
            _baseValue = Counter;
            _baseNanos = Clock.Nanos;
            _baseFreq = value;
            Updated();
        }
    }

    public double Prescaler
    {
        get => _prescalerValue;
        set
        {
            _baseValue = Counter;
            _baseNanos = Clock.Nanos;
            _enabled = _prescalerValue != 0;
            _prescalerValue = value;
            Updated();
        }
    }

    public double ToNanos(double cycles)
    {
        var baseFreq = _baseFreq;
        var prescalerValue = _prescalerValue;
        var nanosPerCycle = 1e9 / (baseFreq / prescalerValue);
        return cycles * nanosPerCycle;
    }

    public bool Enable
    {
        get => _enabled;
        set
        {
            if (value != _enabled)
            {
                if (value)
                {
                    _baseNanos = Clock.Nanos;
                }
                else
                {
                    _baseValue = Counter;
                }

                _enabled = value;
                Updated();
            }
        }
    }

    public TimerMode Mode
    {
        get => _timerMode;
        set
        {
            if (_timerMode != value)
            {
                var counter = Counter;
                _timerMode = value;
                Set(counter);
            }
        }
    }

    private void Updated()
    {
        for (var i = 0; i < Listeners.Count; i++)
        {
            Listeners[i]();
        }
    }
}

/// <summary>rp2350js's alarm of a <see cref="Timer32"/>: its callback each time the counter reaches the target.</summary>
public sealed class Timer32PeriodicAlarm
{
    private double _targetValue;
    private bool _enabled;
    private readonly IAlarm _clockAlarm;
    private bool _warnedZeroInterval;
    private readonly TextWriter _console;

    public Timer32PeriodicAlarm(string label, Timer32 timer, Action callback, TextWriter console)
    {
        ArgumentNullException.ThrowIfNull(timer);
        Label = label;
        Timer = timer;
        Callback = callback;
        _console = console;
        _clockAlarm = Timer.Clock.CreateAlarm(Fire);
        timer.Listeners.Add(OnTimerUpdated);
    }

    public string Label { get; }

    public Timer32 Timer { get; }

    public Action Callback { get; }

    public bool Enable
    {
        get => _enabled;
        set
        {
            if (value != _enabled)
            {
                _enabled = value;
                if (value && Timer.Enable)
                {
                    Schedule();
                }
                else
                {
                    Cancel();
                }
            }
        }
    }

    public double Target
    {
        get => _targetValue;
        set
        {
            if (value == _targetValue)
            {
                return;
            }

            _targetValue = value;
            if (_enabled && Timer.Enable)
            {
                Cancel();
                Schedule();
            }
        }
    }

    public void Fire()
    {
        Callback();
        if (_enabled && Timer.Enable)
        {
            Schedule();
        }
    }

    public void OnTimerUpdated()
    {
        Cancel();
        if (_enabled && Timer.Enable)
        {
            Schedule();
        }
    }

    private void Schedule()
    {
        var timer = Timer;
        var targetValue = _targetValue;
        var top = timer.Top;
        var mode = timer.Mode;
        var rawCounter = timer.RawCounter;
        double cycleDelta;
        if (mode == TimerMode.ZigZag)
        {
            // A phase-correct counter crosses the target twice per 2*top period,
            // once per slope; schedule whichever crossing comes first. A distance
            // of 0 means "firing right now" and wraps to the next crossing.
            var period = top * 2;
            if (period == 0 || double.IsNaN(period))
            {
                period = 1; // top * 2 || 1
            }

            double Distance(double crossing)
            {
                var d = (crossing - rawCounter) % period;
                return d <= 0 ? d + period : d;
            }

            cycleDelta = Math.Min(Distance(targetValue), Distance(period - targetValue));
        }
        else
        {
            // Delta in the counter's own direction of travel, normalized with a Euclidean modulo. A delta of 0
            // (already at target) means a full period, not a 0ns refire loop.
            cycleDelta = mode == TimerMode.Decrement ? rawCounter - targetValue : targetValue - rawCounter;
            if (top == 0xffffffff)
            {
                cycleDelta = Js.ToUint32(cycleDelta);
                if (cycleDelta == 0)
                {
                    // Already at target: one cycle short of a full period (0xffffffff)
                    cycleDelta = 0xffffffff;
                }
            }
            else
            {
                var period = top + 1;
                cycleDelta = ((cycleDelta % period) + period) % period;
                if (cycleDelta == 0)
                {
                    cycleDelta = period;
                }
            }
        }

        if (targetValue > top)
        {
            // Skip alarm
            return;
        }

        var cyclesToAlarm = cycleDelta;
        var nanosToAlarm = timer.ToNanos(cyclesToAlarm);
        if (nanosToAlarm <= 0 && !_warnedZeroInterval)
        {
            _warnedZeroInterval = true;
            _console.WriteLine(
                $"Timer32PeriodicAlarm({Label}): scheduling with a {JsText.Number(nanosToAlarm)}ns interval " +
                $"(target={JsText.Number(targetValue)}, rawCounter={JsText.Number(rawCounter)}); this may cause an " +
                "infinite reschedule loop");
        }

        _clockAlarm.Schedule(nanosToAlarm);
    }

    private void Cancel()
    {
        _clockAlarm.Cancel();
    }
}
