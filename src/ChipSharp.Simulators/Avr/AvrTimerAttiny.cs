// The MIT License (MIT)
//
// Copyright (c) 2019-2025 Uri Shaked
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
//
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/timer-attiny.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; ATtinyTimer1 is AvrAttinyTimer1 and
// ATtinyTimer1Config the record AvrAttinyTimer1Config, the dividers a list (a missing one reads as 0, as avr8js's ?? 0
// gives); attinyTimer1Config is a static member of AvrAttinyTimer1; count, an arrow function in avr8js, is the method
// Count with the delegate kept in a field (the same one is added, moved and cleared as a clock event); the compare
// channel ('A', 'B') is a char; the cycle counts are longs, and the number of counts in a step is worked out in floating
// point and floored, as avr8js's Math.floor does.

namespace ChipSharp.Simulators.Avr;

/// <summary>The ATtiny25/45/85's Timer/Counter1: its registers, bits, vectors and pins (avr8js's ATtinyTimer1Config).</summary>
public sealed record AvrAttinyTimer1Config
{
    /// <summary>The TCCR1 register.</summary>
    public required int TCCR1 { get; init; }

    /// <summary>The GTCCR register (shared with Timer0).</summary>
    public required int GTCCR { get; init; }

    /// <summary>The TCNT1 register.</summary>
    public required int TCNT1 { get; init; }

    /// <summary>The OCR1A register.</summary>
    public required int OCR1A { get; init; }

    /// <summary>The OCR1B register.</summary>
    public required int OCR1B { get; init; }

    /// <summary>The OCR1C register.</summary>
    public required int OCR1C { get; init; }

    /// <summary>The TIFR register (shared with Timer0).</summary>
    public required int TIFR { get; init; }

    /// <summary>The TIMSK register (shared with Timer0).</summary>
    public required int TIMSK { get; init; }

    /// <summary>The overflow interrupt's vector.</summary>
    public required int OvfInterrupt { get; init; }

    /// <summary>The compare A interrupt's vector.</summary>
    public required int CompAInterrupt { get; init; }

    /// <summary>The compare B interrupt's vector.</summary>
    public required int CompBInterrupt { get; init; }

    /// <summary>TIFR's overflow bit.</summary>
    public required int TOV1 { get; init; }

    /// <summary>TIFR's compare A bit.</summary>
    public required int OCF1A { get; init; }

    /// <summary>TIFR's compare B bit.</summary>
    public required int OCF1B { get; init; }

    /// <summary>TIMSK's overflow bit.</summary>
    public required int TOIE1 { get; init; }

    /// <summary>TIMSK's compare A bit.</summary>
    public required int OCIE1A { get; init; }

    /// <summary>TIMSK's compare B bit.</summary>
    public required int OCIE1B { get; init; }

    /// <summary>The PORT register of the compare pins.</summary>
    public required int CompPortB { get; init; }

    /// <summary>Compare A's pin.</summary>
    public required int CompPinA { get; init; }

    /// <summary>Compare B's pin.</summary>
    public required int CompPinB { get; init; }

    /// <summary>The prescaler's divider for each value of the CS bits; 0: stopped.</summary>
    public required IReadOnlyList<int> Dividers { get; init; }
}

/// <summary>The ATtiny25/45/85's Timer/Counter1 (avr8js's ATtinyTimer1).</summary>
public sealed class AvrAttinyTimer1
{
    /// <summary>Timer/Counter1 of the ATtiny85 (avr8js's attinyTimer1Config).</summary>
    public static readonly AvrAttinyTimer1Config AttinyTimer1Config = new()
    {
        TCCR1 = 0x50,
        GTCCR = 0x4c,
        TCNT1 = 0x4f,
        OCR1A = 0x4e,
        OCR1B = 0x4b,
        OCR1C = 0x4d,
        TIFR = 0x58,
        TIMSK = 0x59,

        OvfInterrupt = 0x04,
        CompAInterrupt = 0x03,
        CompBInterrupt = 0x09,

        TOV1 = 1 << 2,
        OCF1A = 1 << 6,
        OCF1B = 1 << 5,

        TOIE1 = 1 << 2,
        OCIE1A = 1 << 6,
        OCIE1B = 1 << 5,

        CompPortB = 0x38,
        CompPinA = 1, // PB1
        CompPinB = 4, // PB4

        Dividers = [0, 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384],
    };

