// Ported to C# from wokwi/rp2040js src/peripherals/watchdog.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// scratch registers a uint[8], as the Uint32Array; onWatchdogTrigger, a field holding a function the program's harness
// may replace, is the property OnWatchdogTrigger. Nothing else. Kept from rp2040js (docs/contributing/chipsim-rp2.md's
// kept table): once the timer reaches 0 with the watchdog still enabled (the default handler only warns), the periodic
// alarm's next delta is 0 cycles, so it fires again at the same instant for ever, and a run hangs there as Node's does.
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

/// <summary>
/// rp2040js's watchdog: its timer counts down at the tick's rate (<see cref="Timer"/>, a decrementing
/// <see cref="Timer32"/>) and triggers when it reaches 0, or at once on CTRL's TRIGGER; the scratch registers; the
/// reason of the last trigger.
/// </summary>
public sealed class RPWatchdog : BasePeripheral
{
    private const uint CTRL = 0x00; // Control register
    private const uint LOAD = 0x04; // Load the watchdog timer.
    private const uint REASON = 0x08; // Logs the reason for the last reset.
    private const uint SCRATCH0 = 0x0c; // Scratch register
    private const uint SCRATCH1 = 0x10; // Scratch register
    private const uint SCRATCH2 = 0x14; // Scratch register
    private const uint SCRATCH3 = 0x18; // Scratch register
    private const uint SCRATCH4 = 0x1c; // Scratch register
    private const uint SCRATCH5 = 0x20; // Scratch register
    private const uint SCRATCH6 = 0x24; // Scratch register
    private const uint SCRATCH7 = 0x28; // Scratch register
    private const uint TICK = 0x2c; // Controls the tick generator

    // CTRL bits:
    private const uint TRIGGER = 1u << 31;
    private const uint ENABLE = 1 << 30;
    private const uint PAUSE_DBG1 = 1 << 26;
    private const uint PAUSE_DBG0 = 1 << 25;
    private const uint PAUSE_JTAG = 1 << 24;
    private const uint TIME_MASK = 0xffffff;
    private const int TIME_SHIFT = 0;

    // LOAD bits
    private const uint LOAD_MASK = 0xffffff;
    private const int LOAD_SHIFT = 0;

    // REASON bits:
    private const uint FORCE = 1 << 1;
    private const uint TIMER = 1 << 0;

    // TICK bits:
    private const uint COUNT_MASK = 0x1ff;
    private const int COUNT_SHIFT = 11;
    private const uint RUNNING = 1 << 10;
    private const uint TICK_ENABLE = 1 << 9;
    private const uint CYCLES_MASK = 0x1ff;
    private const int CYCLES_SHIFT = 0;

    private const double TICK_FREQUENCY = 2_000_000; // Actually 1 MHz, but due to errata RP2040-E1, the timer is decremented twice per tick

    private bool _enable;
    private bool _tickEnable = true;
    private uint _reason;
    private bool _pauseDbg0 = true;
    private bool _pauseDbg1 = true;
    private bool _pauseJtag = true;

    // User provided
    public RPWatchdog(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        ArgumentNullException.ThrowIfNull(rp2040);
        OnWatchdogTrigger = () => Rp2040.Logger.Warn(Name, "Watchdog triggered, but no reset handler provided");
        Timer = new Timer32(rp2040.Clock, TICK_FREQUENCY);
        Timer.Mode = TimerMode.Decrement;
        Timer.Enable = false;
        // kept from rp2040js: once it has fired with the watchdog still enabled, Timer32PeriodicAlarm reschedules it 0 cycles
        // on (the counter reads 2^32, and (2^32 + 2^32) >>> 0 is 0), so it fires at the same instant for ever (the silicon
        // resets the chip, or the handler does)
        Alarm = new Timer32PeriodicAlarm(Timer, () =>
        {
            _reason = TIMER;
            OnWatchdogTrigger?.Invoke();
        });
        Alarm.Target = 0;
        Alarm.Enable = false;
    }

    public Timer32 Timer { get; }

    public Timer32PeriodicAlarm Alarm { get; }

    public uint[] ScratchData { get; } = new uint[8];

    /// <summary>Called when the watchdog triggers - override with your own soft reset implementation</summary>
    public Action? OnWatchdogTrigger { get; set; }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case CTRL:
                return (Timer.Enable ? ENABLE : 0) |
                    (_pauseDbg0 ? PAUSE_DBG0 : 0) |
                    (_pauseDbg1 ? PAUSE_DBG1 : 0) |
                    (_pauseJtag ? PAUSE_JTAG : 0) |
                    ((Timer.Counter & TIME_MASK) << TIME_SHIFT);

            case REASON:
                return _reason;

            case SCRATCH0:
            case SCRATCH1:
            case SCRATCH2:
            case SCRATCH3:
            case SCRATCH4:
            case SCRATCH5:
            case SCRATCH6:
            case SCRATCH7:
                return ScratchData[(offset - SCRATCH0) >> 2];

            case TICK:
                // TODO COUNT bits
                // kept from rp2040js: TICK's COUNT reads 0 (the silicon counts the tick's cycles down there)
                return _tickEnable ? RUNNING | TICK_ENABLE : 0;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case CTRL:
                if ((bits & TRIGGER) != 0)
                {
                    _reason = FORCE;
                    OnWatchdogTrigger?.Invoke();
                }

                _enable = (bits & ENABLE) != 0;
                Timer.Enable = _enable && _tickEnable;
                Alarm.Enable = _enable && _tickEnable;
                _pauseDbg0 = (bits & PAUSE_DBG0) != 0;
                _pauseDbg1 = (bits & PAUSE_DBG1) != 0;
                _pauseJtag = (bits & PAUSE_JTAG) != 0;
                break;

            case LOAD:
                Timer.Set((bits >> LOAD_SHIFT) & LOAD_MASK);
                break;

            case SCRATCH0:
            case SCRATCH1:
            case SCRATCH2:
            case SCRATCH3:
            case SCRATCH4:
            case SCRATCH5:
            case SCRATCH6:
            case SCRATCH7:
                ScratchData[(offset - SCRATCH0) >> 2] = bits;
                break;

            case TICK:
                _tickEnable = (bits & TICK_ENABLE) != 0;
                Timer.Enable = _enable && _tickEnable;
                Alarm.Enable = _enable && _tickEnable;
                // TODO - handle CYCLES (tick also affectes timer)
                // kept from rp2040js: TICK's CYCLES is not used: the timer runs at 2 MHz whatever the tick's divisor
                // (the silicon decrements it each tick: clk_ref / CYCLES, twice by its erratum RP2040-E1)
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
