using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Stm32.Peripherals;

/// <summary>
/// An ADC of the STM32F1 (ADC1 and ADC2 of the Blue Pill's STM32F103C8, at 0x40012400 and 0x40012800, both on the
/// interrupt ADC1_2), written from ST's reference manual, RM0008 Rev 21 chapter 11, with the datasheet's times (DS5319
/// Rev 20, the STM32F103x8's): ChipSharp's own code, as Renode has no ADC for the STM32F1. Each fact is cited where it is
/// used; where RM0008 says nothing, the code says what it does instead.
/// <list type="bullet">
/// <item>The registers (11.12, their offsets and reset values Table 72): SR, CR1, CR2, SMPR1 and SMPR2, JOFR1-4, HTR
/// (0xFFF), LTR, SQR1-3, JSQR, JDR1-4 and DR, 32-bit accesses (11.12: "accessed by words"); reserved bits read 0.</item>
/// <item>ADON's power-up (11.3.1): the first write of 1 wakes the ADC, which is ready after tSTAB (1 microsecond, DS5319
/// Table 47); writing 1 again starts a regular conversion, unless another bit of CR2 changes in the same write
/// (11.12.3); writing 0 stops it and powers it down.</item>
/// <item>Calibration (11.4): CAL starts it, which takes tCAL, 83 ADC clocks (DS5319 Table 47), then clears CAL and leaves
/// the calibration code in DR; RSTCAL clears once the calibration registers are initialised (11.12.3).</item>
/// <item>Conversions (11.3.4 to 11.3.10): single and continuous, the regular sequence (SQRx's L and SQ1-16) in scan
/// mode, the injected one (JSQR), discontinuous mode, auto-injection and triggered injection; started by SWSTART and
/// JSWSTART (EXTTRIG and EXTSEL 111, JEXTTRIG and JEXTSEL 111: 11.7, Tables 67 and 68), by ADON, or by an external
/// event's rising edge (<see cref="RegularTriggerEdge"/>, <see cref="InjectedTriggerEdge"/>). Each takes its channel's
/// sampling time (SMPRx: 1.5 to 239.5 ADC clocks) and 12.5 more (11.6), the input sampled at the end of the sampling
/// time; then DR (or JDRx, less JOFRx) takes it, aligned (11.5), STRT, JSTRT, EOC and JEOC as 11.12.1 says, the analog
/// watchdog compares it (11.3.7), and the interrupt follows EOC with EOCIE, JEOC with JEOCIE, AWD with AWDIE
/// (11.11).</item>
/// <item>The inputs: channel n's volts on its pin (<see cref="ChannelVolts"/>) or its reading
/// (<see cref="ChannelReading"/>), over <see cref="ReferenceVolts"/>, VREF+ (11.2: VREF- to VREF+); on ADC1, with CR2's
/// TSVREFE (11.10), channel 16 the temperature sensor (V25 1.43 V less 4.3 mV a degree above 25, at
/// <see cref="TemperatureCelsius"/>: DS5319 Table 51) and channel 17 VREFINT (1.20 V, DS5319 Table 12).</item>
/// </list>
/// Where RM0008 says nothing, the model's own choices: RSTCAL clears one ADC clock after it is set; a start asked for
/// during tSTAB waits for its end; a start during a calibration or a regular conversion, or with ADON clear, does nothing
/// (SWSTART stays set); CAL and RSTCAL written with ADON clear stay set and do nothing; a calibration gives up a
/// conversion under way; the calibration code is <see cref="CalibrationCode"/>.
/// Not modelled: the dual modes (DUALMOD is kept and does nothing: 11.9), the conversion's accuracy, the clock's
/// alignment and the trigger latency (DS5319 Table 47's tlat and tlatr), the temperature sensor's start-up time (DS5319
/// Table 51's tSTART). ADC2's TSVREFE and DUALMOD are reserved (11.12.2, 11.12.3) and its channels 16 and 17 read VSS
/// (11.12.2, AWDCH's note); only ADC1 requests DMA (11.8).
/// </summary>
public sealed class Stm32F1Adc : IDoubleWordPeripheral, IKnownSize
{
    // the register offsets (RM0008 11.12.15, Table 72)
    private const long SrOffset = 0x00, Cr1Offset = 0x04, Cr2Offset = 0x08, Smpr1Offset = 0x0C, Smpr2Offset = 0x10;
    private const long Jofr1Offset = 0x14, HtrOffset = 0x24, LtrOffset = 0x28, Sqr1Offset = 0x2C, Sqr2Offset = 0x30;
    private const long Sqr3Offset = 0x34, JsqrOffset = 0x38, Jdr1Offset = 0x3C, DrOffset = 0x4C;

