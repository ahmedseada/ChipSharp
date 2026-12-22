// Ported to C# from wokwi/rp2040js src/peripherals/pwm.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); a
// channel's CSR, DIV, CC and TOP are kept as their 32 bits (uints: every use of them is a bitwise operator or a read);
// gpioValue and gpioDirection are doubles, JavaScript's numbers, which the bitwise operators take through Rp2.Js, as
// their != compares them (reset's 0xffffffff, then 0xffffffff | bit is -1: a change); tickCounter a double; the en setter
// is a write-only property En taking the number, and EN's read, which reads each channel's missing en getter (undefined,
// 0 to <<), is 0; the DMA's setDREQ for a channel's wrap is a placeholder until dma.ts is ported (rp2040js's
// RP2040.dma). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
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

namespace ChipSharp.Simulators.Rp2040;

public enum PWMDivMode
{
    FreeRunning,
    BGated,
    BRisingEdge,
    BFallingEdge,
}

/// <summary>
/// One of the PWM's eight slices (a channel pair A and B): its counter (<see cref="Timer"/>, a <see cref="Timer32"/> at
/// clk_sys through the divider) and the three alarms that drop A and B at their compare values and wrap at the top.
/// </summary>
public sealed class PWMChannel
{
    /** Control and status register */
    private const uint CHn_CSR = 0x00;
    /**
     * INT and FRAC form a fixed-point fractional number.
     * Counting rate is system clock frequency divided by this number.
     * Fractional division uses simple 1st-order sigma-delta.
     */
    private const uint CHn_DIV = 0x04;
    /** Direct access to the PWM counter */
    private const uint CHn_CTR = 0x08;
    /** Counter compare values */
    private const uint CHn_CC = 0x0c;
    /** Counter wrap value */
    private const uint CHn_TOP = 0x10;

    /* CHn_CSR bits */
    private const uint CSR_PH_ADV = 1 << 7;
    private const uint CSR_PH_RET = 1 << 6;
    private const int CSR_DIVMODE_SHIFT = 4;
    private const uint CSR_DIVMODE_MASK = 0x3;
    private const uint CSR_B_INV = 1 << 3;
    private const uint CSR_A_INV = 1 << 2;
    private const uint CSR_PH_CORRECT = 1 << 1;
    private const uint CSR_EN = 1 << 0;

    private readonly RPPWM _pwm;

    public PWMChannel(RPPWM pwm, IClock clock, int index)
    {
        ArgumentNullException.ThrowIfNull(pwm);
        _pwm = pwm;
        Clock = clock;
        Index = index;
        Timer = new Timer32(Clock, _pwm.ClockFreq);
        AlarmA = new Timer32PeriodicAlarm(Timer, () =>
        {
            SetA(false);
        });
        AlarmB = new Timer32PeriodicAlarm(Timer, () =>
        {
            SetB(false);
        });
        AlarmBottom = new Timer32PeriodicAlarm(Timer, () => Wrap());

        // GPIO pin indices: Table 525. Mapping of PWM channels to GPIO pins on RP2040
        PinA1 = Index * 2;
        PinB1 = Index * 2 + 1;
        PinA2 = Index < 7 ? 16 + Index * 2 : -1;
        PinB2 = Index < 7 ? 16 + Index * 2 + 1 : -1;

        AlarmA.Enable = true;
        AlarmB.Enable = true;
        AlarmBottom.Enable = true;
    }

    public IClock Clock { get; }

    public int Index { get; }

    public Timer32 Timer { get; }

    public Timer32PeriodicAlarm AlarmA { get; }

    public Timer32PeriodicAlarm AlarmB { get; }

    public Timer32PeriodicAlarm AlarmBottom { get; }

    public uint Csr { get; set; }

    public uint Div { get; set; }

    public uint Cc { get; set; }

    public uint Top { get; set; }

    public bool LastBValue { get; set; }

    public bool CountingUp { get; set; } = true;

    public bool CcUpdated { get; set; }

    public bool TopUpdated { get; set; }

    public double TickCounter { get; set; }

    public PWMDivMode DivMode { get; set; } = PWMDivMode.FreeRunning;

    public int PinA1 { get; }

    public int PinB1 { get; }

    public int PinA2 { get; }

    public int PinB2 { get; }

    public uint ReadRegister(uint offset)
    {
        switch (offset)
        {
            case CHn_CSR:
                return Csr;
            case CHn_DIV:
                return Div;
            case CHn_CTR:
                return Timer.Counter;
            case CHn_CC:
                return Cc;
            case CHn_TOP:
                return Top;
        }

        /* Shouldn't get here */
        return 0;
    }

