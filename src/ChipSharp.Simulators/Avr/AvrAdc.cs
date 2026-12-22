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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/adc.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRADC is AvrAdc, ADCConfig the
// record AvrAdcConfig, ADCReference the enum AvrAdcReference, ADCMuxInputType the enum AvrAdcMuxInputType, ADCMuxInput
// (a union keyed by its type) the record AvrAdcMuxInput with every kind's fields, and ADCMuxConfiguration a read-only
// dictionary; atmega328Channels and adcConfig are static members of AvrAdc; onADCRead is an Action<AvrAdcMuxInput>; the
// channel values are doubles that start at 0, where avr8js's array starts empty (an empty entry and one past the end
// read as 0, as avr8js's `?? 0` and `|| 0` read undefined); completeADCRead takes an int, and the default onADCRead
// hands it 0 for a reading that is not a number (NaN), as JavaScript's shifts and masks turn NaN into 0.

namespace ChipSharp.Simulators.Avr;

/// <summary>An ADC reference (avr8js's ADCReference).</summary>
public enum AvrAdcReference
{
    AVCC,
    AREF,
    Internal1V1,
    Internal2V56,
    Reserved,
}

/// <summary>The kind of an ADC multiplexer input (avr8js's ADCMuxInputType).</summary>
public enum AvrAdcMuxInputType
{
    SingleEnded,
    Differential,
    Constant,
    Temperature,
}

/// <summary>
/// An ADC multiplexer input (avr8js's ADCMuxInput): a single-ended channel (<see cref="Channel"/>), a differential pair
/// (<see cref="PositiveChannel"/>, <see cref="NegativeChannel"/>, <see cref="Gain"/>), a constant voltage
/// (<see cref="Voltage"/>) or the temperature sensor; the fields of the other kinds are 0.
/// </summary>
/// <param name="Type">The kind of input.</param>
/// <param name="Voltage">A constant input's voltage.</param>
/// <param name="Channel">A single-ended input's channel.</param>
/// <param name="PositiveChannel">A differential input's positive channel.</param>
/// <param name="NegativeChannel">A differential input's negative channel.</param>
/// <param name="Gain">A differential input's gain.</param>
public sealed record AvrAdcMuxInput(AvrAdcMuxInputType Type, double Voltage = 0, int Channel = 0, int PositiveChannel = 0,
    int NegativeChannel = 0, double Gain = 0);

/// <summary>An ADC's registers, vector, inputs and references (avr8js's ADCConfig).</summary>
/// <param name="ADMUX">The ADMUX register.</param>
/// <param name="ADCSRA">The ADCSRA register.</param>
/// <param name="ADCSRB">The ADCSRB register.</param>
/// <param name="ADCL">The ADCL register.</param>
/// <param name="ADCH">The ADCH register.</param>
/// <param name="DIDR0">The DIDR0 register.</param>
/// <param name="AdcInterrupt">The ADC conversion complete interrupt's vector.</param>
/// <param name="NumChannels">The number of channels (the size of <see cref="AvrAdc.ChannelValues"/>).</param>
/// <param name="MuxInputMask">The bits of the MUX value (with MUX5) that choose the input.</param>
/// <param name="MuxChannels">The input of each MUX value (avr8js's ADCMuxConfiguration); a value with none reads 0 V.</param>
/// <param name="AdcReferences">The reference of each REFS value.</param>
public sealed record AvrAdcConfig(int ADMUX, int ADCSRA, int ADCSRB, int ADCL, int ADCH, int DIDR0, int AdcInterrupt,
    int NumChannels, int MuxInputMask, IReadOnlyDictionary<int, AvrAdcMuxInput> MuxChannels,
    IReadOnlyList<AvrAdcReference> AdcReferences);

