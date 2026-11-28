using System.Globalization;

namespace ChipSharp.Simulators.Ch32v003;

/// <summary>
/// TIM1 (the advanced-control timer, RM V1.6 chapter 10) or TIM2 (the general-purpose one, chapter 11) of the CH32V003,
/// counting up, edge-aligned: CTLR1 (CEN, UDIS, URS, OPM, ARPE), DMAINTENR (UIE, CCxIE: the interrupts TIM1UP 35 and
/// TIM1CC 37, or TIM2 38), INTFR (UIF, CCxIF; rc_w0), SWEVGR (UG, CCxG), CHCTLR1 and CHCTLR2 (each channel's output compare
/// mode OCxM, its preload OCxPE), CCER (CCxE, CCxP), CNT, PSC (HCLK / (PSC + 1), loaded at the update event), ATRLR
/// (preloaded with ARPE), TIM1's RPTCR (an update event every RPTCR + 1 overflows) and BDTR (MOE: TIM1 drives no output
/// without it), CHxCVR (preloaded with OCxPE); CTLR2, DMACFGR and DMAADR are kept. The counter counts from 0 to ATRLR,
/// where the update event sets UIF, loads the preloaded registers and starts again at 0; a channel's CCxIF is set when the
/// count reaches its CHxCVR.
/// <para>
/// Each of the four channels (TIM2's fourth is PD7, NRST) drives its pin of the default mapping (<c>pins</c>) when CCxE is
/// on (and MOE, for TIM1) and the pin is an alternate-function output: at the level its mode gives (frozen, active or
/// inactive on match, toggle, forced, PWM mode 1, high while the count is below CHxCVR, or 2), CCxP inverting it; the pin
/// is measured as PWM (<see cref="GpioPort"/>). The edges are worked out from the counts between them, not count by count,
/// each at its own tick. Counting down, center-aligned, input capture, the slave modes, the complementary outputs, dead
/// time and break are not modeled: the run stops when a program sets them.
/// </para>
/// </summary>
internal sealed class Ch32v003Timer
{
    private const uint Cen = 1, Udis = 2, Urs = 4, Opm = 8, Dir = 0x10, Cms = 0x60, Arpe = 0x80;
    private const uint Uif = 1, Moe = 0x8000;

    private readonly SimulatedChip _chip;
    private readonly bool _advanced;
    private readonly Func<long> _hclk;
    private readonly Func<int, (GpioPort Port, int Bit, bool Connected)?> _pin;
    private readonly ushort[] _ccr = new ushort[4];
    private readonly ushort[] _activeCcr = new ushort[4];
    private readonly bool[] _reference = new bool[4];
    private readonly bool?[] _driven = new bool?[4];
    private uint _ctlr1, _ctlr2, _smcfgr, _dmaintenr, _intfr, _chctlr1, _chctlr2, _ccer, _rptcr, _bdtr, _dmacfgr, _dmaadr;
    private ushort _counter;
    private ushort _psc;
    private ushort _arr = 0xFFFF;
    private ushort _activePsc;
    private ushort _activeArr = 0xFFFF;
    private int _repetitions;
    private long _at;
    private long _fraction;
    private long _prescaled;

    /// <summary>
    /// The timer (TIM1 when <paramref name="advanced"/>, else TIM2), counting HCLK; <paramref name="pin"/> gives a
    /// channel's (0-3) pin and whether it is an alternate-function output, or null for a channel with no pin.
    /// </summary>
    public Ch32v003Timer(SimulatedChip chip, string name, bool advanced, Func<long> hclk,
        Func<int, (GpioPort Port, int Bit, bool Connected)?> pin)
    {
        _chip = chip;
        Name = name;
        _advanced = advanced;
        _hclk = hclk;
        _pin = pin;
    }

    /// <summary>"TIM1" or "TIM2".</summary>
    public string Name { get; }