    public void WriteRegister(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case CHn_CSR:
                if ((bits & CSR_EN) != 0 && (Csr & CSR_EN) == 0)
                {
                    UpdateDoubleBuffered();
                }

                // PH_ADV and PH_RET are self-clearing, so they never appear in the stored csr value
                Csr = bits & ~(CSR_PH_ADV | CSR_PH_RET);
                if ((bits & CSR_EN) != 0)
                {
                    if ((bits & CSR_PH_ADV) != 0)
                    {
                        Timer.Advance(1);
                    }

                    if ((bits & CSR_PH_RET) != 0)
                    {
                        Timer.Advance(-1);
                    }
                }

                DivMode = (PWMDivMode)((Csr >> CSR_DIVMODE_SHIFT) & CSR_DIVMODE_MASK);
                SetBDirection(DivMode == PWMDivMode.FreeRunning);
                UpdateEnable();
                LastBValue = GpioBValue;
                Timer.Mode = (bits & CSR_PH_CORRECT) != 0 ? TimerMode.ZigZag : TimerMode.Increment;
                break;
            case CHn_DIV:
            {
                Div = bits & 0x000f_ffff;
                var intValue = (bits >> 4) & 0xff;
                var fracValue = bits & 0xf;
                Timer.Prescaler = (intValue != 0 ? intValue : 256) + fracValue / 16.0;
                break;
            }
            case CHn_CTR:
                Timer.Set(bits & 0xffff);
                break;
            case CHn_CC:
                Cc = bits;
                CcUpdated = true;
                break;
            case CHn_TOP:
                Top = bits & 0xffff;
                TopUpdated = true;
                break;
        }
    }

    public void Reset()
    {
        WriteRegister(CHn_CSR, 0);
        WriteRegister(CHn_DIV, 0x01 << 4);
        WriteRegister(CHn_CTR, 0);
        WriteRegister(CHn_CC, 0);
        WriteRegister(CHn_TOP, 0xffff);
        CountingUp = true;
        Timer.Enable = false;
        Timer.Reset();
    }

    private void UpdateDoubleBuffered()
    {
        if (CcUpdated)
        {
            AlarmB.Target = Cc >> 16;
            AlarmA.Target = Cc & 0xffff;
            CcUpdated = false;
        }

        if (TopUpdated)
        {
            Timer.Top = Top;
            TopUpdated = false;
        }
    }

    private void Wrap()
    {
        _pwm.ChannelInterrupt(Index);
        UpdateDoubleBuffered();
        if ((Csr & CSR_PH_CORRECT) == 0)
        {
            SetA(AlarmA.Target > 0);
            SetB(AlarmB.Target > 0);
        }
    }

    public void SetA(bool value)
    {
        if ((Csr & CSR_A_INV) != 0)
        {
            value = !value;
        }

        _pwm.GpioSet(PinA1, value);
        if (PinA2 >= 0)
        {
            _pwm.GpioSet(PinA2, value);
        }
    }

    public void SetB(bool value)
    {
        if ((Csr & CSR_B_INV) != 0)
        {
            value = !value;
        }

        _pwm.GpioSet(PinB1, value);
        if (PinB2 >= 0)
        {
            _pwm.GpioSet(PinB2, value);
        }
    }

    public bool GpioBValue => _pwm.GpioRead(PinB1) || (PinB2 > 0 ? _pwm.GpioRead(PinB2) : false);

    public void SetBDirection(bool value)
    {
        _pwm.GpioSetDir(PinB1, value);
        if (PinB2 >= 0)
        {
            _pwm.GpioSetDir(PinB2, value);
        }
    }

    public void GpioBChanged()
    {
        var value = GpioBValue;
        if (value == LastBValue)
        {
            return;
        }

        LastBValue = value;
        switch (DivMode)
        {
            case PWMDivMode.BGated:
                UpdateEnable();
                break;

            case PWMDivMode.BRisingEdge:
                if (value)
                {
                    TickCounter++;
                }

                break;

            case PWMDivMode.BFallingEdge:
                if (!value)
                {
                    TickCounter++;
                }

                break;
        }

        if (TickCounter >= Timer.Prescaler)
        {
            Timer.Advance(1);
            TickCounter -= Timer.Prescaler;
        }
    }

    public void UpdateEnable()
    {
        var csr = Csr;
        var divMode = DivMode;
        var enable = (csr & CSR_EN) != 0;
        Timer.Enable =
            enable &&
            (divMode == PWMDivMode.FreeRunning || (divMode == PWMDivMode.BGated && GpioBValue));
    }

    /// <summary>rp2040js's en setter: CSR's EN from a number (any but 0 sets it). It has no getter.</summary>
    public long En
    {
        set
        {
            if (value != 0 && (Csr & CSR_EN) == 0)
            {
                UpdateDoubleBuffered();
            }

            if (value != 0)
            {
                Csr |= CSR_EN;
            }
            else
            {
                Csr &= ~CSR_EN;
            }

            UpdateEnable();
        }
    }
}

/// <summary>rp2040js's PWM: its eight slices, the GPIO levels and directions they drive, and the wrap interrupt.</summary>
public sealed class RPPWM : BasePeripheral
{
    /**
     * This register aliases the CSR_EN bits for all channels.
     * Writing to this register allows multiple channels to be enabled
     * or disabled simultaneously, so they can run in perfect sync.
     * For each channel, there is only one physical EN register bit,
     * which can be accessed through here or CHx_CSR.
     */
    private const uint EN = 0xa0;
    /** Raw Interrupts */
    private const uint INTR = 0xa4;
    /** Interrupt Enable */
    private const uint INTE = 0xa8;
    /** Interrupt Force */
    private const uint INTF = 0xac;
    /** Interrupt status after masking & forcing */
    private const uint INTS = 0xb0;

