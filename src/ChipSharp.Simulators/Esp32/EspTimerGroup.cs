using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// A timer group, TIMG0 or TIMG1, of the ESP32 (TRM v5, chapters 18 Timer Group and 19 Watchdog Timers) or the ESP32-S3
/// (TRM, chapters 11 and 12), registers by the SVDs: its two general-purpose timers and its watchdog (MWDT).
/// <para>
/// A timer (TnCONFIG: EN, INCREASE, AUTORELOAD, DIVIDER (0 counts as 65536, 1 as 2), ALARM_EN; the S3's USE_XTAL) counts
/// its clock (APB, or the S3's XTAL with USE_XTAL) over the divider, up or down, 64 bits on the ESP32 and 54 on the S3;
/// TnUPDATE latches the count into TnLO and TnHI (the S3's UPDATE bit reads 0 once it has); TnLOAD loads TnLOADLO and
/// TnLOADHI. At the alarm (TnALARMLO, TnALARMHI, with ALARM_EN) it sets INT_RAW_TIMERS' bit, clears ALARM_EN and, with
/// AUTORELOAD, reloads. INT_ST_TIMERS' bits are the interrupt sources TGn_T0 and TGn_T1 (the ESP32's level ones while
/// TnCONFIG's LEVEL_INT_EN is set).
/// </para>
/// <para>
/// The watchdog has four stages, each with its timeout (WDTCONFIG2-5, in cycles of APB over WDTCONFIG1's prescaler) and
/// its action (WDTCONFIG0's STG0-3: none, an interrupt, a CPU reset, a system reset); a write of WDTFEED starts stage 0
/// again. The registers change only while WDTWPROTECT holds 0x50D83AA1. The ROM leaves MWDT0 running in flash boot mode
/// (WDT_FLASHBOOT_MOD_EN): stage 0 resets the system 26 000 000 cycles after the start (0.65 s at the ROM's 40 MHz), unless
/// the program clears the mode; MWDT1 is off. A reset stops the run as a failure; the interrupt is INT_RAW_TIMERS' WDT
/// bit, the source TGn_WDT (on the ESP32 with WDT_LEVEL_INT_EN).
/// </para>
/// </summary>
internal sealed class EspTimerGroup
{
    private readonly SimulatedChip _chip;
    private readonly int _group;
    private readonly bool _s3;
    private readonly Func<long> _apbHertz;
    private readonly Action<string> _reset;
    private readonly uint[] _config = new uint[2];
    private readonly ulong[] _base = new ulong[2];
    private readonly long[] _since = new long[2];
    private readonly double[] _fraction = new double[2];
    private readonly uint[] _latchLow = new uint[2], _latchHigh = new uint[2];
    private readonly uint[] _alarmLow = new uint[2], _alarmHigh = new uint[2];
    private readonly uint[] _loadLow = new uint[2], _loadHigh = new uint[2];
    private readonly uint[] _wdt = [0x4C000, 0x10000, 0x18C_BA80, 0x7FF_FFFF, 0xF_FFFF, 0xF_FFFF];
    private readonly Dictionary<uint, uint> _other = [];
    private uint _key = EspXtensaMap.WatchdogKey;
    private int _stage;
    private long _stageStart;
    private uint _enable;

    public EspTimerGroup(SimulatedChip chip, int group, bool s3, Func<long> apbHertz, Action<string> reset)
    {
        _chip = chip;
        _group = group;
        _s3 = s3;
        _apbHertz = apbHertz;
        _reset = reset;
        _config[0] = _config[1] = 0x6000_2000;
        if (group != 0)
        {
            _wdt[0] = 0x48000; // the ROM leaves only MWDT0's flash boot protection on
        }
    }

    /// <summary>INT_RAW_TIMERS: T0, T1, WDT.</summary>
    public uint Raw { get; private set; }

    private uint IntOffset => _s3 ? 0x70u : 0x98u;

    private ulong CountMask => _s3 ? (1UL << 54) - 1 : ulong.MaxValue;

    /// <summary>The interrupt sources TGn_T0_LEVEL and TGn_T1_LEVEL.</summary>
    public bool TimerPending(int timer) => (Raw & _enable & (1u << timer)) != 0 && (_s3 || (_config[timer] & (1u << 11)) != 0);

    /// <summary>The interrupt source TGn_WDT_LEVEL.</summary>
    public bool WatchdogPending => (Raw & _enable & 4) != 0 && (_s3 || (_wdt[0] & (1u << 21)) != 0);

    private bool Flashboot => (_wdt[0] & (1u << 14)) != 0;

