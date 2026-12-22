// Ported to C# from wokwi/rp2040js src/peripherals/timer.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// time and the latched high word are doubles, as JavaScript works them out; an alarm's target is the written value as a
// long (JavaScript's number, which it reads back and subtracts the time from). Nothing else.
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

using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>One of the timer's four alarms: whether it is armed, its target in microseconds, its alarm on the clock.</summary>
internal sealed class RPTimerAlarm(uint bitValue, IAlarm clockAlarm)
{
    public bool Armed { get; set; }

    public long TargetMicros { get; set; }

    public uint BitValue { get; } = bitValue;

    public IAlarm ClockAlarm { get; } = clockAlarm;
}

/// <summary>
/// rp2040js's TIMER (datasheet 4.6): the microsecond count is the clock's time, read through TIMELR/TIMEHR (latched) or
/// TIMERAWL/TIMERAWH; four alarms on the clock, each raising its TIMER_IRQ.
/// </summary>
public sealed class RPTimer : BasePeripheral
{
    private const uint TIMEHR = 0x08;
    private const uint TIMELR = 0x0c;
    private const uint TIMERAWH = 0x24;
    private const uint TIMERAWL = 0x28;
    private const uint ALARM0 = 0x10;
    private const uint ALARM1 = 0x14;
    private const uint ALARM2 = 0x18;
    private const uint ALARM3 = 0x1c;
    private const uint ARMED = 0x20;
    private const uint PAUSE = 0x30;
    private const uint INTR = 0x34;
    private const uint INTE = 0x38;
    private const uint INTF = 0x3c;
    private const uint INTS = 0x40;

    private const uint ALARM_0 = 1 << 0;
    private const uint ALARM_1 = 1 << 1;
    private const uint ALARM_2 = 1 << 2;
    private const uint ALARM_3 = 1 << 3;

    private static ReadOnlySpan<int> TimerInterrupts => [IRQ.TIMER_0, IRQ.TIMER_1, IRQ.TIMER_2, IRQ.TIMER_3];

    private readonly IClock _clock;
    private readonly RPTimerAlarm[] _alarms;
    private double _latchedTimeHigh;
    private uint _intRaw;
    private uint _intEnable;
    private uint _intForce;
    private bool _paused;

    public RPTimer(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        _clock = rp2040.Clock;
        _alarms =
        [
            new RPTimerAlarm(
                ALARM_0,
                _clock.CreateAlarm(() => FireAlarm(0))),
            new RPTimerAlarm(
                ALARM_1,
                _clock.CreateAlarm(() => FireAlarm(1))),
            new RPTimerAlarm(
                ALARM_2,
                _clock.CreateAlarm(() => FireAlarm(2))),
            new RPTimerAlarm(
                ALARM_3,
                _clock.CreateAlarm(() => FireAlarm(3))),
        ];
    }

    public uint IntStatus => (_intRaw & _intEnable) | _intForce;

    public override uint ReadUint32(uint offset)
    {
        var time = _clock.Nanos / 1000;

        switch (offset)
        {
            case TIMEHR:
                return Js.ToUint32(_latchedTimeHigh);

            case TIMELR:
                _latchedTimeHigh = Math.Floor(time / 4294967296.0);
                return Js.ToUint32(time);

            case TIMERAWH:
                return Js.ToUint32(Math.Floor(time / 4294967296.0));

            case TIMERAWL:
                return Js.ToUint32(time);

            case ALARM0:
                return unchecked((uint)_alarms[0].TargetMicros);
            case ALARM1:
                return unchecked((uint)_alarms[1].TargetMicros);
            case ALARM2:
                return unchecked((uint)_alarms[2].TargetMicros);
            case ALARM3:
                return unchecked((uint)_alarms[3].TargetMicros);

            case PAUSE:
                return _paused ? 1u : 0;

            case INTR:
                return _intRaw;
            case INTE:
                return _intEnable;
            case INTF:
                return _intForce;
            case INTS:
                return IntStatus;

            case ARMED:
                return
                    (_alarms[0].Armed ? _alarms[0].BitValue : 0) |
                    (_alarms[1].Armed ? _alarms[1].BitValue : 0) |
                    (_alarms[2].Armed ? _alarms[2].BitValue : 0) |
                    (_alarms[3].Armed ? _alarms[3].BitValue : 0);
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case ALARM0:
            case ALARM1:
            case ALARM2:
            case ALARM3:
            {
                var alarmIndex = (offset - ALARM0) / 4;
                var alarm = _alarms[alarmIndex];
                var deltaMicros = Js.ToUint32(value - _clock.Nanos / 1000);
                alarm.Armed = true;
                alarm.TargetMicros = value;
                alarm.ClockAlarm.Schedule(deltaMicros * 1000.0);
                break;
            }
            case ARMED:
                foreach (var alarm in _alarms)
                {
                    if ((RawWriteValue & alarm.BitValue) != 0)
                    {
                        DisarmAlarm(alarm);
                    }
                }

                break;
            case PAUSE:
                _paused = (value & 1) != 0;
                if (_paused)
                {
                    Warn("Unimplemented Timer Pause");
                }

                // TODO actually pause the timer
                break;
            case INTR:
                _intRaw &= ~unchecked((uint)RawWriteValue);
                CheckInterrupts();
                break;
            case INTE:
                _intEnable = unchecked((uint)(value & 0xf));
                CheckInterrupts();
                break;
            case INTF:
                _intForce = unchecked((uint)(value & 0xf));
                CheckInterrupts();
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }

    private void FireAlarm(int index)
    {
        var alarm = _alarms[index];
        DisarmAlarm(alarm);
        _intRaw |= alarm.BitValue;
        CheckInterrupts();
    }

    private void CheckInterrupts()
    {
        var intStatus = IntStatus;
        for (var i = 0; i < _alarms.Length; i++)
        {
            Rp2040.SetInterrupt(TimerInterrupts[i], (intStatus & (1u << i)) != 0);
        }
    }

    private static void DisarmAlarm(RPTimerAlarm alarm)
    {
        alarm.ClockAlarm.Cancel();
        alarm.Armed = false;
    }
}
