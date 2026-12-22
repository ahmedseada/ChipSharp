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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/timer.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRTimer is AvrTimer and
// AVRTimerConfig the record AvrTimerConfig, the dividers a list of 8; timer0Config, timer1Config and timer2Config are
// static members of AvrTimer; count, an arrow function in avr8js, is the method Count with the delegate kept in a field
// (the same one is added, moved and cleared as a clock event); the compare pin's name ('A', 'B', 'C') is a char; the
// cycle counts are longs, and the number of counts in a step is worked out in floating point and floored, as avr8js's
// Math.floor does.

namespace ChipSharp.Simulators.Avr;

/// <summary>A timer's registers, bits, vectors and pins (avr8js's AVRTimerConfig).</summary>
public sealed record AvrTimerConfig
{
    /// <summary>8 or 16.</summary>
    public required int Bits { get; init; }

    /// <summary>The prescaler's divider for each value of the CS bits; 0: stopped, or the external clock (6 and 7).</summary>
    public required IReadOnlyList<int> Dividers { get; init; }

    /// <summary>The input capture interrupt's vector (0: none).</summary>
    public required int CaptureInterrupt { get; init; }

    /// <summary>The compare A interrupt's vector.</summary>
    public required int CompAInterrupt { get; init; }

    /// <summary>The compare B interrupt's vector.</summary>
    public required int CompBInterrupt { get; init; }

    /// <summary>The compare C interrupt's vector (0: none).</summary>
    public required int CompCInterrupt { get; init; }

    /// <summary>The overflow interrupt's vector.</summary>
    public required int OvfInterrupt { get; init; }

    /// <summary>The TIFR register.</summary>
    public required int TIFR { get; init; }

    /// <summary>The OCRA register.</summary>
    public required int OCRA { get; init; }

    /// <summary>The OCRB register.</summary>
    public required int OCRB { get; init; }

    /// <summary>The OCRC register (0: none).</summary>
    public required int OCRC { get; init; }

    /// <summary>The ICR register (0: none).</summary>
    public required int ICR { get; init; }

    /// <summary>The TCNT register.</summary>
    public required int TCNT { get; init; }

    /// <summary>The TCCRA register.</summary>
    public required int TCCRA { get; init; }

    /// <summary>The TCCRB register.</summary>
    public required int TCCRB { get; init; }

    /// <summary>The TCCRC register (0: none).</summary>
    public required int TCCRC { get; init; }

    /// <summary>The TIMSK register.</summary>
    public required int TIMSK { get; init; }

    /// <summary>TIFR's overflow bit.</summary>
    public required int TOV { get; init; }

    /// <summary>TIFR's compare A bit.</summary>
    public required int OCFA { get; init; }

    /// <summary>TIFR's compare B bit.</summary>
    public required int OCFB { get; init; }

    /// <summary>TIFR's compare C bit (when there is a compare C interrupt).</summary>
    public required int OCFC { get; init; }

    /// <summary>TIMSK's overflow bit.</summary>
    public required int TOIE { get; init; }

    /// <summary>TIMSK's compare A bit.</summary>
    public required int OCIEA { get; init; }

    /// <summary>TIMSK's compare B bit.</summary>
    public required int OCIEB { get; init; }

    /// <summary>TIMSK's compare C bit (when there is a compare C interrupt).</summary>
    public required int OCIEC { get; init; }

    /// <summary>The PORT register of compare A's pin.</summary>
    public required int CompPortA { get; init; }

    /// <summary>Compare A's pin.</summary>
    public required int CompPinA { get; init; }

    /// <summary>The PORT register of compare B's pin.</summary>
    public required int CompPortB { get; init; }

    /// <summary>Compare B's pin.</summary>
    public required int CompPinB { get; init; }

    /// <summary>The PORT register of compare C's pin (0: none).</summary>
    public required int CompPortC { get; init; }

    /// <summary>Compare C's pin.</summary>
    public required int CompPinC { get; init; }

    /// <summary>The PORT register of the external clock's pin (0: none).</summary>
    public required int ExternalClockPort { get; init; }

    /// <summary>The external clock's pin.</summary>
    public required int ExternalClockPin { get; init; }
}