    // ADC_SR (11.12.1)
    private const uint Awd = 1 << 0, Eoc = 1 << 1, Jeoc = 1 << 2, Jstrt = 1 << 3, Strt = 1 << 4, SrBits = 0x1F;

    // ADC_CR1 (11.12.2)
    private const uint AwdChannel = 0x1F, EocIe = 1 << 5, AwdIe = 1 << 6, JeocIe = 1 << 7, Scan = 1 << 8, AwdSingle = 1 << 9;
    private const uint JAuto = 1 << 10, DiscEn = 1 << 11, JDiscEn = 1 << 12, JAwdEn = 1 << 22, AwdEn = 1 << 23;
    private const uint DualMode = 0xFu << 16;
    private const uint Cr1Bits = 0x00CFFFFF;

    // ADC_CR2 (11.12.3)
    private const uint Adon = 1 << 0, Cont = 1 << 1, Cal = 1 << 2, RstCal = 1 << 3, Dma = 1 << 8, Align = 1 << 11;
    private const uint JExtTrig = 1 << 15, ExtTrig = 1 << 20, JSwStart = 1 << 21, SwStart = 1 << 22, TsVrefE = 1 << 23;
    private const int JExtSelShift = 12, ExtSelShift = 17;
    private const uint Cr2Bits = 0x00FEF90F;

    private const int SoftwareTrigger = 7; // EXTSEL and JEXTSEL 111: SWSTART and JSWSTART (Tables 67, 68)
    private const int FullScale = 4096;    // 12 bits (11.1)

    // SMPx's sampling times in half ADC clocks: 1.5, 7.5, 13.5, 28.5, 41.5, 55.5, 71.5 and 239.5 clocks (11.12.4)
    private static readonly int[] SampleHalfClocks = [3, 15, 27, 57, 83, 111, 143, 479];

    // the successive approximation's 12.5 clocks after the sampling (11.6: Tconv = sampling time + 12.5 cycles)
    private const int ConversionHalfClocks = 25;

    // tSTAB, at most 1 microsecond (DS5319 Table 47); tCAL, 83 ADC clocks (DS5319 Table 47)
    private static readonly TimeInterval PowerUpTime = TimeInterval.FromMicroseconds(1);
    private const int CalibrationClocks = 83;

    // the sensor's V25 and Avg_Slope (DS5319 Table 51, typical) and VREFINT (DS5319 Table 12, typical)
    private const double V25 = 1.43, AverageSlope = 0.0043, Vrefint = 1.20;

    private readonly IMachine _machine;
    private readonly bool _master;
    private readonly uint[] _jofr = new uint[4];
    private readonly uint[] _jdr = new uint[4];

    private uint _sr, _cr1, _cr2, _smpr1, _smpr2, _htr, _ltr, _sqr1, _sqr2, _sqr3, _jsqr, _dr;

    private TimeInterval _readyAt;         // the end of the power-up
    private bool _calibrating;
    private bool _resettingCalibration;
    private int _resetCalibrationGeneration;
    private Group _group;                  // what the converter is doing
    private int _regularIndex;             // the regular conversion of the sequence under way (or next)
    private int _injectedIndex;            // the injected one
    private int _discontinuousLeft;        // the conversions left of a discontinuous subgroup
    private bool _regularPending;          // a regular start that waits for the injected group's end (11.3.9)
    private bool _resumeRegular;           // the regular conversion an injected trigger interrupted, to resume (11.3.9)
    private int _sampled;                  // the input of the conversion under way, as sampled
    private int _generation;               // bumped to forget what was scheduled
    private TimeInterval _epoch;           // the times of a chain of conversions: from here, in half ADC clocks
    private long _halfClocks;

