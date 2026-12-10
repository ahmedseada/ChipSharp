namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// Where a chip's PCNT has its registers, from its base, and which GPIO matrix signals its units read: the ESP32's (TRM
/// v5, chapter 23: 8 units), the ESP32-S3's (TRM v1, chapter 38: 4) and the ESP32-C6's (TRM v1, chapter 31: 4), all one
/// design.
/// </summary>
internal sealed record EspPcntLayout(int Units, uint Count, uint IntRaw, uint Status, uint Ctrl, uint CtrlReset,
    Func<int, int> Signal)
{
    /// <summary>The ESP32's: CNT at 0x60, INT_RAW at 0x80, STATUS at 0x90, CTRL at 0xB0 (reset 0x5555: every counter held at 0); unit u's channel 0 signal 39 + 4u (units 0-4) or 71 + 4(u - 5).</summary>
    public static EspPcntLayout Esp32 { get; } = new(8, 0x60, 0x80, 0x90, 0xB0, 0x5555,
        unit => unit < 5 ? 39 + 4 * unit : 71 + 4 * (unit - 5));

    /// <summary>The ESP32-S3's: CNT at 0x30, INT_RAW at 0x40, STATUS at 0x50, CTRL at 0x60 (reset 1); signal 33 + 4u.</summary>
    public static EspPcntLayout Esp32s3 { get; } = new(4, 0x30, 0x40, 0x50, 0x60, 0x1, unit => 33 + 4 * unit);

    /// <summary>The ESP32-C6's: as the S3's, its signals 101 + 4u.</summary>
    public static EspPcntLayout Esp32c6 { get; } = new(4, 0x30, 0x40, 0x50, 0x60, 0x1, unit => 101 + 4 * unit);
}

/// <summary>
/// An Espressif pulse counter (PCNT), as the TRMs describe it: units of a 16-bit signed counter and two channels; a
/// channel's signal input (a GPIO matrix signal: <see cref="EspPcntLayout.Signal"/> + the channel, its control input + 2)
/// adds 1, takes 1 or does nothing at each of its edges (CONF0's POS_MODE and NEG_MODE: 1, 2, else nothing), which its
/// control input's level changes (LCTRL_MODE and HCTRL_MODE: 0 as it is, 1 the other way, 2 and 3 nothing; a control
/// input no pin drives is low). The input filter (FILTER_EN, FILTER_THRES in APB cycles: the reset's 16) drops an edge
/// that comes sooner than that after the one before on the same input (a pulse that short). The watch points (each
/// enabled by its CONF0 bit): the high limit (the count at or above CNT_H_LIM puts it back to 0), the low limit (at or
/// below CNT_L_LIM, the same), thresholds 0 and 1 (the count equal to CNT_THRES0, CNT_THRES1) and zero (the count back
/// at 0); each sets the unit's INT_RAW bit and its STATUS latch. CTRL: a unit's PLUS_CNT_RST (bit 2u) holds its counter
/// at 0, CNT_PAUSE (2u + 1) freezes it. An edge is a change of a pin's level the chip sees (<see cref="Edge"/>), at once:
/// the GPIO matrix's two-cycle synchronisation is not modelled. The interrupt (INT_RAW and INT_ENA) is a source of the
/// interrupt matrix (<see cref="InterruptPending"/>).
/// </summary>
internal sealed class EspPcnt
{
    private const uint ResetValue0 = 0x3C10; // CONF0: FILTER_THRES 16, FILTER_EN, the zero and limit events enabled

    private readonly SimulatedChip _chip;
    private readonly EspPcntLayout _layout;
    private readonly Func<int, int> _inputPin;
    private readonly Func<int, bool> _level;
    private readonly Func<long> _apbHertz;
    private readonly uint[] _conf0;
    private readonly uint[] _conf1;
    private readonly uint[] _conf2;
    private readonly short[] _count;
    private readonly uint[] _status;
    private readonly long[,] _lastEdge;
    private uint _intRaw, _intEna, _ctrl;

    /// <param name="chip">The chip, for the time.</param>
    /// <param name="layout">Its registers and signals.</param>
    /// <param name="inputPin">The pin a GPIO matrix input signal reads (≥ 0), or a negative number for none.</param>
    /// <param name="level">A pin's level.</param>
    /// <param name="apbHertz">The APB's clock, which the filter counts.</param>
    public EspPcnt(SimulatedChip chip, EspPcntLayout layout, Func<int, int> inputPin, Func<int, bool> level, Func<long> apbHertz)
    {
        _chip = chip;
        _layout = layout;
        _inputPin = inputPin;
        _level = level;
        _apbHertz = apbHertz;
        _conf0 = new uint[layout.Units];
        _conf1 = new uint[layout.Units];
        _conf2 = new uint[layout.Units];
        _count = new short[layout.Units];
        _status = new uint[layout.Units];
        _lastEdge = new long[layout.Units, 2];
        Reset();
    }

    /// <summary>Called when the interrupt's state may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>Whether its clock is on: off, it counts nothing (the chip's peripheral clock register).</summary>
    public Func<bool> ClockOn { get; set; } = () => true;

    /// <summary>The interrupt source: a unit's INT_RAW bit with its INT_ENA bit.</summary>
    public bool InterruptPending => (_intRaw & _intEna) != 0;

