// Ported to C# from c1570/rp2350js src/peripherals/adc.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// registers (cs, fcs, clockDiv, intEnable, intForce) are kept as their 32 bits (uints: every use of them is a bitwise
// operator or a read); channelValues and result are doubles, JavaScript's numbers (a reading may be any number: RESULT
// reads it as the core's ToUint32, the FIFO as & takes it, through Rp2.Js), and a channel past channelValues' end
// (AINSEL 5 to 7) reads NaN where JavaScript reads undefined (both are 0 to those); currentChannel and the channels an
// int; the alarms' callback classes (ADCSampleAlarm, ADCMultiShotAlarm) are the Actions the clock's alarms are given;
// onADCRead is an Action property, set to its default in the constructor (the harness may replace it and call the one
// it replaced, as rp2040-sim's padauk-socket.mjs does with rp2040js's); numChannels, resolution and sampleTime are
// read-only properties; the getter temperatueEnable keeps its name's spelling (TemperatueEnable); the FIFO is
// Rp2040.FIFO (rp2350js's utils/fifo.ts differs from rp2040js's only in keeping its capacity apart from the buffer's
// length, which are the same); no save-state code (transferState). The same class as rp2040js 1.4.1's but for the
// constructor's interrupt and DREQ and the alarms' callback objects, ported apart (Rp2040.RPADC takes an RP2040).
// Nothing else.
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

using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's ADC: a conversion reads <see cref="ChannelValues"/> (unless <see cref="OnADCRead"/> is replaced) after
/// <see cref="SampleTime"/> microseconds, into RESULT and the FIFO, one at a time, in turn (round robin) or again and
/// again (START_MANY) at the divider's rate.
/// </summary>
public sealed class RPADC : BasePeripheral<IRPChip>
{
    private const uint CS = 0x00; // ADC Control and Status
    private const uint RESULT = 0x04; // Result of most recent ADC conversion
    private const uint FCS = 0x08; // FIFO control and status
    private const uint FIFO_REG = 0x0c; // Conversion result FIFO
    private const uint DIV = 0x10; // Clock divider.0x14 INTR Raw Interrupts
    private const uint INTR = 0x14; // Raw Interrupts
    private const uint INTE = 0x18; // Interrupt Enable
    private const uint INTF = 0x1c; // Interrupt Force
    private const uint INTS = 0x20; // Interrupt status after masking & forcing

    // CS bits
    private const uint CS_RROBIN_MASK = 0x1f;
    private const int CS_RROBIN_SHIFT = 16;
    private const uint CS_AINSEL_MASK = 0x7;
    private const int CS_AINSEL_SHIFT = 12;
    private const uint CS_ERR_STICKY = 1 << 10;
    private const uint CS_ERR = 1 << 9;
    private const uint CS_READY = 1 << 8;
    private const uint CS_START_MANY = 1 << 3;
    private const uint CS_START_ONE = 1 << 2;
    private const uint CS_TS_EN = 1 << 1;
    private const uint CS_EN = 1 << 0;
    private const uint CS_WRITE_MASK =
        (CS_RROBIN_MASK << CS_RROBIN_SHIFT) |
        (CS_AINSEL_MASK << CS_AINSEL_SHIFT) |
        CS_START_MANY |
        CS_START_ONE |
        CS_TS_EN |
        CS_EN;

    // FCS bits
    private const uint FCS_THRES_MASK = 0xf;
    private const int FCS_THRESH_SHIFT = 24;
    private const uint FCS_LEVEL_MASK = 0xf;
    private const int FCS_LEVEL_SHIFT = 16;
    private const uint FCS_OVER = 1 << 11;
    private const uint FCS_UNDER = 1 << 10;
    private const uint FCS_FULL = 1 << 9;
    private const uint FCS_EMPTY = 1 << 8;
    private const uint FCS_DREQ_EN = 1 << 3;
    private const uint FCS_ERR = 1 << 2;
    private const uint FCS_SHIFT = 1 << 1;
    private const uint FCS_EN = 1 << 0;
    private const uint FCS_WRITE_MASK =
        (FCS_THRES_MASK << FCS_THRESH_SHIFT) | FCS_DREQ_EN | FCS_ERR | FCS_SHIFT | FCS_EN;

    // FIFO_REG bits
    private const int FIFO_ERR = 1 << 15;

    // DIV bits
    private const uint DIV_INT_MASK = 0xffff;
    private const int DIV_INT_SHIFT = 8;
    private const uint DIV_FRAC_MASK = 0xff;
    private const int DIV_FRAC_SHIFT = 0;