/// <summary>An 8-bit or 16-bit timer/counter with its compare units (avr8js's AVRTimer).</summary>
public sealed class AvrTimer
{
    private static readonly int[] Timer01Dividers = [0, 1, 8, 64, 256, 1024, 0, 0]; // 6 and 7: the external clock

    /// <summary>Timer/Counter0 of the ATmega328P (avr8js's timer0Config).</summary>
    public static readonly AvrTimerConfig Timer0Config = new()
    {
        Bits = 8,
        CaptureInterrupt = 0, // not available
        CompAInterrupt = 0x1c,
        CompBInterrupt = 0x1e,
        CompCInterrupt = 0,
        OvfInterrupt = 0x20,
        TIFR = 0x35,
        OCRA = 0x47,
        OCRB = 0x48,
        OCRC = 0, // not available
        ICR = 0, // not available
        TCNT = 0x46,
        TCCRA = 0x44,
        TCCRB = 0x45,
        TCCRC = 0, // not available
        TIMSK = 0x6e,
        Dividers = Timer01Dividers,
        CompPortA = AvrIoPort.PortDConfig.PORT,
        CompPinA = 6,
        CompPortB = AvrIoPort.PortDConfig.PORT,
        CompPinB = 5,
        CompPortC = 0, // Not available
        CompPinC = 0,
        ExternalClockPort = AvrIoPort.PortDConfig.PORT,
        ExternalClockPin = 4,
        TOV = 1,
        OCFA = 2,
        OCFB = 4,
        OCFC = 0, // Unused
        TOIE = 1,
        OCIEA = 2,
        OCIEB = 4,
        OCIEC = 0, // Unused
    };

    /// <summary>Timer/Counter1 of the ATmega328P (avr8js's timer1Config).</summary>
    public static readonly AvrTimerConfig Timer1Config = new()
    {
        Bits = 16,
        CaptureInterrupt = 0x14,
        CompAInterrupt = 0x16,
        CompBInterrupt = 0x18,
        CompCInterrupt = 0,
        OvfInterrupt = 0x1a,
        TIFR = 0x36,
        OCRA = 0x88,
        OCRB = 0x8a,
        OCRC = 0, // not available
        ICR = 0x86,
        TCNT = 0x84,
        TCCRA = 0x80,
        TCCRB = 0x81,
        TCCRC = 0x82,
        TIMSK = 0x6f,
        Dividers = Timer01Dividers,
        CompPortA = AvrIoPort.PortBConfig.PORT,
        CompPinA = 1,
        CompPortB = AvrIoPort.PortBConfig.PORT,
        CompPinB = 2,
        CompPortC = 0, // Not available
        CompPinC = 0,
        ExternalClockPort = AvrIoPort.PortDConfig.PORT,
        ExternalClockPin = 5,
        TOV = 1,
        OCFA = 2,
        OCFB = 4,
        OCFC = 0, // Unused
        TOIE = 1,
        OCIEA = 2,
        OCIEB = 4,
        OCIEC = 0, // Unused
    };

    /// <summary>Timer/Counter2 of the ATmega328P (avr8js's timer2Config).</summary>
    public static readonly AvrTimerConfig Timer2Config = new()
    {
        Bits = 8,
        CaptureInterrupt = 0, // not available
        CompAInterrupt = 0x0e,
        CompBInterrupt = 0x10,
        CompCInterrupt = 0,
        OvfInterrupt = 0x12,
        TIFR = 0x37,
        OCRA = 0xb3,
        OCRB = 0xb4,
        OCRC = 0, // not available
        ICR = 0, // not available
        TCNT = 0xb2,
        TCCRA = 0xb0,
        TCCRB = 0xb1,
        TCCRC = 0, // not available
        TIMSK = 0x70,
        Dividers = [0, 1, 8, 32, 64, 128, 256, 1024],
        CompPortA = AvrIoPort.PortBConfig.PORT,
        CompPinA = 3,
        CompPortB = AvrIoPort.PortDConfig.PORT,
        CompPinB = 3,
        CompPortC = 0, // Not available
        CompPinC = 0,
        ExternalClockPort = 0, // Not available
        ExternalClockPin = 0,
        TOV = 1,
        OCFA = 2,
        OCFB = 4,
        OCFC = 0, // Unused
        TOIE = 1,
        OCIEA = 2,
        OCIEB = 4,
        OCIEC = 0, // Unused
    };