    // TCCR1 bits
    private const int CTC1 = 1 << 7;
    private const int PWM1A = 1 << 6;
    private const int CS_MASK = 0x0f;

    // GTCCR bits
    private const int PWM1B_BIT = 1 << 6;
    private const int FOC1B = 1 << 3;
    private const int FOC1A = 1 << 2;
    private const int PSR1 = 1 << 1;

    private readonly AvrCpu _cpu;
    private readonly AvrAttinyTimer1Config _config;
    private readonly Action _count;
    private long _lastCycle;
    private int _tcnt;
    private int _tcntNext;
    private bool _tcntUpdated;
    private int _ocrA;
    private int _ocrB;
    private int _ocrC;
    private int _divider;
    private bool _updateDivider;
    private bool _countingUp = true;

    private readonly AvrInterruptConfig OVF;
    private readonly AvrInterruptConfig OCFA;
    private readonly AvrInterruptConfig OCFB;

    /// <summary>
    /// Timer/Counter1 on <paramref name="cpu"/>, with <paramref name="config"/>'s registers. GTCCR, TIFR and TIMSK are
    /// shared with Timer0: the hooks already on them are called first.
    /// </summary>
    public AvrAttinyTimer1(AvrCpu cpu, AvrAttinyTimer1Config config)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        _config = config;
        _count = () => Count();
        OVF = new AvrInterruptConfig(Address: config.OvfInterrupt, FlagRegister: config.TIFR, FlagMask: config.TOV1,
            EnableRegister: config.TIMSK, EnableMask: config.TOIE1);
        OCFA = new AvrInterruptConfig(Address: config.CompAInterrupt, FlagRegister: config.TIFR, FlagMask: config.OCF1A,
            EnableRegister: config.TIMSK, EnableMask: config.OCIE1A);
        OCFB = new AvrInterruptConfig(Address: config.CompBInterrupt, FlagRegister: config.TIFR, FlagMask: config.OCF1B,
            EnableRegister: config.TIMSK, EnableMask: config.OCIE1B);

        var tccr1 = config.TCCR1;
        var gtccr = config.GTCCR;
        var tcnt1 = config.TCNT1;
        var tifr = config.TIFR;
        var timsk = config.TIMSK;

        cpu.ReadHooks[tcnt1] = _ =>
        {
            Count(false);
            return cpu.Data[tcnt1] = (byte)(_tcnt & 0xff);
        };

        cpu.WriteHooks[tcnt1] = (value, _, _, _) =>
        {
            _tcntNext = value;
            _countingUp = true;
            _tcntUpdated = true;
            cpu.UpdateClockEvent(_count, 0);
            if (_divider != 0)
            {
                TimerUpdated(_tcntNext, _tcntNext);
            }

            return false;
        };

        cpu.WriteHooks[config.OCR1A] = (value, _, _, _) =>
        {
            _ocrA = value;
            return false;
        };
        cpu.WriteHooks[config.OCR1B] = (value, _, _, _) =>
        {
            _ocrB = value;
            return false;
        };
        cpu.WriteHooks[config.OCR1C] = (value, _, _, _) =>
        {
            _ocrC = value;
            return false;
        };

        cpu.WriteHooks[tccr1] = (value, _, _, _) =>
        {
            cpu.Data[tccr1] = value;
            _updateDivider = true;
            cpu.ClearClockEvent(_count);
            cpu.AddClockEvent(_count, 0);
            UpdateCompConfig();
            return true;
        };