/// <summary>
/// The ADC (avr8js's AVRADC): a write of ADSC starts a conversion of the input ADMUX chooses; <see cref="OnADCRead"/>
/// reads it and calls <see cref="CompleteADCRead"/> <see cref="SampleCycles"/> later, which stores the result, clears
/// ADSC and sets ADIF.
/// </summary>
public sealed class AvrAdc
{
    /// <summary>The ATmega328P's inputs (avr8js's atmega328Channels).</summary>
    public static readonly IReadOnlyDictionary<int, AvrAdcMuxInput> Atmega328Channels = new Dictionary<int, AvrAdcMuxInput>
    {
        [0] = new(AvrAdcMuxInputType.SingleEnded, Channel: 0),
        [1] = new(AvrAdcMuxInputType.SingleEnded, Channel: 1),
        [2] = new(AvrAdcMuxInputType.SingleEnded, Channel: 2),
        [3] = new(AvrAdcMuxInputType.SingleEnded, Channel: 3),
        [4] = new(AvrAdcMuxInputType.SingleEnded, Channel: 4),
        [5] = new(AvrAdcMuxInputType.SingleEnded, Channel: 5),
        [6] = new(AvrAdcMuxInputType.SingleEnded, Channel: 6),
        [7] = new(AvrAdcMuxInputType.SingleEnded, Channel: 7),
        [8] = new(AvrAdcMuxInputType.Temperature),
        [14] = new(AvrAdcMuxInputType.Constant, Voltage: 1.1),
        [15] = new(AvrAdcMuxInputType.Constant, Voltage: 0),
    };

    /// <summary>The ATmega328P's ADC (avr8js's adcConfig).</summary>
    public static readonly AvrAdcConfig AdcConfig = new(
        ADMUX: 0x7c,
        ADCSRA: 0x7a,
        ADCSRB: 0x7b,
        ADCL: 0x78,
        ADCH: 0x79,
        DIDR0: 0x7e,
        AdcInterrupt: 0x2a,
        NumChannels: 8,
        MuxInputMask: 0xf,
        MuxChannels: Atmega328Channels,
        AdcReferences:
        [
            AvrAdcReference.AREF,
            AvrAdcReference.AVCC,
            AvrAdcReference.Reserved,
            AvrAdcReference.Internal1V1,
        ]);

    private static readonly AvrAdcMuxInput FallbackMuxInput = new(AvrAdcMuxInputType.Constant, Voltage: 0);

    // Register bits:
    private const int ADPS_MASK = 0x7;
    private const int ADIE = 0x8;
    private const int ADIF = 0x10;
    private const int ADSC = 0x40;
    private const int ADEN = 0x80;

    private const int MUX_MASK = 0x1f;
    private const int ADLAR = 0x20;
    private const int MUX5 = 0x8;
    private const int REFS2 = 0x8;
    private const int REFS_MASK = 0x3;
    private const int REFS_SHIFT = 6;

    private readonly AvrCpu _cpu;
    private readonly AvrAdcConfig _config;
    private bool _converting;
    private int _conversionCycles = 25;

    // Interrupts
    private readonly AvrInterruptConfig ADC;

    /// <summary>The ADC on <paramref name="cpu"/>, with <paramref name="config"/>'s registers, inputs and references.</summary>
    public AvrAdc(AvrCpu cpu, AvrAdcConfig config)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        _cpu = cpu;
        _config = config;
        ChannelValues = new double[config.NumChannels];
        ADC = new AvrInterruptConfig(Address: config.AdcInterrupt, FlagRegister: config.ADCSRA, FlagMask: ADIF,
            EnableRegister: config.ADCSRA, EnableMask: ADIE);
        OnADCRead = input =>
        {
            // Default implementation
            double voltage = 0;
            switch (input.Type)
            {
                case AvrAdcMuxInputType.Constant:
                    voltage = input.Voltage;
                    break;
                case AvrAdcMuxInputType.SingleEnded:
                    voltage = ChannelValue(input.Channel);
                    break;
                case AvrAdcMuxInputType.Differential:
                    voltage = input.Gain * (NotNaN(ChannelValue(input.PositiveChannel)) -
                        NotNaN(ChannelValue(input.NegativeChannel)));
                    break;
                case AvrAdcMuxInputType.Temperature:
                    voltage = 0.378125; // 25 celcius
                    break;
            }

            var rawValue = voltage / ReferenceVoltage * 1024;
            var result = Math.Min(Math.Max(Math.Floor(rawValue), 0), 1023);
            var value = double.IsNaN(result) ? 0 : (int)result;
            _cpu.AddClockEvent(() => CompleteADCRead(value), SampleCycles);
        };