    // The external clock modes of the CS bits
    private const int ExternalClockFallingEdge = 6;
    private const int ExternalClockRisingEdge = 7;

    // The TOP values that name a register
    private const int TopOCRA = 1;
    private const int TopICR = 2;

    // Enable Toggle mode for OCxA in PWM Wave Generation mode
    private const int OCToggle = 1;

    // Force Output Compare (FOC) bits
    private const int FOCA = 1 << 7;
    private const int FOCB = 1 << 6;
    private const int FOCC = 1 << 5;

    private static readonly WgmConfig[] WgmModes8Bit =
    [
        /*0*/ new(TimerMode.Normal, 0xff, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*1*/ new(TimerMode.PWMPhaseCorrect, 0xff, OCRUpdateMode.Top, TOVUpdateMode.Bottom, 0),
        /*2*/ new(TimerMode.CTC, TopOCRA, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*3*/ new(TimerMode.FastPWM, 0xff, OCRUpdateMode.Bottom, TOVUpdateMode.Max, 0),
        /*4*/ new(TimerMode.Reserved, 0xff, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*5*/ new(TimerMode.PWMPhaseCorrect, TopOCRA, OCRUpdateMode.Top, TOVUpdateMode.Bottom, OCToggle),
        /*6*/ new(TimerMode.Reserved, 0xff, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*7*/ new(TimerMode.FastPWM, TopOCRA, OCRUpdateMode.Bottom, TOVUpdateMode.Top, OCToggle),
    ];

    // Table 16-4 in the datasheet
    private static readonly WgmConfig[] WgmModes16Bit =
    [
        /*0 */ new(TimerMode.Normal, 0xffff, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*1 */ new(TimerMode.PWMPhaseCorrect, 0x00ff, OCRUpdateMode.Top, TOVUpdateMode.Bottom, 0),
        /*2 */ new(TimerMode.PWMPhaseCorrect, 0x01ff, OCRUpdateMode.Top, TOVUpdateMode.Bottom, 0),
        /*3 */ new(TimerMode.PWMPhaseCorrect, 0x03ff, OCRUpdateMode.Top, TOVUpdateMode.Bottom, 0),
        /*4 */ new(TimerMode.CTC, TopOCRA, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*5 */ new(TimerMode.FastPWM, 0x00ff, OCRUpdateMode.Bottom, TOVUpdateMode.Top, 0),
        /*6 */ new(TimerMode.FastPWM, 0x01ff, OCRUpdateMode.Bottom, TOVUpdateMode.Top, 0),
        /*7 */ new(TimerMode.FastPWM, 0x03ff, OCRUpdateMode.Bottom, TOVUpdateMode.Top, 0),
        /*8 */ new(TimerMode.PWMPhaseFrequencyCorrect, TopICR, OCRUpdateMode.Bottom, TOVUpdateMode.Bottom, 0),
        /*9 */ new(TimerMode.PWMPhaseFrequencyCorrect, TopOCRA, OCRUpdateMode.Bottom, TOVUpdateMode.Bottom, OCToggle),
        /*10*/ new(TimerMode.PWMPhaseCorrect, TopICR, OCRUpdateMode.Top, TOVUpdateMode.Bottom, 0),
        /*11*/ new(TimerMode.PWMPhaseCorrect, TopOCRA, OCRUpdateMode.Top, TOVUpdateMode.Bottom, OCToggle),
        /*12*/ new(TimerMode.CTC, TopICR, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*13*/ new(TimerMode.Reserved, 0xffff, OCRUpdateMode.Immediate, TOVUpdateMode.Max, 0),
        /*14*/ new(TimerMode.FastPWM, TopICR, OCRUpdateMode.Bottom, TOVUpdateMode.Top, OCToggle),
        /*15*/ new(TimerMode.FastPWM, TopOCRA, OCRUpdateMode.Bottom, TOVUpdateMode.Top, OCToggle),
    ];

    private readonly AvrCpu _cpu;
    private readonly AvrTimerConfig _config;
    private readonly int MAX;
    private readonly bool _hasOCRC;
    private readonly Action _count;
    private readonly Action<bool> _externalClockCallback;
    private long _lastCycle;
    private int _ocrA;
    private int _nextOcrA;
    private int _ocrB;
    private int _nextOcrB;
    private int _ocrC;
    private int _nextOcrC;
    private OCRUpdateMode _ocrUpdateMode = OCRUpdateMode.Immediate;
    private TOVUpdateMode _tovUpdateMode = TOVUpdateMode.Max;
    private int _icr; // only for 16-bit timers
    private TimerMode _timerMode;
    private int _topValue;
    private int _tcnt;
    private int _tcntNext;
    private int _compA;
    private int _compB;
    private int _compC;
    private bool _tcntUpdated;
    private bool _updateDivider;
    private bool _countingUp = true;
    private int _divider;
    private IAvrGpioPort? _externalClockPort;
    private bool _externalClockRisingEdge;

    // This is the temporary register used to access 16-bit registers (section 16.3 of the datasheet)
    private int _highByteTemp;

    // Interrupts
    private readonly AvrInterruptConfig OVF;
    private readonly AvrInterruptConfig OCFA;
    private readonly AvrInterruptConfig OCFB;
    private readonly AvrInterruptConfig OCFC;

    /// <summary>A timer on <paramref name="cpu"/>, with <paramref name="config"/>'s registers, vectors and pins.</summary>
    public AvrTimer(AvrCpu cpu, AvrTimerConfig config)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        _config = config;
        MAX = config.Bits == 16 ? 0xffff : 0xff;
        _hasOCRC = config.OCRC > 0;
        _count = () => Count();
        _externalClockCallback = ExternalClockCallback;
        OVF = new AvrInterruptConfig(Address: config.OvfInterrupt, FlagRegister: config.TIFR, FlagMask: config.TOV,
            EnableRegister: config.TIMSK, EnableMask: config.TOIE);
        OCFA = new AvrInterruptConfig(Address: config.CompAInterrupt, FlagRegister: config.TIFR, FlagMask: config.OCFA,
            EnableRegister: config.TIMSK, EnableMask: config.OCIEA);
        OCFB = new AvrInterruptConfig(Address: config.CompBInterrupt, FlagRegister: config.TIFR, FlagMask: config.OCFB,
            EnableRegister: config.TIMSK, EnableMask: config.OCIEB);
        OCFC = new AvrInterruptConfig(Address: config.CompCInterrupt, FlagRegister: config.TIFR, FlagMask: config.OCFC,
            EnableRegister: config.TIMSK, EnableMask: config.OCIEC);

        UpdateWGMConfig();
        _cpu.ReadHooks[config.TCNT] = addr =>
        {
            Count(false);
            if (_config.Bits == 16)
            {
                _cpu.Data[addr + 1] = (byte)(_tcnt >> 8);
            }

            return _cpu.Data[addr] = (byte)(_tcnt & 0xff);
        };

        _cpu.WriteHooks[config.TCNT] = (value, _, _, _) =>
        {
            _tcntNext = (_highByteTemp << 8) | value;
            _countingUp = true;
            _tcntUpdated = true;
            _cpu.UpdateClockEvent(_count, 0);
            if (_divider != 0)
            {
                TimerUpdated(_tcntNext, _tcntNext);
            }

            return false;
        };
        _cpu.WriteHooks[config.OCRA] = (value, _, _, _) =>
        {
            _nextOcrA = (_highByteTemp << 8) | value;
            if (_ocrUpdateMode == OCRUpdateMode.Immediate)
            {
                _ocrA = _nextOcrA;
            }

            return false;
        };
        _cpu.WriteHooks[config.OCRB] = (value, _, _, _) =>
        {
            _nextOcrB = (_highByteTemp << 8) | value;
            if (_ocrUpdateMode == OCRUpdateMode.Immediate)
            {
                _ocrB = _nextOcrB;
            }

            return false;
        };
        if (_hasOCRC)
        {
            _cpu.WriteHooks[config.OCRC] = (value, _, _, _) =>
            {
                _nextOcrC = (_highByteTemp << 8) | value;
                if (_ocrUpdateMode == OCRUpdateMode.Immediate)
                {
                    _ocrC = _nextOcrC;
                }

                return false;
            };
        }

        if (_config.Bits == 16)
        {
            _cpu.WriteHooks[config.ICR] = (value, _, _, _) =>
            {
                _icr = (_highByteTemp << 8) | value;
                return false;
            };
            AvrWriteHook updateTempRegister = (value, _, _, _) =>
            {
                _highByteTemp = value;
                return false;
            };
            AvrWriteHook updateOCRHighRegister = (value, _, addr, _) =>
            {
                _highByteTemp = value & (OcrMask >> 8);
                cpu.Data[addr] = (byte)_highByteTemp;
                return true;
            };
            _cpu.WriteHooks[config.TCNT + 1] = updateTempRegister;
            _cpu.WriteHooks[config.OCRA + 1] = updateOCRHighRegister;
            _cpu.WriteHooks[config.OCRB + 1] = updateOCRHighRegister;
            if (_hasOCRC)
            {
                _cpu.WriteHooks[config.OCRC + 1] = updateOCRHighRegister;
            }

            _cpu.WriteHooks[config.ICR + 1] = updateTempRegister;
        }

        cpu.WriteHooks[config.TCCRA] = (value, _, _, _) =>
        {
            _cpu.Data[config.TCCRA] = value;
            UpdateWGMConfig();
            return true;
        };
        cpu.WriteHooks[config.TCCRB] = (value, _, _, _) =>
        {
            if (config.TCCRC == 0)
            {
                CheckForceCompare(value);
                value &= unchecked((byte)~(FOCA | FOCB));
            }

            _cpu.Data[config.TCCRB] = value;
            _updateDivider = true;
            _cpu.ClearClockEvent(_count);
            _cpu.AddClockEvent(_count, 0);
            UpdateWGMConfig();
            return true;
        };
        if (config.TCCRC != 0)
        {
            cpu.WriteHooks[config.TCCRC] = (value, _, _, _) =>
            {
                CheckForceCompare(value);
                return false;
            };
        }

        cpu.WriteHooks[config.TIFR] = (value, _, _, _) =>
        {
            _cpu.Data[config.TIFR] = value;
            _cpu.ClearInterruptByFlag(OVF, value);
            _cpu.ClearInterruptByFlag(OCFA, value);
            _cpu.ClearInterruptByFlag(OCFB, value);
            return true;
        };
        cpu.WriteHooks[config.TIMSK] = (value, _, _, _) =>
        {
            _cpu.UpdateInterruptEnable(OVF, value);
            _cpu.UpdateInterruptEnable(OCFA, value);
            _cpu.UpdateInterruptEnable(OCFB, value);
            return false;
        };
    }

    private enum TimerMode
    {
        Normal,
        PWMPhaseCorrect,
        CTC,
        FastPWM,
        PWMPhaseFrequencyCorrect,
        Reserved,
    }

    private enum TOVUpdateMode
    {
        Max,
        Top,
        Bottom,
    }

    private enum OCRUpdateMode
    {
        Immediate,
        Top,
        Bottom,
    }

    /// <summary>The TCCRA register.</summary>
    public byte TCCRA => _cpu.Data[_config.TCCRA];

    /// <summary>The TCCRB register.</summary>
    public byte TCCRB => _cpu.Data[_config.TCCRB];

    /// <summary>The TIMSK register.</summary>
    public byte TIMSK => _cpu.Data[_config.TIMSK];

    /// <summary>The clock select bits (CS).</summary>
    public int CS => TCCRB & 0x7;

    /// <summary>The waveform generation mode (WGM).</summary>
    public int WGM
    {
        get
        {
            var mask = _config.Bits == 16 ? 0x18 : 0x8;
            return ((TCCRB & mask) >> 1) | (TCCRA & 0x3);
        }
    }

    /// <summary>The counter's TOP in the current mode.</summary>
    public int TOP => _topValue switch
    {
        TopOCRA => _ocrA,
        TopICR => _icr,
        _ => _topValue,
    };

    /// <summary>The bits an OCR register keeps in the current mode.</summary>
    public int OcrMask => _topValue switch
    {
        TopOCRA or TopICR => 0xffff,
        _ => _topValue,
    };

    /// <summary>The raw value of TCNT (avr8js exposes it for its unit tests).</summary>
    public int DebugTCNT => _tcnt;

    /// <summary>Puts the timer's counter, compare values and prescaler back as at start (avr8js's reset).</summary>
    public void Reset()
    {
        _divider = 0;
        _lastCycle = 0;
        _ocrA = 0;
        _nextOcrA = 0;
        _ocrB = 0;
        _nextOcrB = 0;
        _ocrC = 0;
        _nextOcrC = 0;
        _icr = 0;
        _tcnt = 0;
        _tcntNext = 0;
        _tcntUpdated = false;
        _countingUp = false;
        _updateDivider = true;
    }

    private void UpdateWGMConfig()
    {
        var config = _config;
        var wgm = WGM;
        var wgmModes = config.Bits == 16 ? WgmModes16Bit : WgmModes8Bit;
        var tccra = _cpu.Data[config.TCCRA];
        var (timerMode, topValue, ocrUpdateMode, tovUpdateMode, flags) = wgmModes[wgm];
        _timerMode = timerMode;
        _topValue = topValue;
        _ocrUpdateMode = ocrUpdateMode;
        _tovUpdateMode = tovUpdateMode;

        var pwmMode = timerMode == TimerMode.FastPWM || timerMode == TimerMode.PWMPhaseCorrect ||
            timerMode == TimerMode.PWMPhaseFrequencyCorrect;

        var prevCompA = _compA;
        _compA = (tccra >> 6) & 0x3;
        if (_compA == 1 && pwmMode && (flags & OCToggle) == 0)
        {
            _compA = 0;
        }

        if ((prevCompA != 0) != (_compA != 0))
        {
            UpdateCompA(_compA != 0 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
        }

        var prevCompB = _compB;
        _compB = (tccra >> 4) & 0x3;
        if (_compB == 1 && pwmMode)
        {
            _compB = 0; // Reserved, according to the datasheet
        }

        if ((prevCompB != 0) != (_compB != 0))
        {
            UpdateCompB(_compB != 0 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
        }

        if (_hasOCRC)
        {
            var prevCompC = _compC;
            _compC = (tccra >> 2) & 0x3;
            if (_compC == 1 && pwmMode)
            {
                _compC = 0; // Reserved, according to the datasheet
            }

            if ((prevCompC != 0) != (_compC != 0))
            {
                UpdateCompC(_compC != 0 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
            }
        }
    }

    private void Count(bool reschedule = true, bool external = false)
    {
        var divider = _divider;
        var lastCycle = _lastCycle;
        var cpu = _cpu;
        var cycles = cpu.Cycles;
        var delta = cycles - lastCycle;
        if ((divider != 0 && delta >= divider) || external)
        {
            var counterDelta = external ? 1 : (long)Math.Floor((double)delta / divider);
            _lastCycle += counterDelta * divider;
            var val = _tcnt;
            var timerMode = _timerMode;
            var top = TOP;
            var phasePwm = timerMode == TimerMode.PWMPhaseCorrect || timerMode == TimerMode.PWMPhaseFrequencyCorrect;
            var newVal = phasePwm ? PhasePwmCount(val, counterDelta) : (int)((val + counterDelta) % (top + 1));
            var overflow = val + counterDelta > top;

            // A CPU write overrides (has priority over) all counter clear or count operations.
            if (!_tcntUpdated)
            {
                _tcnt = newVal;
                if (!phasePwm)
                {
                    TimerUpdated(newVal, val);
                }
            }

            if (!phasePwm)
            {
                if (timerMode == TimerMode.FastPWM && overflow)
                {
                    var compA = _compA;
                    var compB = _compB;
                    if (compA != 0)
                    {
                        UpdateCompPin(compA, 'A', true);
                    }

                    if (compB != 0)
                    {
                        UpdateCompPin(compB, 'B', true);
                    }
                }

                if (_ocrUpdateMode == OCRUpdateMode.Bottom && overflow)
                {
                    // OCRUpdateMode.Top only occurs in Phase Correct modes, handled by PhasePwmCount()
                    _ocrA = _nextOcrA;
                    _ocrB = _nextOcrB;
                    _ocrC = _nextOcrC;
                }

                // OCRUpdateMode.Bottom only occurs in Phase Correct modes, handled by PhasePwmCount().
                // Thus we only handle TOVUpdateMode.Top or TOVUpdateMode.Max here.
                if (overflow && (_tovUpdateMode == TOVUpdateMode.Top || top == MAX))
                {
                    cpu.SetInterruptFlag(OVF);
                }
            }
        }

        if (_tcntUpdated)
        {
            _tcnt = _tcntNext;
            _tcntUpdated = false;
            if ((_tcnt == 0 && _ocrUpdateMode == OCRUpdateMode.Bottom) ||
                (_tcnt == TOP && _ocrUpdateMode == OCRUpdateMode.Top))
            {
                _ocrA = _nextOcrA;
                _ocrB = _nextOcrB;
                _ocrC = _nextOcrC;
            }
        }

        if (_updateDivider)
        {
            var cs = CS;
            var externalClockPin = _config.ExternalClockPin;
            var newDivider = _config.Dividers[cs];
            _lastCycle = newDivider != 0 ? _cpu.Cycles : 0;
            _updateDivider = false;
            _divider = newDivider;
            if (_config.ExternalClockPort != 0 && _externalClockPort is null)
            {
                _externalClockPort = _cpu.GpioByPort.GetValueOrDefault(_config.ExternalClockPort);
            }

            if (_externalClockPort is not null)
            {
                _externalClockPort.ExternalClockListeners[externalClockPin] = null;
            }

            if (newDivider != 0)
            {
                cpu.AddClockEvent(_count, _lastCycle + newDivider - cpu.Cycles);
            }
            else if (_externalClockPort is not null &&
                (cs == ExternalClockFallingEdge || cs == ExternalClockRisingEdge))
            {
                _externalClockPort.ExternalClockListeners[externalClockPin] = _externalClockCallback;
                _externalClockRisingEdge = cs == ExternalClockRisingEdge;
            }

            return;
        }

        if (reschedule && divider != 0)
        {
            cpu.AddClockEvent(_count, _lastCycle + divider - cpu.Cycles);
        }
    }

    private void ExternalClockCallback(bool value)
    {
        if (value == _externalClockRisingEdge)
        {
            Count(false, true);
        }
    }

    private int PhasePwmCount(int value, long delta)
    {
        // The compare values and TOP as they are on the way in, as avr8js reads them once
        var ocrA = _ocrA;
        var ocrB = _ocrB;
        var ocrC = _ocrC;
        var hasOCRC = _hasOCRC;
        var top = TOP;
        var max = MAX;
        var tcntUpdated = _tcntUpdated;
        if (value == 0 && top == 0)
        {
            delta = 0;
            if (_ocrUpdateMode == OCRUpdateMode.Top)
            {
                _ocrA = _nextOcrA;
                _ocrB = _nextOcrB;
                _ocrC = _nextOcrC;
            }
        }

        while (delta > 0)
        {
            if (_countingUp)
            {
                value++;
                if (value == top && !tcntUpdated)
                {
                    _countingUp = false;
                    if (_ocrUpdateMode == OCRUpdateMode.Top)
                    {
                        _ocrA = _nextOcrA;
                        _ocrB = _nextOcrB;
                        _ocrC = _nextOcrC;
                    }
                }
            }
            else
            {
                value--;
                if (value == 0 && !tcntUpdated)
                {
                    _countingUp = true;
                    _cpu.SetInterruptFlag(OVF);
                    if (_ocrUpdateMode == OCRUpdateMode.Bottom)
                    {
                        _ocrA = _nextOcrA;
                        _ocrB = _nextOcrB;
                        _ocrC = _nextOcrC;
                    }
                }
            }

            if (!tcntUpdated)
            {
                if (value == ocrA)
                {
                    _cpu.SetInterruptFlag(OCFA);
                    if (_compA != 0)
                    {
                        UpdateCompPin(_compA, 'A');
                    }
                }

                if (value == ocrB)
                {
                    _cpu.SetInterruptFlag(OCFB);
                    if (_compB != 0)
                    {
                        UpdateCompPin(_compB, 'B');
                    }
                }

                if (hasOCRC && value == ocrC)
                {
                    _cpu.SetInterruptFlag(OCFC);
                    if (_compC != 0)
                    {
                        UpdateCompPin(_compC, 'C');
                    }
                }
            }

            delta--;
        }

        return value & max;
    }

    private void TimerUpdated(int value, int prevValue)
    {
        var ocrA = _ocrA;
        var ocrB = _ocrB;
        var ocrC = _ocrC;
        var hasOCRC = _hasOCRC;
        var overflow = prevValue > value;
        if (((prevValue < ocrA || overflow) && value >= ocrA) || (prevValue < ocrA && overflow))
        {
            _cpu.SetInterruptFlag(OCFA);
            if (_compA != 0)
            {
                UpdateCompPin(_compA, 'A');
            }
        }

        if (((prevValue < ocrB || overflow) && value >= ocrB) || (prevValue < ocrB && overflow))
        {
            _cpu.SetInterruptFlag(OCFB);
            if (_compB != 0)
            {
                UpdateCompPin(_compB, 'B');
            }
        }

        if (hasOCRC && (((prevValue < ocrC || overflow) && value >= ocrC) || (prevValue < ocrC && overflow)))
        {
            _cpu.SetInterruptFlag(OCFC);
            if (_compC != 0)
            {
                UpdateCompPin(_compC, 'C');
            }
        }
    }

    private void CheckForceCompare(int value)
    {
        if (_timerMode == TimerMode.FastPWM || _timerMode == TimerMode.PWMPhaseCorrect ||
            _timerMode == TimerMode.PWMPhaseFrequencyCorrect)
        {
            // The FOCnA/FOCnB/FOCnC bits are only active when the WGMn3:0 bits specifies a non-PWM mode
            return;
        }

        if ((value & FOCA) != 0)
        {
            UpdateCompPin(_compA, 'A');
        }

        if ((value & FOCB) != 0)
        {
            UpdateCompPin(_compB, 'B');
        }

        if (_config.CompPortC != 0 && (value & FOCC) != 0)
        {
            UpdateCompPin(_compC, 'C');
        }
    }

    private static AvrPinOverrideMode CompToOverride(int comp) => comp switch
    {
        1 => AvrPinOverrideMode.Toggle,
        2 => AvrPinOverrideMode.Clear,
        3 => AvrPinOverrideMode.Set,
        _ => AvrPinOverrideMode.Enable,
    };

    private void UpdateCompPin(int compValue, char pinName, bool bottom = false)
    {
        var newValue = AvrPinOverrideMode.None;
        var invertingMode = compValue == 3;
        var isSet = _countingUp == invertingMode;
        switch (_timerMode)
        {
            case TimerMode.Normal:
            case TimerMode.CTC:
                newValue = CompToOverride(compValue);
                break;

            case TimerMode.FastPWM:
                if (compValue == 1)
                {
                    newValue = bottom ? AvrPinOverrideMode.None : AvrPinOverrideMode.Toggle;
                }
                else
                {
                    newValue = invertingMode != bottom ? AvrPinOverrideMode.Set : AvrPinOverrideMode.Clear;
                }

                break;

            case TimerMode.PWMPhaseCorrect:
            case TimerMode.PWMPhaseFrequencyCorrect:
                if (compValue == 1)
                {
                    newValue = AvrPinOverrideMode.Toggle;
                }
                else
                {
                    newValue = isSet ? AvrPinOverrideMode.Set : AvrPinOverrideMode.Clear;
                }

                break;
        }

        if (newValue != AvrPinOverrideMode.None)
        {
            if (pinName == 'A')
            {
                UpdateCompA(newValue);
            }
            else if (pinName == 'B')
            {
                UpdateCompB(newValue);
            }
            else
            {
                UpdateCompC(newValue);
            }
        }
    }

    private void UpdateCompA(AvrPinOverrideMode value)
    {
        var port = _cpu.GpioByPort.GetValueOrDefault(_config.CompPortA);
        port?.TimerOverridePin(_config.CompPinA, value);
    }

    private void UpdateCompB(AvrPinOverrideMode value)
    {
        var port = _cpu.GpioByPort.GetValueOrDefault(_config.CompPortB);
        port?.TimerOverridePin(_config.CompPinB, value);
    }

    private void UpdateCompC(AvrPinOverrideMode value)
    {
        var port = _cpu.GpioByPort.GetValueOrDefault(_config.CompPortC);
        port?.TimerOverridePin(_config.CompPinC, value);
    }

    private readonly record struct WgmConfig(TimerMode TimerMode, int TopValue, OCRUpdateMode OcrUpdateMode,
        TOVUpdateMode TovUpdateMode, int Flags);
}