    /// <summary>Called when an interrupt line or the next event may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>Called with why when the program uses the timer in a way the simulator does not model.</summary>
    public Action<string>? Unmodeled { get; set; }

    /// <summary>The update interrupt: UIF with UIE.</summary>
    public bool UpdatePending => (_intfr & _dmaintenr & Uif) != 0;

    /// <summary>The capture/compare interrupt: a CCxIF with its CCxIE.</summary>
    public bool ComparePending => (_intfr & _dmaintenr & 0x1E) != 0;

    private bool Counting => (_ctlr1 & Cen) != 0;

    /// <summary>Whether the count's events are seen: a pin it drives, or an interrupt enabled.</summary>
    private bool Observed => (_dmaintenr & 0x1F) != 0 || _driven.Any(level => level is not null);

    /// <summary>The tick of the counter's next event (a compare value reached, the update), or long.MaxValue.</summary>
    public long NextEvent
    {
        get
        {
            if (!Counting || !Observed)
            {
                return long.MaxValue;
            }

            var clocks = CountsToEvent() * (_activePsc + 1L) - _prescaled;
            var numerator = (Int128)clocks * SimulatedChip.TicksPerSecond - _fraction;
            return _at + (long)((numerator + _hclk() - 1) / _hclk());
        }
    }

    public uint Read(uint offset)
    {
        Advance();
        return offset switch
        {
            0x00 => _ctlr1,
            0x04 => _ctlr2,
            0x08 => _smcfgr,
            0x0C => _dmaintenr,
            0x10 => _intfr,
            0x18 => _chctlr1,
            0x1C => _chctlr2,
            0x20 => _ccer,
            0x24 => _counter,
            0x28 => _psc,
            0x2C => _arr,
            0x30 when _advanced => _rptcr,
            >= 0x34 and <= 0x40 => _ccr[(offset - 0x34) / 4],
            0x44 when _advanced => _bdtr,
            0x48 => _dmacfgr,
            0x4C => _dmaadr,
            _ => 0,
        };
    }

    public void Write(uint offset, uint value)
    {
        Advance();
        value &= 0xFFFF;
        switch (offset)
        {
            case 0x00:
                _ctlr1 = value;
                if ((value & (Dir | Cms)) != 0)
                {
                    Unmodeled?.Invoke($"the program made {Name} count down or center-aligned (CTLR1's DIR, CMS), which " +
                        "the simulator does not model");
                }

                break;
            case 0x04:
                _ctlr2 = value;
                break;
            case 0x08:
                _smcfgr = value;
                if ((value & 7) != 0)
                {
                    Unmodeled?.Invoke($"the program set a slave mode of {Name} (SMCFGR's SMS), which the simulator does not model");
                }

                break;
            case 0x0C:
                _dmaintenr = value;
                break;
            case 0x10:
                _intfr &= value; // rc_w0
                break;
            case 0x14:
                if ((value & 1) != 0)
                {
                    Update(generated: true);
                }

                _intfr |= value & 0x1E; // CCxG: a capture/compare event
                break;
            case 0x18 or 0x1C:
                if ((value & 0x0303) != 0)
                {
                    Unmodeled?.Invoke($"the program made a channel of {Name} an input capture (CHCTLRx's CCxS), which the " +
                        "simulator does not model");
                }

                if (offset == 0x18)
                {
                    _chctlr1 = value;
                }
                else
                {
                    _chctlr2 = value;
                }

                LoadUnbuffered();
                break;
            case 0x20:
                _ccer = value;
                if (_advanced && (value & 0x444) != 0)
                {
                    Unmodeled?.Invoke("the program turned a complementary output of TIM1 on (CCER's CCxNE), which the " +
                        "simulator does not model");
                }

                break;
            case 0x24:
                _counter = (ushort)value;
                break;
            case 0x28:
                _psc = (ushort)value;
                break;
            case 0x2C:
                _arr = (ushort)value;
                if ((_ctlr1 & Arpe) == 0)
                {
                    _activeArr = _arr;
                }

                break;
            case 0x30 when _advanced:
                _rptcr = value & 0xFF;
                break;
            case >= 0x34 and <= 0x40:
                _ccr[(offset - 0x34) / 4] = (ushort)value;
                LoadUnbuffered();
                break;
            case 0x44 when _advanced:
                _bdtr = value;
                if ((value & 0x10FF) != 0)
                {
                    Unmodeled?.Invoke("the program set TIM1's dead time or break (BDTR's DTG, BKE), which the simulator " +
                        "does not model");
                }

                break;
            case 0x48:
                _dmacfgr = value;
                break;
            case 0x4C:
                _dmaadr = value;
                break;
        }

        DrivePins();
        Changed?.Invoke();
    }