    /// <summary>Every register as the reset leaves it.</summary>
    public void Reset()
    {
        Array.Fill(_conf0, ResetValue0);
        Array.Clear(_conf1);
        Array.Clear(_conf2);
        Array.Clear(_count);
        Array.Clear(_status);
        for (var unit = 0; unit < _layout.Units; unit++)
        {
            _lastEdge[unit, 0] = long.MinValue / 2;
            _lastEdge[unit, 1] = long.MinValue / 2;
        }

        _intRaw = 0;
        _intEna = 0;
        _ctrl = _layout.CtrlReset;
        Changed?.Invoke();
    }

    public uint Read(uint offset)
    {
        if (offset < 0xC * (uint)_layout.Units)
        {
            var unit = (int)(offset / 0xC);
            return (offset % 0xC) switch
            {
                0 => _conf0[unit],
                4 => _conf1[unit],
                _ => _conf2[unit],
            };
        }

        if (offset - _layout.Count < 4 * (uint)_layout.Units)
        {
            return (ushort)_count[(offset - _layout.Count) / 4];
        }

        if (offset - _layout.Status < 4 * (uint)_layout.Units)
        {
            return _status[(offset - _layout.Status) / 4];
        }

        return offset switch
        {
            _ when offset == _layout.IntRaw => _intRaw,
            _ when offset == _layout.IntRaw + 4 => _intRaw & _intEna,
            _ when offset == _layout.IntRaw + 8 => _intEna,
            _ when offset == _layout.Ctrl => _ctrl,
            _ => 0,
        };
    }

    public void Write(uint offset, uint value)
    {
        if (offset < 0xC * (uint)_layout.Units)
        {
            var unit = (int)(offset / 0xC);
            switch (offset % 0xC)
            {
                case 0:
                    _conf0[unit] = value;
                    break;
                case 4:
                    _conf1[unit] = value;
                    break;
                default:
                    _conf2[unit] = value;
                    break;
            }

            return;
        }

        var all = (1u << _layout.Units) - 1;
        if (offset == _layout.IntRaw + 8)
        {
            _intEna = value & all;
        }
        else if (offset == _layout.IntRaw + 12)
        {
            _intRaw &= ~value;
        }
        else if (offset == _layout.Ctrl)
        {
            _ctrl = value;
            for (var unit = 0; unit < _layout.Units; unit++)
            {
                if ((_ctrl & (1u << (2 * unit))) != 0)
                {
                    _count[unit] = 0;
                }
            }
        }

        Changed?.Invoke();
    }

    /// <summary>A pin's level changed to <paramref name="high"/>: each channel whose signal input reads it acts on the edge.</summary>
    public void Edge(int pin, bool high)
    {
        if (!ClockOn())
        {
            return;
        }

        for (var unit = 0; unit < _layout.Units; unit++)
        {
            for (var channel = 0; channel < 2; channel++)
            {
                if (_inputPin(_layout.Signal(unit) + channel) == pin)
                {
                    Count(unit, channel, high);
                }
            }
        }
    }

    private void Count(int unit, int channel, bool rising)
    {
        var conf0 = _conf0[unit];
        var now = _chip.Ticks;
        var last = _lastEdge[unit, channel];
        _lastEdge[unit, channel] = now;
        if ((conf0 & (1u << 10)) != 0)
        {
            // FILTER_EN: a pulse shorter than FILTER_THRES APB cycles is not seen
            var threshold = (long)(conf0 & 0x3FF) * SimulatedChip.TicksPerSecond / Math.Max(_apbHertz(), 1);
            if (now - last < threshold)
            {
                return;
            }
        }

        if ((_ctrl & (3u << (2 * unit))) != 0)
        {
            return; // held at 0 (PLUS_CNT_RST) or paused (CNT_PAUSE)
        }

        var shift = 16 + 8 * channel; // NEG_MODE, POS_MODE, HCTRL_MODE, LCTRL_MODE: 2 bits each from bit 16 (channel 0) or 24
        var mode = (int)((conf0 >> (shift + (rising ? 2 : 0))) & 3);
        var step = mode switch { 1 => 1, 2 => -1, _ => 0 };
        var control = _inputPin(_layout.Signal(unit) + 2 + channel) is var pin and >= 0 && _level(pin);
        var modifier = (int)((conf0 >> (shift + (control ? 4 : 6))) & 3);
        step = modifier switch { 0 => step, 1 => -step, _ => 0 };
        if (step == 0)
        {
            return;
        }

        var count = _count[unit] + step;
        var events = 0u;
        var high = (short)(_conf2[unit] & 0xFFFF);
        var low = (short)(_conf2[unit] >> 16);
        if ((conf0 & (1u << 12)) != 0 && step > 0 && count >= high)
        {
            count = 0;
            events |= 1u << 5; // H_LIM
        }
        else if ((conf0 & (1u << 13)) != 0 && step < 0 && count <= low)
        {
            count = 0;
            events |= 1u << 4; // L_LIM
        }
        else
        {
            if ((conf0 & (1u << 14)) != 0 && count == (short)(_conf1[unit] & 0xFFFF))
            {
                events |= 1u << 3; // THRES0
            }

            if ((conf0 & (1u << 15)) != 0 && count == (short)(_conf1[unit] >> 16))
            {
                events |= 1u << 2; // THRES1
            }

            if ((conf0 & (1u << 11)) != 0 && count == 0)
            {
                events |= 1u << 6; // ZERO
            }
        }

        _count[unit] = (short)count;
        if (events != 0)
        {
            _status[unit] = (_status[unit] & 3) | events;
            _intRaw |= 1u << unit;
            Changed?.Invoke();
        }
    }
}