    private bool WatchdogRunning => (_wdt[0] & (1u << 31)) != 0 || Flashboot;

    private int Action(int stage) => stage == 0 && Flashboot && (_wdt[0] & (1u << 31)) == 0
        ? 3
        : (int)(_wdt[0] >> (29 - 2 * stage)) & 3;

    private double TicksPerWatchdogCycle
    {
        get
        {
            var prescale = _wdt[1] >> 16;
            return SimulatedChip.TicksPerSecond * (double)(prescale == 0 ? 0x10000 : prescale) / _apbHertz();
        }
    }

    private long WatchdogEnd =>
        _stageStart + Math.Max(1, (long)Math.Ceiling(Math.Max(_wdt[2 + _stage], 1u) * TicksPerWatchdogCycle));

    private bool Counting(int t) => (_config[t] & (1u << 31)) != 0;

    private bool Up(int t) => (_config[t] & (1u << 30)) != 0;

    /// <summary>A timer's clock over its divider, in ticks a count.</summary>
    private double TicksPerCount(int t)
    {
        var divider = (_config[t] >> 13) & 0xFFFF;
        divider = divider switch { 0 => 0x10000, 1 => 2, _ => divider };
        double clock = _s3 && (_config[t] & (1u << 9)) != 0 ? EspXtensaMap.XtalHz : _apbHertz();
        return SimulatedChip.TicksPerSecond * divider / clock;
    }

    /// <summary>The count of timer <paramref name="t"/> now.</summary>
    public ulong Count(int t)
    {
        if (!Counting(t))
        {
            return _base[t];
        }

        var counts = (ulong)((_chip.Ticks - _since[t] + _fraction[t]) / TicksPerCount(t));
        return (Up(t) ? _base[t] + counts : _base[t] - counts) & CountMask;
    }

    /// <summary>Restarts the count of timer <paramref name="t"/> from its value now (its clock or direction changes).</summary>
    private void Rebase(int t)
    {
        if (Counting(t))
        {
            var elapsed = _chip.Ticks - _since[t] + _fraction[t];
            var per = TicksPerCount(t);
            var counts = Math.Floor(elapsed / per);
            _base[t] = (Up(t) ? _base[t] + (ulong)counts : _base[t] - (ulong)counts) & CountMask;
            _fraction[t] = elapsed - counts * per;
        }
        else
        {
            _fraction[t] = 0;
        }

        _since[t] = _chip.Ticks;
    }

    private ulong Alarm(int t) => (((ulong)_alarmHigh[t] << 32) | _alarmLow[t]) & CountMask;

    /// <summary>The tick timer <paramref name="t"/> reaches its alarm, or long.MaxValue.</summary>
    private long AlarmTick(int t)
    {
        if (!Counting(t) || (_config[t] & (1u << 10)) == 0)
        {
            return long.MaxValue;
        }

        var now = Count(t);
        var alarm = Alarm(t);
        var ahead = Up(t) ? (alarm - now) & CountMask : (now - alarm) & CountMask;
        if (Up(t) ? alarm <= now : alarm >= now)
        {
            return _chip.Ticks; // passed already: at once, as the chip's comparator (count >= alarm) has it
        }

        var elapsed = _chip.Ticks - _since[t] + _fraction[t];
        var per = TicksPerCount(t);
        var countsSoFar = Math.Floor(elapsed / per);
        return _since[t] + (long)Math.Ceiling((countsSoFar + ahead) * per - _fraction[t]);
    }

    /// <summary>The tick of the next event (an alarm, a watchdog stage), or long.MaxValue.</summary>
    public long NextEvent => Math.Min(Math.Min(AlarmTick(0), AlarmTick(1)), NextWatchdogEvent);

    /// <summary>The watchdog's next stage, or long.MaxValue.</summary>
    public long NextWatchdogEvent => WatchdogRunning ? WatchdogEnd : long.MaxValue;

    /// <summary>The tick of the next alarm whose interrupt is enabled, or long.MaxValue.</summary>
    public long NextInterruptEvent => Math.Min((_enable & 1) != 0 ? AlarmTick(0) : long.MaxValue, (_enable & 2) != 0 ? AlarmTick(1) : long.MaxValue);