    private const uint INT_MASK = 0xff;

    private uint _intRaw;
    private uint _intEnable;
    private uint _intForce;

    public RPPWM(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        ArgumentNullException.ThrowIfNull(rp2040);
        Channels =
        [
            new PWMChannel(this, rp2040.Clock, 0),
            new PWMChannel(this, rp2040.Clock, 1),
            new PWMChannel(this, rp2040.Clock, 2),
            new PWMChannel(this, rp2040.Clock, 3),
            new PWMChannel(this, rp2040.Clock, 4),
            new PWMChannel(this, rp2040.Clock, 5),
            new PWMChannel(this, rp2040.Clock, 6),
            new PWMChannel(this, rp2040.Clock, 7),
        ];
    }

    public PWMChannel[] Channels { get; }

    /// <summary>The levels the slices drive, by GPIO: a JavaScript number (see the header).</summary>
    public double GpioValue { get; set; }

    /// <summary>The GPIOs the slices drive (their B pins are inputs in the B modes): a JavaScript number (see the header).</summary>
    public double GpioDirection { get; set; }

    public uint IntStatus => (_intRaw & _intEnable) | _intForce;

    public override uint ReadUint32(uint offset)
    {
        if (offset < EN)
        {
            var channel = (int)Math.Floor(offset / (double)0x14);
            return Channels[channel].ReadRegister(offset % 0x14);
        }

        switch (offset)
        {
            case EN:
                // kept from rp2040js: each channel's en has a setter and no getter, so EN reads (undefined << n) | ...,
                // 0 (the silicon reads each slice's CSR_EN)
                return 0;
            case INTR:
                return _intRaw;
            case INTE:
                return _intEnable;
            case INTF:
                return _intForce;
            case INTS:
                return IntStatus;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset < EN)
        {
            var channel = (int)Math.Floor(offset / (double)0x14);
            Channels[channel].WriteRegister(offset % 0x14, value);
            return;
        }

        var bits = unchecked((uint)value);
        switch (offset)
        {
            case EN:
                Channels[7].En = bits & (1 << 7);
                Channels[6].En = bits & (1 << 6);
                Channels[5].En = bits & (1 << 5);
                Channels[4].En = bits & (1 << 4);
                Channels[3].En = bits & (1 << 3);
                Channels[2].En = bits & (1 << 2);
                Channels[1].En = bits & (1 << 1);
                Channels[0].En = bits & (1 << 0);
                break;
            case INTR:
                _intRaw &= ~(bits & INT_MASK);
                CheckInterrupts();
                break;
            case INTE:
                _intEnable = bits & INT_MASK;
                CheckInterrupts();
                break;
            case INTF:
                _intForce = bits & INT_MASK;
                CheckInterrupts();
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }

    public double ClockFreq => Rp2040.ClkSys;

    public void ChannelInterrupt(int index)
    {
        _intRaw |= 1u << index;
        CheckInterrupts();

        // We also set the DMA Request (DREQ) for the channel
        // placeholder until dma.ts is ported: Rp2040.Dma.SetDREQ(DREQChannel.DREQ_PWM_WRAP0 + index);
    }

    public void CheckInterrupts()
    {
        Rp2040.SetInterrupt(IRQ.PWM_WRAP, IntStatus != 0);
    }

    public void GpioSet(int index, bool value)
    {
        var bit = Js.ShiftLeft(1, index);
        double newGpioValue = value ? Js.ToInt32(GpioValue) | bit : Js.ToInt32(GpioValue) & ~bit;
        if (GpioValue != newGpioValue)
        {
            GpioValue = newGpioValue;
            Rp2040.Gpio[index].CheckForUpdates();
        }
    }

    public void GpioSetDir(int index, bool output)
    {
        var bit = Js.ShiftLeft(1, index);
        double newGpioDirection = output ? Js.ToInt32(GpioDirection) | bit : Js.ToInt32(GpioDirection) & ~bit;
        if (GpioDirection != newGpioDirection)
        {
            GpioDirection = newGpioDirection;
            Rp2040.Gpio[index].CheckForUpdates();
        }
    }

    public bool GpioRead(int index)
    {
        return Rp2040.Gpio[index].InputValue;
    }

    public void GpioOnInput(int index)
    {
        // kept from rp2040js: && where & was meant, so any direction but 0 returns here (the B pins' edges count only
        // while no slice drives a pin)
        if (GpioDirection != 0 && Js.ShiftLeft(1, index) != 0)
        {
            return;
        }

        foreach (var channel in Channels)
        {
            if (channel.PinB1 == index || channel.PinB2 == index)
            {
                channel.GpioBChanged();
            }
        }
    }

    public void Reset()
    {
        GpioDirection = 0xffffffff;
        foreach (var channel in Channels)
        {
            channel.Reset();
        }
    }
}