    // Interrupt bits
    private const uint FIFO_INT = 1 << 0;

    public RPADC(IRPChip rpchip, string name, int adc_interrupt, int adc_dreq)
        : base(rpchip, name)
    {
        AdcInterrupt = adc_interrupt;
        AdcDreq = adc_dreq;
        OnADCRead = channel =>
        {
            // Default implementation
            CurrentChannel = channel;
            SampleAlarm!.Schedule(SampleTime * 1000);
        };
        // ADCSampleAlarm (channelValues[currentChannel] past the array's end, AINSEL 5 to 7, is undefined: NaN here,
        // which each use takes as 0, as JavaScript's bitwise operators and the core's registers take undefined)
        SampleAlarm = Rpchip.Clock.CreateAlarm(() =>
            CompleteADCRead(CurrentChannel < ChannelValues.Length ? ChannelValues[CurrentChannel] : double.NaN, false));
        // ADCMultiShotAlarm
        MultiShotAlarm = Rpchip.Clock.CreateAlarm(() =>
        {
            if ((Cs & CS_START_MANY) != 0)
            {
                StartADCRead();
            }
        });
    }

    public int AdcInterrupt { get; }

    public int AdcDreq { get; }

    /* Number of ADC channels */
    public int NumChannels { get; } = 5;

    /** ADC resolution (in bits) */
    public int Resolution { get; } = 12;

    /** Time to read a single sample, in microseconds */
    public double SampleTime { get; } = 2;

    /// <summary>
    /// ADC Channel values. Channels 0...3 are connected to GPIO 26...29, and channel 4 is connected to the built-in
    /// temperature sensor: T=27-(ADC_voltage-0.706)/0.001721.
    ///
    /// Changing the values will change the ADC reading, unless you override onADCRead() with a custom implementation.
    /// </summary>
    public double[] ChannelValues { get; } = [0, 0, 0, 0, 0];

    /// <summary>
    /// Invoked whenever the emulated code performs an ADC read.
    ///
    /// The default implementation reads the result from the `channelValues` array, and then calls
    /// completeADCRead() after `sampleTime` microseconds.
    ///
    /// If you override the default implementation, make sure to call `completeADCRead()` after
    /// `sampleTime` microseconds (or else the ADC read will never complete).
    /// </summary>
    public Action<int> OnADCRead { get; set; }

    public FIFO Fifo { get; } = new(4);

    // Registers
    public uint Cs { get; set; }

    public uint Fcs { get; set; }

    public uint ClockDiv { get; set; }

    public uint IntEnable { get; set; }

    public uint IntForce { get; set; }

    public double Result { get; set; }

    // Status
    public bool Busy { get; set; }

    public bool Err { get; set; }

    public int CurrentChannel { get; set; }

    /** Used to simulate ADC sample time */
    public IAlarm SampleAlarm { get; }

    /** For scheduling multi-shot ADC capture */
    public IAlarm MultiShotAlarm { get; }

    public uint TemperatueEnable => Cs & CS_TS_EN;

    public uint Enabled => Cs & CS_EN;

    public double Divider =>
        1 +
        ((ClockDiv >> DIV_INT_SHIFT) & DIV_INT_MASK) +
        ((ClockDiv >> DIV_FRAC_SHIFT) & DIV_FRAC_MASK) / 256.0;

    public uint IntRaw
    {
        get
        {
            var thres = (Fcs >> FCS_THRESH_SHIFT) & FCS_THRES_MASK;
            return Fifo.ItemCount >= thres ? FIFO_INT : 0;
        }
    }

    public uint IntStatus => (IntRaw & IntEnable) | IntForce;

    private int ActiveChannel
    {
        get => (int)((Cs >> CS_AINSEL_SHIFT) & CS_AINSEL_MASK);

        // kept from rp2350js: the channel is masked with CS_AINSEL_SHIFT (12) where CS_AINSEL_MASK (7) is meant, so the
        // round robin's next channel is written to AINSEL as 0 (channels 0 to 3) or 4 (the silicon writes the channel:
        // RP2350 datasheet 12.4, CS)
        set
        {
            Cs &= ~(CS_AINSEL_MASK << CS_AINSEL_SHIFT);
            Cs |= ((uint)value & CS_AINSEL_SHIFT) << CS_AINSEL_SHIFT;
        }
    }

    public void CheckInterrupts()
    {
        Rpchip.SetInterrupt(AdcInterrupt, IntStatus != 0);
    }

