// Ported to C# from c1570/rp2350js src/peripherals/timer.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the time
// and the latched high word doubles, as JavaScript works them out; an alarm's target the written value as a long,
// JavaScript's number, which it reads back and subtracts the time from); an alarm's callback is its Fire method (the
// TypeScript passes the RPTimerAlarm as an AlarmCallback); transferState (the save state) is not ported. Nothing else.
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

using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>One of a TIMER's four alarms: armed, its target in microseconds, and the clock's alarm that fires it.</summary>
internal sealed class RPTimerAlarm(RPTimer timer, int bitValue, int index)
{
    public bool Armed { get; set; }

    public long TargetMicros { get; set; }

    public IAlarm ClockAlarm { get; set; } = null!;

    public int BitValue { get; } = bitValue;

    public int Index { get; } = index;

    public void Fire()
    {
        timer.FireAlarm(Index);
    }
}

/// <summary>
/// rp2350js's TIMER: the microseconds of the simulated time (TIMELR latches the high word for TIMEHR), four alarms on
/// its low 32 bits and their interrupts.
/// </summary>
public sealed class RPTimer : BasePeripheral<IRPChip>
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

    private const long INTR = 0x0;
    private const long INTE = 0x4;
    private const long INTF = 0x8;
    private const long INTS = 0xc;

    private const int ALARM_0 = 1 << 0;
    private const int ALARM_1 = 1 << 1;
    private const int ALARM_2 = 1 << 2;
    private const int ALARM_3 = 1 << 3;

    private readonly IClock _clock;
    private double _latchedTimeHigh;
    private readonly RPTimerAlarm[] _alarms;
    private int _intRaw;
    private int _intEnable;
    private int _intForce;
    private bool _paused;
    private readonly int _intRegBase;

    public RPTimer(IRPChip rpchip, string name, int timerIrqBase)
        : base(rpchip, name)
    {
        TimerIrqBase = timerIrqBase;
        _clock = rpchip.Clock;
        switch (rpchip.Identifier)
        {
            case "rp2040":
                _intRegBase = 0x34;
                break;
            case "rp2350":
                _intRegBase = 0x3c;
                break;
            default:
                throw new InvalidOperationException("Unknown rpchip identifier");
        }

        _alarms =
        [
            new RPTimerAlarm(this, ALARM_0, 0),
            new RPTimerAlarm(this, ALARM_1, 1),
            new RPTimerAlarm(this, ALARM_2, 2),
            new RPTimerAlarm(this, ALARM_3, 3),
        ];
        foreach (var alarm in _alarms)
        {
            alarm.ClockAlarm = _clock.CreateAlarm(alarm.Fire);
        }
    }

    public int TimerIrqBase { get; }

    public int IntStatus => (_intRaw & _intEnable) | _intForce;

    public override uint ReadUint32(uint offset)
    {
        // `time` (µs since boot) is computed only in the cases that need it
        // (TIMELR/TIMERAWH/TIMERAWL; TIMEHR returns the value latched by a prior TIMELR),
        // not up front — reading it costs a division against the nanosecond counter, and
        // most reads here (ALARM*/PAUSE/INTR-INTS/ARMED) never need it.
        switch (offset)
        {
            case TIMEHR:
                return Js.ToUint32(_latchedTimeHigh);

            // (kept from rp2350js: the time is the simulated time's microseconds, whatever TICKS' TIMER0 or TIMER1
            // generator holds; the silicon's counts the ticks it gives)
            case TIMELR:
            {
                var time = _clock.Nanos / 1000;
                _latchedTimeHigh = Math.Floor(time / 4294967296.0);
                return Js.ToUint32(time);
            }

            case TIMERAWH:
            {
                var time = _clock.Nanos / 1000;
                return Js.ToUint32(Math.Floor(time / 4294967296.0));
            }

            case TIMERAWL:
            {
                var time = _clock.Nanos / 1000;
                return Js.ToUint32(time);
            }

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

            case ARMED:
                return (uint)(
                    (_alarms[0].Armed ? _alarms[0].BitValue : 0) |
                    (_alarms[1].Armed ? _alarms[1].BitValue : 0) |
                    (_alarms[2].Armed ? _alarms[2].BitValue : 0) |
                    (_alarms[3].Armed ? _alarms[3].BitValue : 0));
        }

        switch (offset - (long)_intRegBase)
        {
            case INTR:
                return (uint)_intRaw;
            case INTE:
                return (uint)_intEnable;
            case INTF:
                return (uint)_intForce;
            case INTS:
                return (uint)IntStatus;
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
                // Float64 keeps the uint32 delta exact in the C build (an int32_t local
                // would go negative past 2^31 µs) and keeps the nanosecond multiply in
                // double precision (1000.0 — a delta of 2.5 s is 2.5e9 ns, past INT32_MAX).
                var nowNanos = _clock.Nanos;
                var nowMicros = Math.Floor(nowNanos / 1000);
                double deltaMicros = Js.ToUint32(value - nowMicros);
                var deltaNanos = deltaMicros * 1000.0 - (nowNanos - nowMicros * 1000.0);
                alarm.Armed = true;
                alarm.TargetMicros = value;
                alarm.ClockAlarm.Schedule(deltaNanos > 0 ? deltaNanos : 0);
                return;
            }

            case ARMED:
                foreach (var alarm in _alarms)
                {
                    if ((RawWriteValue & alarm.BitValue) != 0)
                    {
                        DisarmAlarm(alarm);
                    }
                }

                return;
            case PAUSE:
                _paused = (value & 1) != 0;
                if (_paused)
                {
                    Warn("Unimplemented Timer Pause");
                }

                // TODO actually pause the timer
                // (kept from rp2350js: PAUSE only warns; the silicon's counter stops)
                return;
        }

        switch (offset - (long)_intRegBase)
        {
            case INTR:
                _intRaw &= ~unchecked((int)RawWriteValue);
                CheckInterrupts();
                return;
            case INTE:
                _intEnable = (int)(value & 0xf);
                CheckInterrupts();
                return;
            case INTF:
                _intForce = (int)(value & 0xf);
                CheckInterrupts();
                return;
        }

        base.WriteUint32(offset, value);
    }

    public void FireAlarm(int index)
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
            Rpchip.SetInterrupt(TimerIrqBase + i, (intStatus & (1 << i)) != 0);
        }
    }

    private static void DisarmAlarm(RPTimerAlarm alarm)
    {
        alarm.ClockAlarm.Cancel();
        alarm.Armed = false;
    }
}