    /// <summary>Its registers to their reset values (RCC's TIM1RST, TIM2RST).</summary>
    public void Reset()
    {
        Advance();
        (_ctlr1, _ctlr2, _smcfgr, _dmaintenr, _intfr, _chctlr1, _chctlr2, _ccer, _rptcr, _bdtr) = (0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        (_dmacfgr, _dmaadr, _counter, _psc, _arr, _activePsc, _activeArr) = (0, 0, 0, 0, 0xFFFF, 0, 0xFFFF);
        Array.Clear(_ccr);
        Array.Clear(_activeCcr);
        Array.Clear(_reference);
        (_repetitions, _prescaled) = (0, 0);
        DrivePins();
        Changed?.Invoke();
    }

    /// <summary>Lets the timer count up to the chip's time, each event (a compare value, the update) at its own tick.</summary>
    public void Advance()
    {
        var now = _chip.Ticks;
        if (now <= _at)
        {
            return;
        }

        var hclk = _hclk();
        var total = (Int128)(now - _at) * hclk + _fraction;
        var clocks = (long)(total / SimulatedChip.TicksPerSecond);
        var start = _at;
        var startFraction = _fraction;
        _fraction = (long)(total % SimulatedChip.TicksPerSecond);
        _at = now;
        if (!Counting)
        {
            return;
        }

        long used = 0;
        while (Counting && clocks > 0)
        {
            var perCount = _activePsc + 1L;
            var counts = CountsToEvent();
            var toEvent = counts * perCount - _prescaled;
            if (toEvent > clocks)
            {
                var into = _prescaled + clocks;
                _counter = (ushort)(_counter + into / perCount);
                _prescaled = into % perCount;
                break;
            }

            clocks -= toEvent;
            used += toEvent;
            _prescaled = 0;
            _counter = (ushort)(_counter + counts - 1);
            var tick = start + (long)(((Int128)used * SimulatedChip.TicksPerSecond - startFraction + hclk - 1) / hclk);
            _chip.SetTime(Math.Min(tick, now)); // the event's own tick, for the pins' edges
            Count();

            // nothing sees the periods between: whole ones go by at once
            var period = (_activeArr + 1L) * (_activePsc + 1L);
            if (_counter == 0 && _prescaled == 0 && !Observed && clocks >= period)
            {
                var periods = clocks / period;
                clocks -= periods * period;
                used += periods * period;
                if ((_ctlr1 & Udis) == 0)
                {
                    _intfr |= Uif;
                }

                for (var channel = 0; channel < 4; channel++)
                {
                    if (_activeCcr[channel] <= _activeArr)
                    {
                        _intfr |= 2u << channel;
                    }
                }

                if ((_ctlr1 & Opm) != 0)
                {
                    _ctlr1 &= ~Cen;
                }
            }
        }

        _chip.SetTime(now);
    }

    /// <summary>The counts until the counter next reaches a value that does something: a compare value, or ATRLR's overflow.</summary>
    private long CountsToEvent()
    {
        long counts = _counter <= _activeArr ? _activeArr - _counter + 1L : 0x10000L - _counter;
        for (var channel = 0; channel < 4; channel++)
        {
            var ccr = _activeCcr[channel];
            if (ccr > _counter && ccr <= _activeArr)
            {
                counts = Math.Min(counts, ccr - _counter);
            }
        }

        return counts;
    }

    /// <summary>One count: up, or the overflow to 0 and the update event; the compare matches, the pins.</summary>
    private void Count()
    {
        if (_counter == _activeArr || _counter == 0xFFFF)
        {
            _counter = 0;
            if (!_advanced || _repetitions == 0)
            {
                _repetitions = (int)_rptcr;
                Update(generated: false);
            }
            else
            {
                _repetitions--;
            }
        }
        else
        {
            _counter++;
        }

        for (var channel = 0; channel < 4; channel++)
        {
            if (_counter == _activeCcr[channel])
            {
                _intfr |= 2u << channel;
                _reference[channel] = Mode(channel) switch
                {
                    1 => true,
                    2 => false,
                    3 => !_reference[channel],
                    _ => _reference[channel],
                };
            }
        }

        DrivePins();
        Changed?.Invoke();
    }

    /// <summary>The update event (an overflow, or UG): the preloaded registers are loaded, UIF set (unless UDIS, or URS for UG).</summary>
    private void Update(bool generated)
    {
        if (generated)
        {
            _counter = 0;
            _prescaled = 0;
            _repetitions = (int)_rptcr;
        }
        else if ((_ctlr1 & Udis) != 0)
        {
            return;
        }

        _activePsc = _psc;
        _activeArr = _arr;
        Array.Copy(_ccr, _activeCcr, 4);
        if (!generated || (_ctlr1 & Urs) == 0)
        {
            _intfr |= Uif;
        }

        if (!generated && (_ctlr1 & Opm) != 0)
        {
            _ctlr1 &= ~Cen;
        }
    }

    /// <summary>The compare values of the channels without OCxPE take effect at once.</summary>
    private void LoadUnbuffered()
    {
        for (var channel = 0; channel < 4; channel++)
        {
            if ((Control(channel) & 0x08) == 0)
            {
                _activeCcr[channel] = _ccr[channel];
            }
        }
    }

    /// <summary>The channel's 8 bits of CHCTLR1 or CHCTLR2.</summary>
    private uint Control(int channel) => ((channel < 2 ? _chctlr1 : _chctlr2) >> (8 * (channel & 1))) & 0xFF;

    private int Mode(int channel) => (int)((Control(channel) >> 4) & 7);

    /// <summary>Drives the pins of the channels whose output is on, at their output compare level; lets go of the others.</summary>
    public void DrivePins()
    {
        for (var channel = 0; channel < 4; channel++)
        {
            if (_pin(channel) is not { } pin)
            {
                continue;
            }

            var enabled = (_ccer & (1u << (4 * channel))) != 0 && (!_advanced || (_bdtr & Moe) != 0) && pin.Connected;
            if (!enabled)
            {
                if (_driven[channel] is not null)
                {
                    _driven[channel] = null;
                    pin.Port.DriveFromPeripheral(pin.Bit, false, false, 0);
                }

                continue;
            }

            var below = _counter < _activeCcr[channel];
            var active = Mode(channel) switch
            {
                4 => false,
                5 => true,
                6 => below,
                7 => !below,
                _ => _reference[channel],
            };
            var high = active ^ ((_ccer & (2u << (4 * channel))) != 0);
            if (high != _driven[channel])
            {
                _driven[channel] = high;
                var periodTicks = (long)((_activeArr + 1L) * (_activePsc + 1L) * (double)SimulatedChip.TicksPerSecond / _hclk());
                pin.Port.DriveFromPeripheral(pin.Bit, true, high, periodTicks);
            }
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Name}: CNT {_counter}, PSC {_activePsc}, ATRLR {_activeArr}");
}
