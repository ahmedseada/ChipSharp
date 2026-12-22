// Ported to C# from c1570/rp2350js src/peripherals/watchdog.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the
// scratch registers a uint[8], as the Uint32Array); the alarm's callback is the method Fire (the TypeScript passes the
// block as an AlarmCallback); onWatchdogTrigger, a field holding a function the chip and a harness may replace, is the
// property OnWatchdogTrigger; transferState (the save state) is not ported. Nothing else.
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

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's WATCHDOG: a 24-bit down counter (Timer32, twice per microsecond), its trigger, the reason and the eight
/// scratch registers, which survive its reset.
/// </summary>
public sealed class RPWatchdog : BasePeripheral<IRPChip>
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
    private const long TRIGGER = 1L << 31;
    private const int ENABLE = 1 << 30;
    private const int PAUSE_DBG1 = 1 << 26;
    private const int PAUSE_DBG0 = 1 << 25;
    private const int PAUSE_JTAG = 1 << 24;
    private const int TIME_MASK = 0xffffff;
    private const int TIME_SHIFT = 0;

    // LOAD bits
    private const uint LOAD_MASK = 0xffffff;
    private const int LOAD_SHIFT = 0;

    // REASON bits:
    private const int FORCE = 1 << 1;
    private const int TIMER = 1 << 0;

    // TICK bits:
    private const uint RUNNING = 1 << 10;
    private const int TICK_ENABLE = 1 << 9;

    // kept from rp2350js: the counter goes down twice a microsecond, RP2040-E1's double decrement; the RP2350's counts
    // once per tick
    private const double TICK_FREQUENCY = 2_000_000; // Actually 1 MHz, but due to errata RP2040-E1, the timer is decremented twice per tick

    private bool _enable;
    private bool _tickEnable = true;
    private int _reason;
    private bool _pauseDbg0 = true;
    private bool _pauseDbg1 = true;
    private bool _pauseJtag = true;

    // User provided
    public RPWatchdog(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
        OnWatchdogTrigger = () => Rpchip.Logger.Warn(Name, "Watchdog triggered, but no reset handler provided");
        Timer = new Timer32("RPWatchdog_timer", rpchip.Clock, TICK_FREQUENCY);
        Timer.Mode = TimerMode.Decrement;
        Timer.Enable = false;
        // 24-bit down-counter, not Timer32's 32-bit default (same as SysTick in
        // ppb.ts) — needed for the alarm's modulo-wrap math to schedule correctly.
        Timer.Top = TIME_MASK;
        Alarm = new Timer32PeriodicAlarm("RPWatchdog_alarm", Timer, Fire, rpchip.ConsoleWarn);
        Alarm.Target = 0;
        Alarm.Enable = false;
    }

    public Timer32 Timer { get; }

    public Timer32PeriodicAlarm Alarm { get; }

    public uint[] ScratchData { get; } = new uint[8];

    /// <summary>Called when the watchdog triggers - override with your own soft reset implementation</summary>
    public Action? OnWatchdogTrigger { get; set; }

    public void Fire()
    {
        _reason = TIMER;
        OnWatchdogTrigger?.Invoke();
    }

    /// <summary>
    /// Resets CTRL/LOAD/TICK/REASON, but leaves `scratchData` untouched: per the
    /// datasheet (§12.9.5), scratch survives a watchdog-triggered reset — only a
    /// POWMAN chip-level reset or `rst_n_run` clears it — since the bootrom's
    /// vectored-boot info must survive exactly the reset the watchdog caused.
    /// </summary>
    public void Reset()
    {
        _enable = false;
        _tickEnable = true;
        _reason = 0;
        _pauseDbg0 = true;
        _pauseDbg1 = true;
        _pauseJtag = true;
        Timer.Enable = false;
        Timer.Set(0);
        Alarm.Enable = false;
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case CTRL:
                return unchecked((uint)(
                    (Timer.Enable ? ENABLE : 0) |
                    (_pauseDbg0 ? PAUSE_DBG0 : 0) |
                    (_pauseDbg1 ? PAUSE_DBG1 : 0) |
                    (_pauseJtag ? PAUSE_JTAG : 0) |
                    (((int)Timer.Counter & TIME_MASK) << TIME_SHIFT)));

            case REASON:
                return (uint)_reason;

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
                // (kept from rp2350js: TICK's COUNT reads 0 and its CYCLES is ignored; the silicon's watchdog counts the
                // ticks of its tick generator)
                return _tickEnable ? RUNNING | TICK_ENABLE : 0;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case CTRL:
                if ((value & TRIGGER) != 0)
                {
                    _reason = FORCE;
                    OnWatchdogTrigger?.Invoke();
                }

                _enable = (value & ENABLE) != 0;
                Timer.Enable = _enable && _tickEnable;
                Alarm.Enable = _enable && _tickEnable;
                _pauseDbg0 = (value & PAUSE_DBG0) != 0;
                _pauseDbg1 = (value & PAUSE_DBG1) != 0;
                _pauseJtag = (value & PAUSE_JTAG) != 0;
                break;

            case LOAD:
                Timer.Set((unchecked((uint)value) >> LOAD_SHIFT) & LOAD_MASK);
                break;

            case SCRATCH0:
            case SCRATCH1:
            case SCRATCH2:
            case SCRATCH3:
            case SCRATCH4:
            case SCRATCH5:
            case SCRATCH6:
            case SCRATCH7:
                ScratchData[(offset - SCRATCH0) >> 2] = unchecked((uint)value);
                break;

            case TICK:
                _tickEnable = (value & TICK_ENABLE) != 0;
                Timer.Enable = _enable && _tickEnable;
                Alarm.Enable = _enable && _tickEnable;
                // TODO - handle CYCLES (tick also affectes timer)
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
