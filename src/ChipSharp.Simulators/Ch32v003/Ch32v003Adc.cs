using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Ch32v003;

/// <summary>
/// ADC1 of the CH32V003 (RM V1.6, chapter 9), its regular group's first conversion in single mode, as WCH's ADC examples
/// use it: STATR (EOC, STRT; rc_w0), CTLR1 (EOCIE: the interrupt ADC, 29; CALVOL; the rest kept), CTLR2 (ADON; CAL and
/// RSTCAL, which clear once done; ALIGN; EXTSEL and EXTTRIG, with SWSTART the software's start; CONT), SAMPTR1 and SAMPTR2
/// (each channel's sample time: 3, 9, 15, 30, 43, 57, 73 or 241 ADC clocks), RSQR1-3 (SQ1, the channel), RDATAR (reading
/// it clears EOC); the injected group, the watchdog and DMA are kept and do nothing. Its clock is HCLK over RCC_CFGR0's
/// ADCPRE (2 after reset; WCH's table of 2 to 128).
/// <para>
/// A conversion starts when SWSTART is written with EXTTRIG and EXTSEL 111, or ADON is written 1 while it is 1 already;
/// it takes the channel's sample time and 11 ADC clocks, then EOC is set and RDATAR has the reading, 10 bits right (or
/// left, ALIGN) aligned: the voltage on the channel's pin (<see cref="AnalogInputs"/>, from --adc) over VDD, 3.3 V, times
/// 1024. Channels 0-7 are A0-A7 (PA2, PA1, PC4, PD2, PD3, PD5, PD6, PD4: <see cref="ChannelPins"/>), 8 the 1.2 V reference
/// (Vrefint), 9 the calibration voltage (CALVOL's quarter, half or three quarters of VDD). The converter reads 0 while ADON
/// is off; a calibration takes 100 ADC clocks.
/// </para>
/// </summary>
internal sealed class Ch32v003Adc(SimulatedChip chip, AnalogInputs inputs, Func<long> hclk, Func<uint> cfgr0)
{
    private const uint Eoc = 2, Strt = 0x10;
    private const uint Adon = 1, Cont = 2, Cal = 4, RstCal = 8, Align = 1 << 11, ExtTrig = 1 << 20, SwStart = 1 << 22;
    private const uint EocIe = 1 << 5;
    private const double ReferenceVolts = 1.2;

    private static readonly int[] SampleClocks = [3, 9, 15, 30, 43, 57, 73, 241];
    private static readonly int[] Prescalers = [2, 4, 6, 8, 4, 8, 12, 16, 8, 16, 24, 32, 16, 32, 48, 64, 32, 64, 96, 128];

    private readonly uint[] _registers = new uint[0x54 / 4 + 1];
    private long _conversionEnd = long.MaxValue;
    private long _calibrationEnd = long.MaxValue;
    private int _channel;

    /// <summary>The pins of channels 0-7, A0-A7 (the datasheet's Table 2-2).</summary>
    public static IReadOnlyList<string> ChannelPins { get; } = ["PA2", "PA1", "PC4", "PD2", "PD3", "PD5", "PD6", "PD4"];

    /// <summary>VDD, the converter's reference.</summary>
    public const double Vdd = 3.3;

    /// <summary>Called when the interrupt line or the next event may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>The tick its conversion or calibration ends, or long.MaxValue.</summary>
    public long NextEvent => Math.Min(_conversionEnd, _calibrationEnd);

    /// <summary>The interrupt ADC: EOC with EOCIE.</summary>
    public bool InterruptPending => (Register(0x00) & Eoc) != 0 && (Register(0x04) & EocIe) != 0;

    private uint Register(uint offset) => _registers[offset / 4];

    public uint Read(uint offset)
    {
        Advance();
        if (offset == 0x4C)
        {
            _registers[0] &= ~Eoc;
            Changed?.Invoke();
        }

        return offset / 4 < _registers.Length ? Register(offset) : 0;
    }