    public void Advance()
    {
        for (var t = 0; t < 2; t++)
        {
            if (AlarmTick(t) <= _chip.Ticks)
            {
                Raw |= 1u << t;
                _config[t] &= ~(1u << 10);
                if ((_config[t] & (1u << 29)) != 0)
                {
                    Rebase(t);
                    _base[t] = (((ulong)_loadHigh[t] << 32) | _loadLow[t]) & CountMask;
                }
            }
        }

        while (WatchdogRunning && WatchdogEnd <= _chip.Ticks)
        {
            var at = WatchdogEnd;
            var action = Action(_stage);
            if (action == 1)
            {
                Raw |= 4;
            }
            else if (action >= 2)
            {
                var hint = _stage == 0 && Flashboot && (_wdt[0] & (1u << 31)) == 0
                    ? string.Create(CultureInfo.InvariantCulture,
                        $"; the ROM leaves its flash boot protection on: clear WDT_FLASHBOOT_MOD_EN (TIMG{_group}_WDTCONFIG0 bit 14)")
                    : "";
                _reset(string.Create(CultureInfo.InvariantCulture,
                    $"the timer group {_group} watchdog (MWDT{_group}) reset the chip (stage {_stage}: " +
                    $"{(action == 2 ? "CPU reset" : "system reset")}): the program did not feed it or turn it off{hint}"));
                return;
            }

            _stage = (_stage + 1) & 3;
            _stageStart = at;
        }
    }

    public uint Read(uint offset)
    {
        switch (offset)
        {
            case 0x00 or 0x24:
                return _config[offset / 0x24];
            case 0x04 or 0x28:
                return _latchLow[offset / 0x24];
            case 0x08 or 0x2C:
                return _latchHigh[offset / 0x24];
            case 0x0C or 0x30:
                return 0;
            case 0x10 or 0x34:
                return _alarmLow[offset / 0x24];
            case 0x14 or 0x38:
                return _alarmHigh[offset / 0x24];
            case 0x18 or 0x3C:
                return _loadLow[offset / 0x24];
            case 0x1C or 0x40:
                return _loadHigh[offset / 0x24];
            case >= 0x48 and <= 0x5C:
                return _wdt[(offset - 0x48) / 4];
            case 0x64:
                return _key;
            case 0x68:
                return _other.GetValueOrDefault(offset, 0x13000u) | (1u << 15); // RTC_CALI_RDY
            case 0xF8:
                return _s3 ? 0x0200_3071u : 0x0160_4290u;
        }

        if (offset == IntOffset)
        {
            return _enable;
        }

        if (offset == IntOffset + 4)
        {
            return Raw;
        }

        if (offset == IntOffset + 8)
        {
            return Raw & _enable;
        }

        return _other.GetValueOrDefault(offset);
    }

    public void Write(uint offset, uint value)
    {
        var unlocked = _key == EspXtensaMap.WatchdogKey;
        switch (offset)
        {
            case 0x00 or 0x24:
            {
                var t = (int)offset / 0x24;
                Rebase(t);
                _config[t] = value;
                _since[t] = _chip.Ticks;
                return;
            }
            case 0x0C or 0x30:
            {
                var t = (int)offset / 0x24;
                var count = Count(t);
                _latchLow[t] = (uint)count;
                _latchHigh[t] = (uint)(count >> 32);
                return;
            }
            case 0x10 or 0x34:
                _alarmLow[offset / 0x24] = value;
                return;
            case 0x14 or 0x38:
                _alarmHigh[offset / 0x24] = _s3 ? value & 0x3F_FFFF : value;
                return;
            case 0x18 or 0x3C:
                _loadLow[offset / 0x24] = value;
                return;
            case 0x1C or 0x40:
                _loadHigh[offset / 0x24] = _s3 ? value & 0x3F_FFFF : value;
                return;
            case 0x20 or 0x44:
            {
                var t = (int)offset / 0x24;
                _base[t] = (((ulong)_loadHigh[t] << 32) | _loadLow[t]) & CountMask;
                _since[t] = _chip.Ticks;
                _fraction[t] = 0;
                return;
            }
            case >= 0x48 and <= 0x5C:
                if (unlocked)
                {
                    var wasRunning = WatchdogRunning;
                    _wdt[(offset - 0x48) / 4] = value;
                    if (!wasRunning && WatchdogRunning)
                    {
                        _stage = 0;
                        _stageStart = _chip.Ticks;
                    }
                }

                return;
            case 0x60:
                if (unlocked)
                {
                    _stage = 0;
                    _stageStart = _chip.Ticks;
                }

                return;
            case 0x64:
                _key = value;
                return;
        }

        if (offset == IntOffset)
        {
            _enable = value & 7;
        }
        else if (offset == IntOffset + 0xC)
        {
            Raw &= ~value;
        }
        else
        {
            _other[offset] = value;
        }
    }
}