        // GTCCR is shared with Timer0 (PSR0) — chain with existing hook
        var prevGtccrHook = cpu.WriteHooks[gtccr];
        cpu.WriteHooks[gtccr] = (value, oldValue, addr, mask) =>
        {
            if ((value & FOC1A) != 0)
            {
                ForceCompare('A');
            }

            if ((value & FOC1B) != 0)
            {
                ForceCompare('B');
            }

            if ((value & PSR1) != 0)
            {
                _lastCycle = _cpu.Cycles;
            }

            value &= unchecked((byte)~(FOC1A | FOC1B | PSR1));

            if (prevGtccrHook is not null)
            {
                prevGtccrHook(value, oldValue, addr, mask);
            }
            else
            {
                cpu.Data[gtccr] = value;
            }

            UpdateCompConfig();
            return true;
        };

        // TIFR/TIMSK are shared with Timer0 — chain with existing hooks
        var prevTifrHook = cpu.WriteHooks[tifr];
        cpu.WriteHooks[tifr] = (value, oldValue, addr, mask) =>
        {
            if (prevTifrHook is not null)
            {
                prevTifrHook(value, oldValue, addr, mask);
            }
            else
            {
                cpu.Data[tifr] = value;
            }

            cpu.ClearInterruptByFlag(OVF, value);
            cpu.ClearInterruptByFlag(OCFA, value);
            cpu.ClearInterruptByFlag(OCFB, value);
            return true;
        };