    public void StartADCRead()
    {
        Busy = true;
        OnADCRead(ActiveChannel);
    }

    private void UpdateDMA()
    {
        if ((Fcs & FCS_DREQ_EN) != 0)
        {
            var thres = (Fcs >> FCS_THRESH_SHIFT) & FCS_THRES_MASK;
            if (Fifo.ItemCount >= thres)
            {
                Rpchip.DmaSetDREQ(AdcDreq);
            }
            else
            {
                Rpchip.DmaClearDREQ(AdcDreq);
            }
        }
    }

    public void CompleteADCRead(double value, bool error)
    {
        Busy = false;
        Result = value;
        if (error)
        {
            Cs |= CS_ERR_STICKY | CS_ERR;
        }
        else
        {
            Cs &= ~CS_ERR;
        }

        // FIFO
        if ((Fcs & FCS_EN) != 0)
        {
            if (Fifo.Full)
            {
                Fcs |= FCS_OVER;
            }
            else
            {
                var bits = Js.ToInt32(value) & 0xfff; // 12 bits
                if ((Fcs & FCS_SHIFT) != 0)
                {
                    bits >>= 4;
                }

                if (error && (Fcs & FCS_ERR) != 0)
                {
                    bits |= FIFO_ERR;
                }

                Fifo.Push((uint)bits);
                UpdateDMA();
                CheckInterrupts();
            }
        }

        // Round-robin
        var round = (Cs >> CS_RROBIN_SHIFT) & CS_RROBIN_MASK;
        if (round != 0)
        {
            var channel = ActiveChannel + 1;
            while ((round & (1u << channel)) == 0)
            {
                channel = (channel + 1) % NumChannels;
            }

            ActiveChannel = channel;
        }

        // Multi-shot conversions
        if ((Cs & CS_START_MANY) != 0)
        {
            const double clockMHZ = 48;
            var sampleTicks = clockMHZ * SampleTime;
            if (Divider > sampleTicks)
            {
                // clock runs at 48MHz, subtract 2uS
                var micros = (Divider - sampleTicks) / clockMHZ;
                MultiShotAlarm.Schedule(micros * 1000);
            }
            else
            {
                StartADCRead();
            }
        }
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case CS:
                return Cs | (Err ? CS_ERR : 0) | (Busy ? 0 : CS_READY);
            case RESULT:
                return Js.ToUint32(Result);
            case FCS:
                return
                    Fcs |
                    (((uint)Fifo.ItemCount & FCS_LEVEL_MASK) << FCS_LEVEL_SHIFT) |
                    (Fifo.Full ? FCS_FULL : 0) |
                    (Fifo.Empty ? FCS_EMPTY : 0);
            case FIFO_REG:
                if (Fifo.Empty)
                {
                    Fcs |= FCS_UNDER;
                    return 0;
                }
                else
                {
                    // kept from rp2350js: the interrupt is not checked again when the FIFO drains below its threshold,
                    // so the IRQ line stays as it was (the silicon's FIFO interrupt follows the FIFO's level: RP2350
                    // datasheet 12.4)
                    var value = Fifo.Pull();
                    UpdateDMA();
                    return value;
                }

            case DIV:
                return ClockDiv;
            case INTR:
                return IntRaw;
            case INTE:
                return IntEnable;
            case INTF:
                return IntForce;
            case INTS:
                return IntStatus;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case CS:
                // kept from rp2350js: writing CS's ERR_STICKY (bit 10, write 1 to clear) clears FCS's bit 10 (UNDER)
                // instead, and CS's ERR_STICKY stays (the silicon clears CS's: RP2350 datasheet 12.4)
                Fcs &= ~(bits & CS_ERR_STICKY); // Write-clear bits
                Cs = (Cs & ~CS_WRITE_MASK) | (bits & CS_WRITE_MASK);
                if ((bits & CS_EN) != 0 && !Busy && ((bits & CS_START_ONE) != 0 || (bits & CS_START_MANY) != 0))
                {
                    StartADCRead();
                }

                break;
            case FCS:
                Fcs &= ~(bits & (FCS_OVER | FCS_UNDER)); // Write-clear bits
                Fcs = (Fcs & ~FCS_WRITE_MASK) | (bits & FCS_WRITE_MASK);
                CheckInterrupts();
                break;
            case DIV:
                ClockDiv = bits;
                break;
            case INTE:
                IntEnable = bits & FIFO_INT;
                CheckInterrupts();
                break;
            case INTF:
                IntForce = bits & FIFO_INT;
                CheckInterrupts();
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