    public void Write(uint offset, uint value)
    {
        Advance();
        switch (offset)
        {
            case 0x00:
                _registers[0] &= value | ~0x1Fu; // rc_w0
                break;
            case 0x08:
                WriteControl(value);
                break;
            case 0x3C or 0x40 or 0x44 or 0x48 or 0x4C:
                break; // the data registers: read-only
            default:
                if (offset / 4 < _registers.Length)
                {
                    _registers[offset / 4] = value;
                }

                break;
        }

        Changed?.Invoke();
    }

    /// <summary>Its registers to their reset values (RCC_APB2PRSTR's ADC1RST).</summary>
    public void Reset()
    {
        Array.Clear(_registers);
        _registers[0x24 / 4] = 0x3FF; // WDHTR
        _conversionEnd = long.MaxValue;
        _calibrationEnd = long.MaxValue;
        Changed?.Invoke();
    }

    /// <summary>Lets the conversion and the calibration end when they are due.</summary>
    public void Advance()
    {
        if (_calibrationEnd <= chip.Ticks)
        {
            _calibrationEnd = long.MaxValue;
            _registers[2] &= ~(Cal | RstCal);
            Changed?.Invoke();
        }

        while (_conversionEnd <= chip.Ticks)
        {
            var end = _conversionEnd;
            _conversionEnd = long.MaxValue;
            var reading = (uint)Reading(_channel);
            _registers[0x4C / 4] = (Register(0x08) & Align) != 0 ? reading << 6 : reading;
            _registers[0] = (_registers[0] & ~Strt) | Eoc;
            if ((Register(0x08) & (Cont | Adon)) == (Cont | Adon))
            {
                Start(end);
            }

            Changed?.Invoke();
        }
    }

    private void WriteControl(uint value)
    {
        var before = Register(0x08);
        _registers[2] = value & ~SwStart;
        if ((value & Adon) == 0 || (before & Adon) == 0)
        {
            // off, or powering up: nothing converts or calibrates yet
            _conversionEnd = long.MaxValue;
            _calibrationEnd = long.MaxValue;
            _registers[2] &= ~(Cal | RstCal);
            return;
        }

        if ((value & (Cal | RstCal)) != 0)
        {
            if (_calibrationEnd == long.MaxValue)
            {
                _calibrationEnd = chip.Ticks + AdcTicks(100);
            }

            return;
        }

        // the software's start (SWSTART with EXTTRIG, EXTSEL 111), or ADON written 1 again with nothing else changed
        var software = (value & SwStart) != 0 && (value & ExtTrig) != 0 && ((value >> 17) & 7) == 7;
        if (software || value == before)
        {
            Start(chip.Ticks);
        }
    }

    private void Start(long from)
    {
        _channel = (int)(Register(0x34) & 0x1F);
        _registers[0] |= Strt;
        _conversionEnd = from + AdcTicks(SampleTime(_channel) + 11);
    }

    private int SampleTime(int channel) => channel <= 9
        ? SampleClocks[(Register(0x10) >> (3 * channel)) & 7]
        : SampleClocks[(Register(0x0C) >> (3 * (channel - 10))) & 7];

    /// <summary>The ticks <paramref name="clocks"/> ADC clocks take: HCLK over ADCPRE's prescaler.</summary>
    private long AdcTicks(int clocks)
    {
        var field = (cfgr0() >> 11) & 0x1F;
        var index = (int)(((field & 0x18) >> 3) | ((field & 7) << 2));
        var prescaler = Prescalers[(index & 0x13) >= 4 ? index - 12 : index];
        return Math.Max(1, (long)Math.Round(clocks * prescaler * (double)SimulatedChip.TicksPerSecond / hclk()));
    }

    private int Reading(int channel)
    {
        if ((Register(0x08) & Adon) == 0)
        {
            return 0;
        }

        var volts = channel switch
        {
            < 8 => inputs.Volts(ChannelPins[channel]),
            8 => ReferenceVolts,
            9 => ((Register(0x04) >> 25) & 3) switch { 1 => 0.5, 2 => 0.75, _ => 0.25 } * Vdd,
            _ => 0,
        };
        return (int)Math.Clamp(Math.Floor(volts / Vdd * 1024), 0, 1023);
    }
}