        cpu.WriteHooks[config.ADCSRA] = (value, oldValue, _, _) =>
        {
            if ((value & ADEN) != 0 && (oldValue & ADEN) == 0)
            {
                _conversionCycles = 25;
            }

            cpu.Data[config.ADCSRA] = value;
            cpu.UpdateInterruptEnable(ADC, value);
            if (!_converting && (value & ADSC) != 0)
            {
                if ((value & ADEN) == 0)
                {
                    // Special case: reading while the ADC is not enabled should return 0
                    _cpu.AddClockEvent(() => CompleteADCRead(0), SampleCycles);
                    return true;
                }

                var channel = _cpu.Data[_config.ADMUX] & MUX_MASK;
                if ((cpu.Data[config.ADCSRB] & MUX5) != 0)
                {
                    channel |= 0x20;
                }

                channel &= config.MuxInputMask;
                var muxInput = config.MuxChannels.GetValueOrDefault(channel) ?? FallbackMuxInput;
                _converting = true;
                OnADCRead(muxInput);
                return true; // don't update
            }

            return false;
        };
    }

    /// <summary>
    /// ADC Channel values, in voltage (0..5). The number of channels depends on the chip. Changing the values here will
    /// change the ADC reading, unless you override <see cref="OnADCRead"/> with a custom implementation.
    /// </summary>
    public double[] ChannelValues { get; }

    /// <summary>AVCC Reference voltage.</summary>
    public double Avcc { get; set; } = 5;

    /// <summary>AREF Reference voltage.</summary>
    public double Aref { get; set; } = 5;

    /// <summary>
    /// Invoked whenever the code performs an ADC read. The default implementation reads the result from
    /// <see cref="ChannelValues"/>, and then calls <see cref="CompleteADCRead"/> after <see cref="SampleCycles"/> CPU
    /// cycles. If you override the default implementation, make sure to call <see cref="CompleteADCRead"/> after
    /// <see cref="SampleCycles"/> cycles (or else the ADC read will never complete).
    /// </summary>
    public Action<AvrAdcMuxInput> OnADCRead { get; set; }

    /// <summary>The ADC clock's prescaler (ADPS): 2 to 128.</summary>
    public int Prescaler
    {
        get
        {
            var adcsra = _cpu.Data[_config.ADCSRA];
            var adps = adcsra & ADPS_MASK;
            return adps switch
            {
                0 or 1 => 2,
                2 => 4,
                3 => 8,
                4 => 16,
                5 => 32,
                6 => 64,
                _ => 128,
            };
        }
    }

    /// <summary>The reference REFS (with REFS2, on a chip with more than 4 references) chooses.</summary>
    public AvrAdcReference ReferenceVoltageType
    {
        get
        {
            var adcReferences = _config.AdcReferences;
            var refs = (_cpu.Data[_config.ADMUX] >> REFS_SHIFT) & REFS_MASK;
            if (adcReferences.Count > 4 && (_cpu.Data[_config.ADMUX] & REFS2) != 0)
            {
                refs |= 0x4;
            }

            return refs < adcReferences.Count ? adcReferences[refs] : AvrAdcReference.Reserved;
        }
    }

    /// <summary>The reference's voltage (a reserved reference counts as AVCC).</summary>
    public double ReferenceVoltage => ReferenceVoltageType switch
    {
        AvrAdcReference.AVCC => Avcc,
        AvrAdcReference.AREF => Aref,
        AvrAdcReference.Internal1V1 => 1.1,
        AvrAdcReference.Internal2V56 => 2.56,
        _ => Avcc,
    };

    /// <summary>The clock cycles of a conversion: 25 ADC clocks for the first after ADEN, 13 after that.</summary>
    public int SampleCycles => _conversionCycles * Prescaler;

    /// <summary>Ends the conversion: <paramref name="value"/> (0 to 1023) in ADCH:ADCL, as ADLAR aligns it; ADSC cleared, ADIF set.</summary>
    public void CompleteADCRead(int value)
    {
        var adcl = _config.ADCL;
        var adch = _config.ADCH;
        var admux = _config.ADMUX;
        var adcsra = _config.ADCSRA;
        _converting = false;
        _conversionCycles = 13;
        if ((_cpu.Data[admux] & ADLAR) != 0)
        {
            _cpu.Data[adcl] = (byte)((value << 6) & 0xff);
            _cpu.Data[adch] = (byte)(value >> 2);
        }
        else
        {
            _cpu.Data[adcl] = (byte)(value & 0xff);
            _cpu.Data[adch] = (byte)((value >> 8) & 0x3);
        }

        _cpu.Data[adcsra] &= unchecked((byte)~ADSC);
        _cpu.SetInterruptFlag(ADC);
    }

    // a channel's value; one past the end of the array reads as 0, as undefined does with avr8js's `?? 0`
    private double ChannelValue(int channel) => channel >= 0 && channel < ChannelValues.Length ? ChannelValues[channel] : 0;

    // avr8js's `|| 0`: NaN (and undefined) count as 0
    private static double NotNaN(double value) => double.IsNaN(value) ? 0 : value;
}