    private enum Group
    {
        None,
        Regular,
        Injected,
    }

    /// <summary>
    /// An ADC of the machine's: ADC1 when <paramref name="master"/> (the temperature sensor, VREFINT, DUALMOD and DMA are
    /// its), else ADC2; its clock ADCCLK <paramref name="frequency"/> hertz, PCLK2 over RCC_CFGR's ADCPRE
    /// <paramref name="prescaler"/> (2, 4, 6 or 8: RM0008 7.3.2). The Blue Pill's start-up sets PCLK2 72 MHz and ADCPRE 6:
    /// 12 MHz (src/ChipSharp.Runtime.Stm32f103/stm32f103_runtime.c), at most 14 (11.1).
    /// </summary>
    public Stm32F1Adc(IMachine machine, bool master = true, uint frequency = 12_000_000, int prescaler = 6)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentOutOfRangeException.ThrowIfZero(frequency);
        if (prescaler is not (2 or 4 or 6 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(prescaler), prescaler, "ADCPRE divides PCLK2 by 2, 4, 6 or 8 (RM0008 7.3.2).");
        }

        _machine = machine;
        _master = master;
        Frequency = frequency;
        Prescaler = prescaler;
        Reset();
    }

    /// <summary>ADCCLK, in hertz.</summary>
    public uint Frequency { get; set; }

    /// <summary>RCC_CFGR's ADCPRE divisor, for the delay between the regular and injected groups of auto-injection (11.3.9).</summary>
    public int Prescaler { get; set; }

    /// <summary>The interrupt (ADC1_2: position 18 of the vector table, RM0008 Table 63).</summary>
    public GPIO IRQ { get; } = new();

    /// <summary>ADC1's DMA request, a pulse at the end of each regular conversion with CR2's DMA set (11.8).</summary>
    public GPIO DMARequest { get; } = new();

    /// <summary>The volts on external channel n (0-15) when it is sampled; 0 V each if none is given.</summary>
    public Func<int, double> ChannelVolts { get; init; } = _ => 0;

    /// <summary>The reading of external channel n (0-15), 0 to 4095, when it is sampled, in place of <see cref="ChannelVolts"/>.</summary>
    public Func<int, int>? ChannelReading { get; init; }

    /// <summary>VREF+, the volts a reading of 4096 would be (the Blue Pill's VDDA, 3.3 V: VREF+ is VDDA in its package, DS5319 Table 47).</summary>
    public double ReferenceVolts { get; init; } = 3.3;

    /// <summary>The chip's temperature, which channel 16's sensor reads on ADC1.</summary>
    public double TemperatureCelsius { get; set; } = 25;

    /// <summary>
    /// What DR holds when a calibration ends, the calibration code (11.4: "stored in the ADC_DR as soon as the
    /// calibration phase ends"); a chip's own, which RM0008 does not give: 0 unless set.
    /// </summary>
    public uint CalibrationCode { get; init; }

    /// <summary>Its registers' 1 KB (RM0008 Table 3).</summary>
    public long Size => 0x400;

    /// <summary>The ADC as after a reset: every register at its reset value (Table 72), powered down, idle.</summary>
    public void Reset()
    {
        _generation++;
        _resetCalibrationGeneration++;
        _sr = _cr1 = _cr2 = _smpr1 = _smpr2 = _ltr = _sqr1 = _sqr2 = _sqr3 = _jsqr = _dr = 0;
        _htr = 0xFFF;
        Array.Clear(_jofr);
        Array.Clear(_jdr);
        _calibrating = _resettingCalibration = false;
        _group = Group.None;
        _regularIndex = _injectedIndex = _discontinuousLeft = 0;
        _regularPending = _resumeRegular = false;
        UpdateInterrupt();
    }

    public uint ReadDoubleWord(long offset)
    {
        switch (offset)
        {
        case SrOffset:
            return _sr;
        case Cr1Offset:
            return _cr1;
        case Cr2Offset:
            return _cr2;
        case Smpr1Offset:
            return _smpr1;
        case Smpr2Offset:
            return _smpr2;
        case >= Jofr1Offset and < HtrOffset when offset % 4 == 0:
            return _jofr[(offset - Jofr1Offset) / 4];
        case HtrOffset:
            return _htr;
        case LtrOffset:
            return _ltr;
        case Sqr1Offset:
            return _sqr1;
        case Sqr2Offset:
            return _sqr2;
        case Sqr3Offset:
            return _sqr3;
        case JsqrOffset:
            return _jsqr;
        case >= Jdr1Offset and < DrOffset when offset % 4 == 0:
            return _jdr[(offset - Jdr1Offset) / 4];
        case DrOffset:
            // EOC "is cleared by software or by reading the ADC_DR" (11.12.1); ADC2DATA is dual mode's (11.12.14)
            _sr &= ~Eoc;
            UpdateInterrupt();
            return _dr;
        default:
            return 0;
        }
    }

    public void WriteDoubleWord(long offset, uint value)
    {
        switch (offset)
        {
        case SrOffset:
            // rc_w0: a bit is cleared by writing 0, writing 1 has no effect (11.12.1)
            _sr &= value | ~SrBits;
            UpdateInterrupt();
            break;
        case Cr1Offset:
            _cr1 = value & (_master ? Cr1Bits : Cr1Bits & ~DualMode); // DUALMOD reserved in ADC2 (11.12.2)
            UpdateInterrupt();
            break;
        case Cr2Offset:
            WriteControl2(value);
            break;
        case Smpr1Offset:
            _smpr1 = value & 0x00FFFFFF; // SMP10-SMP17 (11.12.4)
            break;
        case Smpr2Offset:
            _smpr2 = value & 0x3FFFFFFF; // SMP0-SMP9 (11.12.5)
            break;
        case >= Jofr1Offset and < HtrOffset when offset % 4 == 0:
            _jofr[(offset - Jofr1Offset) / 4] = value & 0xFFF; // JOFFSETx[11:0] (11.12.6)
            break;
        case HtrOffset:
            _htr = value & 0xFFF; // HT[11:0] (11.12.7), compared at each conversion's end
            break;
        case LtrOffset:
            _ltr = value & 0xFFF; // LT[11:0] (11.12.8)
            break;
        case Sqr1Offset:
            _sqr1 = value & 0x00FFFFFF; // L and SQ13-SQ16 (11.12.9)
            RestartIf(Group.Regular);
            break;
        case Sqr2Offset:
            _sqr2 = value & 0x3FFFFFFF; // SQ7-SQ12 (11.12.10)
            RestartIf(Group.Regular);
            break;
        case Sqr3Offset:
            _sqr3 = value & 0x3FFFFFFF; // SQ1-SQ6 (11.12.11)
            RestartIf(Group.Regular);
            break;
        case JsqrOffset:
            _jsqr = value & 0x003FFFFF; // JL and JSQ1-JSQ4 (11.12.12)
            RestartIf(Group.Injected);
            break;
        default:
            // JDRx and DR are read-only (11.12.13, 11.12.14)
            break;
        }
    }

    /// <summary>
    /// A rising edge of the regular group's external event <paramref name="source"/> (EXTSEL's code, 0 to 6: TIM1_CC1 to
    /// EXTI line 11, RM0008 Table 67): it starts the regular group when CR2's EXTTRIG is set and EXTSEL selects it (11.7:
    /// "only the rising edge of the signal can start the conversion").
    /// </summary>
    public void RegularTriggerEdge(int source)
    {
        if ((_cr2 & ExtTrig) != 0 && ExtSel == source)
        {
            RegularTrigger();
        }
    }

    /// <summary>A rising edge of the injected group's external event <paramref name="source"/> (JEXTSEL's code, 0 to 6: Table 68).</summary>
    public void InjectedTriggerEdge(int source)
    {
        if ((_cr2 & JExtTrig) != 0 && JExtSel == source)
        {
            InjectedTrigger();
        }
    }

    private int ExtSel => (int)(_cr2 >> ExtSelShift) & 7;

    private int JExtSel => (int)(_cr2 >> JExtSelShift) & 7;

    private bool On => (_cr2 & Adon) != 0;

    private TimeInterval Now => _machine.ElapsedVirtualTime;

    private void WriteControl2(uint value)
    {
        value &= _master ? Cr2Bits : Cr2Bits & ~TsVrefE; // TSVREFE only in ADC1 (11.12.3)
        var old = _cr2;

        // CAL and RSTCAL are set by software and cleared by hardware (11.12.3): a write of 0 does not stop one under
        // way (with ADON clear neither runs, and the bit is kept as written); SWSTART and JSWSTART are set by software
        // (JSWSTART also cleared by it) and cleared as a conversion starts
        var running = (_calibrating ? Cal : 0) | (_resettingCalibration ? RstCal : 0);
        _cr2 = (value & ~running) | (old & running);

        if ((old & Adon) == 0 && (value & Adon) != 0)
        {
            // the first write of 1 wakes the ADC from power down; it is ready after tSTAB (11.3.1, DS5319 Table 47)
            _readyAt = Now + PowerUpTime;
        }
        else if ((old & Adon) != 0 && (value & Adon) == 0)
        {
            // ADON 0: "Disable ADC conversion/calibration and go to power down mode" (11.12.3); CAL and RSTCAL stay as
            // they are
            Stop();
            _calibrating = _resettingCalibration = false;
            _resetCalibrationGeneration++;
        }
        else if ((old & Adon) != 0 && value == old)
        {
            // ADON written 1 again, nothing else changed: a regular conversion (11.3.4; 11.12.3's note)
            RegularTrigger();
        }

        if ((value & RstCal) != 0 && !_resettingCalibration && On)
        {
            // RSTCAL "is cleared after the calibration registers are initialized" (11.12.3), a time RM0008 does not give:
            // one ADC clock here, after the power-up
            _resettingCalibration = true;
            var generation = _resetCalibrationGeneration;
            AtReady(1, () =>
            {
                if (generation == _resetCalibrationGeneration)
                {
                    _resettingCalibration = false;
                    _cr2 &= ~RstCal;
                }
            });
        }

        if ((value & Cal) != 0 && !_calibrating && On)
        {
            StartCalibration();
        }

        if ((value & SwStart) != 0 && (old & SwStart) == 0 && (_cr2 & ExtTrig) != 0 && ExtSel == SoftwareTrigger)
        {
            RegularTrigger();
        }

        if ((value & JSwStart) != 0 && (old & JSwStart) == 0 && (_cr2 & JExtTrig) != 0 && JExtSel == SoftwareTrigger)
        {
            InjectedTrigger();
        }

        UpdateInterrupt();
    }

    // ---- calibration (11.4) ----

    // CAL with ADON set: the calibration takes tCAL, then CAL clears and DR has the calibration code; a conversion under
    // way is given up (the converter does one or the other: RM0008 says nothing of both at once)
    private void StartCalibration()
    {
        Stop();
        _calibrating = true;
        var generation = _generation;
        AtReady(CalibrationClocks, () =>
        {
            if (generation != _generation)
            {
                return;
            }

            _calibrating = false;
            _cr2 &= ~Cal;
            _dr = CalibrationCode;
        });
    }

    // ---- starts ----

    // A regular trigger: the regular group starts (after the power-up, when it is not over); during the injected group
    // it waits for its end (11.3.9: "the regular sequence is executed at the end of the injected sequence"); during a
    // regular conversion or a calibration, or with ADON clear, it does nothing (RM0008 says nothing of them), SWSTART
    // staying set
    private void RegularTrigger()
    {
        if (!On || _calibrating || _group == Group.Regular)
        {
            return;
        }

        if (_group == Group.Injected)
        {
            _regularPending = true;
            return;
        }

        if ((_cr1 & DiscEn) != 0)
        {
            // discontinuous mode: the next DISCNUM + 1 conversions of the sequence, from where the last subgroup ended
            // (11.3.10); a sequence done starts again from its first
            _discontinuousLeft = (int)((_cr1 >> 13) & 7) + 1;
            if (_regularIndex > RegularLength - 1)
            {
                _regularIndex = 0;
            }
        }
        else
        {
            _regularIndex = 0;
        }

        BeginChain(Group.Regular);
    }

    // An injected trigger: with JAUTO clear (11.3.9, triggered injection), during a regular conversion that conversion is
    // reset and the injected group runs, then the regular one resumes from the conversion interrupted; JAUTO set, an
    // external injected trigger is to be disabled (11.3.9) and does nothing here
    private void InjectedTrigger()
    {
        if (!On || _calibrating || _group == Group.Injected || (_cr1 & JAuto) != 0)
        {
            return;
        }

        if (_group == Group.Regular)
        {
            _resumeRegular = true;
        }

        _injectedIndex = (_cr1 & JDiscEn) != 0 && _injectedIndex < InjectedLength ? _injectedIndex : 0;
        BeginChain(Group.Injected);
    }

    // A conversion chain from now (after the power-up, when it is not over)
    private void BeginChain(Group group)
    {
        _generation++;
        _group = group;
        _epoch = Now > _readyAt ? Now : _readyAt;
        _halfClocks = 0;
        if (group == Group.Regular)
        {
            StartRegular();
        }
        else
        {
            StartInjected();
        }
    }

    // ---- the regular group ----

    // L + 1 conversions (11.12.9); one without SCAN (11.3.4, 11.3.8)
    private int RegularLength => (_cr1 & Scan) != 0 || (_cr1 & DiscEn) != 0 ? (int)((_sqr1 >> 20) & 0xF) + 1 : 1;

    // SQ1-SQ6 in SQR3, SQ7-SQ12 in SQR2, SQ13-SQ16 in SQR1, five bits each (11.12.9 to 11.12.11)
    private int RegularChannel(int index) => (int)((index < 6 ? _sqr3 >> (5 * index)
        : index < 12 ? _sqr2 >> (5 * (index - 6)) : _sqr1 >> (5 * (index - 12))) & 0x1F);

    private void StartRegular()
    {
        // SWSTART is "cleared by hardware as soon as conversion starts", STRT "set by hardware when regular channel
        // conversion starts" (11.12.1, 11.12.3)
        At(_halfClocks, () =>
        {
            _cr2 &= ~SwStart;
            _sr |= Strt;
        });
        Convert(RegularChannel(_regularIndex), CompleteRegular);
    }

    private void CompleteRegular(int channel, int reading)
    {
        // DR, right or left aligned (11.5, Figures 27 and 28); the watchdog; a DMA request (11.8)
        _dr = (_cr2 & Align) != 0 ? (uint)reading << 4 : (uint)reading;
        Watch(channel, reading, (_cr1 & AwdEn) != 0);
        if (_master && (_cr2 & Dma) != 0)
        {
            DMARequest.Set(true);
            DMARequest.Set(false);
        }

        var discontinuous = (_cr1 & DiscEn) != 0;
        var last = _regularIndex >= RegularLength - 1;
        _regularIndex++;
        if (discontinuous)
        {
            // an EOC at each conversion of a subgroup (11.3.10's example), which ends with DISCNUM + 1 of them or the
            // sequence's end; no rollover (11.3.10's note)
            _sr |= Eoc;
            _discontinuousLeft--;
            if (_discontinuousLeft > 0 && !last)
            {
                StartRegular();
                return;
            }

            EndRegularGroup(last);
            return;
        }

        // EOC: after each conversion without SCAN (11.3.4, 11.3.5); with SCAN at the group's end, its interrupt "only on
        // the end of conversion of the last channel" (11.12.2, SCAN's note; 11.12.1: "the end of a group channel
        // conversion")
        if ((_cr1 & Scan) == 0 || last)
        {
            _sr |= Eoc;
        }

        if (!last)
        {
            StartRegular();
            return;
        }

        EndRegularGroup(true);
    }

    private void EndRegularGroup(bool sequenceDone)
    {
        UpdateInterrupt();
        if (sequenceDone)
        {
            _regularIndex = 0;
        }

        if (sequenceDone && (_cr1 & JAuto) != 0)
        {
            // auto-injection: the injected group after the regular one, a delay of 1 ADC clock between them (ADCPRE 4 to
            // 8) or 2 (ADCPRE 2) (11.3.9)
            _group = Group.Injected;
            _injectedIndex = 0;
            _halfClocks += 2 * SwitchClocks;
            StartInjected();
            return;
        }

        if (sequenceDone && (_cr2 & Cont) != 0 && (_cr1 & DiscEn) == 0)
        {
            // continuous: "starts another conversion as soon as it finishes one" (11.3.5), from the group's first (11.3.8)
            StartRegular();
            return;
        }

        _group = Group.None;
    }

    private int SwitchClocks => Prescaler == 2 ? 2 : 1;

    // ---- the injected group ----

    // JL + 1 conversions in scan mode (11.12.12), one without (11.3.4); with JDISCEN one a trigger (11.3.10)
    private int InjectedLength => (int)((_jsqr >> 20) & 3) + 1;

    private int InjectedCount => (_cr1 & Scan) != 0 || (_cr1 & JAuto) != 0 || (_cr1 & JDiscEn) != 0 ? InjectedLength : 1;

    // "if JL[1:0] length is less than four, the channels are converted in a sequence starting from (4-JL)" (11.12.12)
    private int InjectedChannel(int index) => (int)((_jsqr >> (5 * (4 - InjectedLength + index))) & 0x1F);

    private void StartInjected()
    {
        // JSWSTART cleared and JSTRT set as the injected group's conversion starts (11.12.1, 11.12.3)
        At(_halfClocks, () =>
        {
            _cr2 &= ~JSwStart;
            _sr |= Jstrt;
        });
        Convert(InjectedChannel(_injectedIndex), CompleteInjected);
    }

    private void CompleteInjected(int channel, int reading)
    {
        // JDRx: the reading less JOFRx, its sign extended (11.5, Figures 27 and 28; 11.12.6)
        var index = _injectedIndex;
        var result = reading - (int)_jofr[index];
        _jdr[index] = (uint)((_cr2 & Align) != 0 ? result << 3 : result) & 0xFFFF;
        Watch(channel, reading, (_cr1 & JAwdEn) != 0);
        _injectedIndex++;
        var last = _injectedIndex >= InjectedCount;
        if (!last && (_cr1 & JDiscEn) == 0)
        {
            StartInjected();
            return;
        }

        if (last)
        {
            // JEOC "at the end of all injected group channel conversion", EOC "at the end of a group channel conversion
            // (regular or injected)" (11.12.1; 11.3.10's injected example: "EOC and JEOC events generated")
            _sr |= Jeoc | Eoc;
            _injectedIndex = 0;
        }

        UpdateInterrupt();
        EndInjectedGroup(last);
    }

    private void EndInjectedGroup(bool sequenceDone)
    {
        var auto = (_cr1 & JAuto) != 0;
        if (_resumeRegular || _regularPending || (auto && sequenceDone && (_cr2 & Cont) != 0))
        {
            // the regular group: the conversion an injected trigger interrupted, resumed (11.3.9); one asked for meanwhile;
            // or, with JAUTO and CONT, the regular group again (11.3.9: "regular channels followed by injected channels
            // are continuously converted")
            var resume = _resumeRegular;
            _resumeRegular = _regularPending = false;
            _group = Group.Regular;
            if (!resume)
            {
                _regularIndex = 0;
            }

            if (auto)
            {
                _halfClocks += 2 * SwitchClocks;
            }

            StartRegular();
            return;
        }

        _group = Group.None;
    }

    private void RestartIf(Group group)
    {
        // "If the ADC_SQRx or ADC_JSQR registers are modified during a conversion, the current conversion is reset and a
        // new start pulse is sent to the ADC to convert the new chosen group" (11.3.3)
        if (_group == group)
        {
            if (group == Group.Regular)
            {
                _regularIndex = 0;
            }
            else
            {
                _injectedIndex = 0;
            }

            BeginChain(group);
        }
    }

    // ---- a conversion ----

    // One conversion of channel: its input sampled at the end of its sampling time, the result 12.5 ADC clocks later
    // (11.6), from the chain's time
    private void Convert(int channel, Action<int, int> complete)
    {
        var sample = _halfClocks + SampleHalfClocks[SampleTime(channel)];
        var end = sample + ConversionHalfClocks;
        _halfClocks = end;
        At(sample, () => _sampled = Reading(channel));
        At(end, () => complete(channel, _sampled));
    }

    // SMPx: SMPR2 for channels 0-9, SMPR1 for 10-17, three bits each (11.12.4, 11.12.5); a reserved channel's SMP0's
    private int SampleTime(int channel) => (int)((channel < 10 ? _smpr2 >> (3 * channel)
        : channel < 18 ? _smpr1 >> (3 * (channel - 10)) : _smpr2) & 7);

    // The 12-bit reading of channel: an external one's (0-15); on ADC1 with TSVREFE the sensor (16) and VREFINT (17)
    // (11.3.3, 11.10); 0 for ADC1's 16 and 17 with TSVREFE clear, ADC2's (VSS: 11.12.2) and the reserved channels
    private int Reading(int channel)
    {
        if (channel < 16)
        {
            return ChannelReading is { } reading ? Math.Clamp(reading(channel), 0, FullScale - 1) : Count(ChannelVolts(channel));
        }

        if (!_master || (_cr2 & TsVrefE) == 0 || channel > 17)
        {
            return 0;
        }

        // VSENSE = V25 - (T - 25) * Avg_Slope (RM0008 11.10's formula, solved for VSENSE)
        return Count(channel == 16 ? V25 - (TemperatureCelsius - 25) * AverageSlope : Vrefint);
    }

    private int Count(double volts) => (int)Math.Clamp(Math.Floor(volts / ReferenceVolts * FullScale), 0, FullScale - 1);

    // The analog watchdog (11.3.7, Table 66): a guarded conversion below LT or above HT sets AWD, the comparison before
    // the alignment (and the injected offset); AWDSGL guards AWDCH's channel alone
    private void Watch(int channel, int reading, bool enabled)
    {
        if (enabled && ((_cr1 & AwdSingle) == 0 || channel == (int)(_cr1 & AwdChannel)) && (reading < _ltr || reading > _htr))
        {
            _sr |= Awd;
        }

        UpdateInterrupt();
    }

    // ---- time ----

    // Forgets what was scheduled for the conversions: the converter stops
    private void Stop()
    {
        _generation++;
        _group = Group.None;
        _regularPending = _resumeRegular = false;
    }

    // action after the power-up and clocks ADC clocks more (a calibration's, RSTCAL's)
    private void AtReady(int clocks, Action action)
    {
        var start = Now > _readyAt ? Now : _readyAt;
        Schedule(start + Clocks(2L * clocks), action);
    }

    // action at halfClocks of the chain's time, unless the converter stopped or started again meanwhile
    private void At(long halfClocks, Action action)
    {
        var generation = _generation;
        Schedule(_epoch + Clocks(halfClocks), () =>
        {
            if (generation == _generation)
            {
                action();
            }
        });
    }

    private TimeInterval Clocks(long halfClocks) =>
        TimeInterval.FromTicks((ulong)Math.Round(halfClocks * (double)TimeInterval.TicksPerSecond / (2.0 * Frequency)));

    private void Schedule(TimeInterval when, Action action)
    {
        var now = Now;
        _machine.ScheduleAction(when > now ? when - now : TimeInterval.Empty, _ =>
        {
            action();
            UpdateInterrupt();
        });
    }

    // The interrupt: EOC with EOCIE, JEOC with JEOCIE, AWD with AWDIE (11.11, Table 71)
    private void UpdateInterrupt()
    {
        IRQ.Set(((_sr & Eoc) != 0 && (_cr1 & EocIe) != 0) || ((_sr & Jeoc) != 0 && (_cr1 & JeocIe) != 0)
            || ((_sr & Awd) != 0 && (_cr1 & AwdIe) != 0));
    }
}
