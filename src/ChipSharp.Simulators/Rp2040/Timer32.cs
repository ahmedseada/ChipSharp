// Ported to C# from wokwi/rp2040js src/utils/timer32.ts at v1.4.1 (8693315df527adce8bf2bc315aeb4a1ca61c02a3),
// changed: C# names and types (the counter's values, the top, the prescaler, the frequency and the times are doubles, as
// JavaScript's numbers; counter is a uint, as its >>> 0 gives); the listeners a List<Action>, called in order, each
// added during a call called in that same pass, as JavaScript's for...of over an array does; Timer32PeriodicAlarm's
// handleAlarm and update, arrow functions in fields, are the methods HandleAlarm and Update. Nothing else.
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

using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

public enum TimerMode
{
    Increment,
    Decrement,
    ZigZag,
}

/// <summary>
/// rp2040js's 32-bit timer: a counter worked out from the clock's time since it was last set, counting up, down or up
/// and down (ZigZag) between 0 and <see cref="Top"/> at <see cref="Frequency"/> / <see cref="Prescaler"/>.
/// </summary>
public sealed class Timer32(IClock clock, double baseFreq)
{
    private double _baseValue;
    private double _baseNanos;
    private double _topValue = 0xffffffff;
    private double _prescalerValue = 1;
    private TimerMode _timerMode = TimerMode.Increment;
    private bool _enabled = true;
    private double _baseFreq = baseFreq;

    public List<Action> Listeners { get; } = [];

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
        if (_topValue != 0xffffffff)
        {
            // Keep the base value in range, so that retarding past 0 wraps around to the top
            var topModulo = _timerMode == TimerMode.ZigZag ? _topValue * 2 : _topValue + 1;
            _baseValue = ((_baseValue % topModulo) + topModulo) % topModulo;
        }

        Updated();
    }

    // JavaScript's !x for a number: 0 and NaN are falsy
    private static bool Falsy(double value) => value == 0 || double.IsNaN(value);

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
            var delta = timerMode == TimerMode.Decrement ? topModulo - (ticks % topModulo) : ticks;
            var currentValue = JsText.Round(baseValue + delta);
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
        return (cycles * 1e9) / (baseFreq / prescalerValue);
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

/// <summary>rp2040js's alarm of a <see cref="Timer32"/>: its callback each time the counter reaches the target.</summary>
public sealed class Timer32PeriodicAlarm
{
    private double _targetValue;
    private bool _enabled;
    private readonly IAlarm _clockAlarm;

    public Timer32PeriodicAlarm(Timer32 timer, Action callback)
    {
        ArgumentNullException.ThrowIfNull(timer);
        Timer = timer;
        Callback = callback;
        _clockAlarm = Timer.Clock.CreateAlarm(HandleAlarm);
        timer.Listeners.Add(Update);
    }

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

    public void HandleAlarm()
    {
        Callback();
        if (_enabled && Timer.Enable)
        {
            Schedule();
        }
    }

    public void Update()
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
        var cycleDelta = targetValue - rawCounter;
        if (mode == TimerMode.ZigZag && cycleDelta < 0)
        {
            if (cycleDelta < -top)
            {
                cycleDelta += 2 * top;
            }
            else
            {
                cycleDelta = top * 2 - targetValue - rawCounter;
            }
        }

        if (top != 0xffffffff)
        {
            if (cycleDelta <= 0)
            {
                cycleDelta += top + 1;
            }

            if (targetValue > top)
            {
                // Skip alarm
                return;
            }
        }

        if (mode == TimerMode.Decrement)
        {
            cycleDelta = top + 1 - cycleDelta;
        }

        var cyclesToAlarm = Js.ToUint32(cycleDelta);
        var nanosToAlarm = timer.ToNanos(cyclesToAlarm);
        _clockAlarm.Schedule(nanosToAlarm);
    }

    private void Cancel()
    {
        _clockAlarm.Cancel();
    }
}