        var prevTimskHook = cpu.WriteHooks[timsk];
        cpu.WriteHooks[timsk] = (value, oldValue, addr, mask) =>
        {
            prevTimskHook?.Invoke(value, oldValue, addr, mask);
            cpu.UpdateInterruptEnable(OVF, value);
            cpu.UpdateInterruptEnable(OCFA, value);
            cpu.UpdateInterruptEnable(OCFB, value);
            return false;
        };
    }

    private byte Tccr1 => _cpu.Data[_config.TCCR1];

    private byte Gtccr => _cpu.Data[_config.GTCCR];

    private int CS => Tccr1 & CS_MASK;

    private bool CtcMode => (Tccr1 & CTC1) != 0;

    private bool PwmA => (Tccr1 & PWM1A) != 0;

    private bool PwmB => (Gtccr & PWM1B_BIT) != 0;

    private int ComA => (Tccr1 >> 4) & 0x3;

    private int ComB => (Gtccr >> 4) & 0x3;

    /// <summary>TOP = OCR1C in CTC/PWM modes, 0xFF in Normal mode</summary>
    private int TOP => CtcMode || PwmA || PwmB ? _ocrC : 0xff;

    private void Count(bool reschedule = true)
    {
        var divider = _divider;
        var lastCycle = _lastCycle;
        var cpu = _cpu;
        var cycles = cpu.Cycles;
        var delta = cycles - lastCycle;

        if (divider != 0 && delta >= divider)
        {
            var counterDelta = (long)Math.Floor((double)delta / divider);
            _lastCycle += counterDelta * divider;
            var val = _tcnt;
            var top = TOP;
            var phasePwm = (PwmA || PwmB) && !CtcMode;

            var newVal = phasePwm ? PhasePwmCount(val, counterDelta) : (int)((val + counterDelta) % (top + 1));
            var overflow = val + counterDelta > top;

            if (!_tcntUpdated)
            {
                _tcnt = newVal;
                if (!phasePwm)
                {
                    TimerUpdated(newVal, val);
                }
            }

            if (!phasePwm && overflow)
            {
                cpu.SetInterruptFlag(OVF);
            }
        }

        if (_tcntUpdated)
        {
            _tcnt = _tcntNext;
            _tcntUpdated = false;
        }

        if (_updateDivider)
        {
            var cs = CS;
            var newDivider = cs < _config.Dividers.Count ? _config.Dividers[cs] : 0;
            _lastCycle = newDivider != 0 ? _cpu.Cycles : 0;
            _updateDivider = false;
            _divider = newDivider;
            if (newDivider != 0)
            {
                cpu.AddClockEvent(_count, _lastCycle + newDivider - cpu.Cycles);
            }

            return;
        }

        if (reschedule && divider != 0)
        {
            cpu.AddClockEvent(_count, _lastCycle + divider - cpu.Cycles);
        }
    }

    private int PhasePwmCount(int value, long delta)
    {
        var top = TOP;

        while (delta > 0)
        {
            if (_countingUp)
            {
                value++;
                if (value >= top)
                {
                    value = top;
                    _countingUp = false;
                }
            }
            else
            {
                value--;
                if (value <= 0)
                {
                    value = 0;
                    _countingUp = true;
                    _cpu.SetInterruptFlag(OVF);
                }
            }

            if (!_tcntUpdated)
            {
                if (value == _ocrA)
                {
                    _cpu.SetInterruptFlag(OCFA);
                    UpdateCompPinPwm('A');
                }

                if (value == _ocrB)
                {
                    _cpu.SetInterruptFlag(OCFB);
                    UpdateCompPinPwm('B');
                }
            }

            delta--;
        }

        return value & 0xff;
    }

    private void TimerUpdated(int value, int prevValue)
    {
        var ocrA = _ocrA;
        var ocrB = _ocrB;
        var overflow = prevValue > value;
        if (((prevValue < ocrA || overflow) && value >= ocrA) || (prevValue < ocrA && overflow))
        {
            _cpu.SetInterruptFlag(OCFA);
            if (ComA != 0 && !PwmA)
            {
                UpdateCompPinNonPwm('A');
            }
        }

        if (((prevValue < ocrB || overflow) && value >= ocrB) || (prevValue < ocrB && overflow))
        {
            _cpu.SetInterruptFlag(OCFB);
            if (ComB != 0 && !PwmB)
            {
                UpdateCompPinNonPwm('B');
            }
        }
    }

    private void ForceCompare(char channel)
    {
        if (channel == 'A' && !PwmA && ComA != 0)
        {
            UpdateCompPinNonPwm('A');
        }
        else if (channel == 'B' && !PwmB && ComB != 0)
        {
            UpdateCompPinNonPwm('B');
        }
    }

    private void UpdateCompPinNonPwm(char channel)
    {
        var com = channel == 'A' ? ComA : ComB;
        var pin = channel == 'A' ? _config.CompPinA : _config.CompPinB;
        AvrPinOverrideMode mode;
        switch (com)
        {
            case 1:
                mode = AvrPinOverrideMode.Toggle;
                break;
            case 2:
                mode = AvrPinOverrideMode.Clear;
                break;
            case 3:
                mode = AvrPinOverrideMode.Set;
                break;
            default:
                return;
        }

        _cpu.GpioByPort.GetValueOrDefault(_config.CompPortB)?.TimerOverridePin(pin, mode);
    }

    private void UpdateCompPinPwm(char channel)
    {
        var com = channel == 'A' ? ComA : ComB;
        var pin = channel == 'A' ? _config.CompPinA : _config.CompPinB;
        var invertingMode = com == 3;
        var isSet = _countingUp == invertingMode;
        AvrPinOverrideMode mode;
        switch (com)
        {
            case 1:
                mode = AvrPinOverrideMode.Toggle;
                break;
            case 2:
            case 3:
                mode = isSet ? AvrPinOverrideMode.Set : AvrPinOverrideMode.Clear;
                break;
            default:
                return;
        }

        _cpu.GpioByPort.GetValueOrDefault(_config.CompPortB)?.TimerOverridePin(pin, mode);
    }

    private void UpdateCompConfig()
    {
        var port = _cpu.GpioByPort.GetValueOrDefault(_config.CompPortB);
        if (port is null)
        {
            return;
        }

        port.TimerOverridePin(_config.CompPinA, ComA != 0 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
        port.TimerOverridePin(_config.CompPinB, ComB != 0 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
    }
}
