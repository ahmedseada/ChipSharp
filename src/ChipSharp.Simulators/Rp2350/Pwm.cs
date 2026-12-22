// Ported to C# from c1570/rp2350js src/peripherals/pwm.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); a
// channel's CSR, DIV, CC and TOP are kept as their 32 bits (uints: every use of them is a bitwise operator or a read);
// gpioValue is an int (the int32 JavaScript's | and & give it, from pins 0 to 29 only) and gpioDirection a uint (its
// >>> 0); tickCounter a double; the alarms' callback classes (PWMChannelAAlarmCallback, PWMChannelBAlarmCallback,
// PWMChannelBottomAlarmCallback) are the Actions the Timer32PeriodicAlarms are given, with the chip's console.warn
// (ConsoleWarn) for their warning; the en setter is a write-only property En taking the number, and EN's read, which
// reads each channel's missing en getter (undefined, 0 to <<), is 0; the clock is the chip's IClock (rp2350js casts
// it to its SimulationClock); no save-state code (transferState). Ported apart from Rp2040.RPPWM: rp2350js's differs
// in its constructor's interrupt and DREQ, clkSysChanged, the PH_ADV and PH_RET test, gpioSetDir's >>> 0 and
// gpioOnInput's & (rp2040js has &&). Nothing else.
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

using System.Globalization;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>What a PWM slice counts: clk_sys through its divider, or its B pin (pwm.ts's PWMDivMode).</summary>
public enum PWMDivMode
{
    FreeRunning,
    BGated,
    BRisingEdge,
    BFallingEdge,
}

/// <summary>
/// One of the PWM's slices (a channel pair A and B): its counter (<see cref="Timer"/>, a <see cref="Timer32"/> at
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
        var name = Index.ToString(CultureInfo.InvariantCulture);
        Timer = new Timer32($"PWM_Ch{name}_timer", Clock, _pwm.ClockFreq);
        AlarmA = new Timer32PeriodicAlarm($"PWM_Ch{name}_alarmA", Timer, () => SetA(false), pwm.ConsoleWarn);
        AlarmB = new Timer32PeriodicAlarm($"PWM_Ch{name}_alarmB", Timer, () => SetB(false), pwm.ConsoleWarn);
        AlarmBottom = new Timer32PeriodicAlarm($"PWM_Ch{name}_alarmBottom", Timer, () => Wrap(), pwm.ConsoleWarn);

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

                Csr = bits & ~(CSR_PH_ADV | CSR_PH_RET);
                // kept from rp2350js: PH_ADV and PH_RET are tested in csr after they were cleared from it, so they
                // never advance or retard the counter (the silicon's advance or retard its phase by one count: RP2350
                // datasheet 12.5)
                if ((Csr & CSR_PH_ADV) != 0)
                {
                    Timer.Advance(1);
                }

                if ((Csr & CSR_PH_RET) != 0)
                {
                    Timer.Advance(-1);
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

    public void Wrap()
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

    /// <summary>rp2350js's en setter: CSR's EN from a number (any but 0 sets it). It has no getter.</summary>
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

/// <summary>
/// rp2350js's PWM: its eight slices, the GPIO levels and directions they drive, the wrap interrupt and the slices' DREQs.
/// </summary>
// kept from rp2350js: the RP2040's PWM, eight slices with EN, INTR, INTE, INTF and INTS at 0xa0 to 0xb0, one wrap
// interrupt (PWM_IRQ_WRAP_0) and each slice's A2 and B2 pins at 16 + 2n; the silicon's RP2350 has twelve slices, EN at
// 0xf0, two wrap interrupts with their own enables, and slices 8 to 11 on GPIO 32 to 47 (RP2350 datasheet 12.5)
public sealed class RPPWM : BasePeripheral<IRPChip>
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

    public RPPWM(IRPChip rpchip, string name, int pwm_wrap_irq, int pwm_dreq_base)
        : base(rpchip, name)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        PwmWrapIrq = pwm_wrap_irq;
        PwmDreqBase = pwm_dreq_base;
        Channels =
        [
            new PWMChannel(this, rpchip.Clock, 0),
            new PWMChannel(this, rpchip.Clock, 1),
            new PWMChannel(this, rpchip.Clock, 2),
            new PWMChannel(this, rpchip.Clock, 3),
            new PWMChannel(this, rpchip.Clock, 4),
            new PWMChannel(this, rpchip.Clock, 5),
            new PWMChannel(this, rpchip.Clock, 6),
            new PWMChannel(this, rpchip.Clock, 7),
        ];
    }

    public PWMChannel[] Channels { get; }

    public int PwmWrapIrq { get; }

    public int PwmDreqBase { get; }

    /// <summary>The levels the slices drive, by GPIO (bit n for GPIO n).</summary>
    public int GpioValue { get; set; }

    /// <summary>The GPIOs the slices drive (their B pins are inputs in the B modes).</summary>
    public uint GpioDirection { get; set; }

    public uint IntStatus => (_intRaw & _intEnable) | _intForce;

    /// <summary>Where the slices' alarms warn (the chip's console.warn).</summary>
    internal TextWriter ConsoleWarn => Rpchip.ConsoleWarn;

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
                // kept from rp2350js: each channel's en has a setter and no getter, so EN reads (undefined << n) | ...,
                // 0 (the silicon reads each slice's CSR_EN: RP2350 datasheet 12.5)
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

    public double ClockFreq => Rpchip.ClkSys;

    /// <summary>Called after a clk_sys change: retunes every channel's counter to the new rate.</summary>
    public void ClkSysChanged()
    {
        foreach (var channel in Channels)
        {
            channel.Timer.Frequency = ClockFreq;
        }
    }

    public void ChannelInterrupt(int index)
    {
        _intRaw |= 1u << index;
        CheckInterrupts();

        // We also set the DMA Request (DREQ) for the channel
        Rpchip.DmaSetDREQ(PwmDreqBase + index);
    }

    public void CheckInterrupts()
    {
        Rpchip.SetInterrupt(PwmWrapIrq, IntStatus != 0);
    }

    public void GpioSet(int index, bool value)
    {
        var bit = 1 << index;
        var newGpioValue = value ? GpioValue | bit : GpioValue & ~bit;
        if (GpioValue != newGpioValue)
        {
            GpioValue = newGpioValue;
            Rpchip.Gpio[index].CheckForUpdates();
        }
    }

    public void GpioSetDir(int index, bool output)
    {
        var bit = 1u << index;
        // `>>> 0`: the bitwise ops yield a signed int32, so without it the reset value
        // 0xffffffff never compares equal to its own unchanged result.
        var newGpioDirection = output ? GpioDirection | bit : GpioDirection & ~bit;
        if (GpioDirection != newGpioDirection)
        {
            GpioDirection = newGpioDirection;
            Rpchip.Gpio[index].CheckForUpdates();
        }
    }

    public bool GpioRead(int index)
    {
        return Rpchip.Gpio[index].InputValue;
    }

    public void GpioOnInput(int index)
    {
        // `&`, not `&&`: this skips pins configured as outputs. With `&&` the whole check was
        // just "is gpioDirection non-zero", which after reset is always true, so B-pin input
        // changes never reached the channels and the B-gated/edge div modes never counted.
        if ((GpioDirection & (1u << index)) != 0)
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
