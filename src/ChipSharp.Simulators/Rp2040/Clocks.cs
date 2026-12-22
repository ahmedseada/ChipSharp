// Ported to C# from wokwi/rp2040js src/peripherals/clocks.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); each
// register is kept as its 32 bits (a uint: JavaScript keeps the number written, but every use of it is a bitwise
// operator or a read, which give the same bits); clockDivisor's fraction is divided as a double, as JavaScript's / does.
// Nothing else.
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

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// rp2040js's clock generators (CLOCKS): each one's CTRL and DIV registers as written, and the frequencies of clk_ref,
/// clk_sys and clk_peri worked out from them and from the PLLs and oscillators, which <see cref="RP2040.UpdateClocks"/>
/// takes.
/// </summary>
public sealed class RPClocks : BasePeripheral
{
    private const uint CLK_GPOUT0_CTRL = 0x00;
    private const uint CLK_GPOUT0_DIV = 0x04;
    private const uint CLK_GPOUT0_SELECTED = 0x8;
    private const uint CLK_GPOUT1_CTRL = 0x0c;
    private const uint CLK_GPOUT1_DIV = 0x10;
    private const uint CLK_GPOUT1_SELECTED = 0x14;
    private const uint CLK_GPOUT2_CTRL = 0x18;
    private const uint CLK_GPOUT2_DIV = 0x01c;
    private const uint CLK_GPOUT2_SELECTED = 0x20;
    private const uint CLK_GPOUT3_CTRL = 0x24;
    private const uint CLK_GPOUT3_DIV = 0x28;
    private const uint CLK_GPOUT3_SELECTED = 0x2c;
    private const uint CLK_REF_CTRL = 0x30;
    private const uint CLK_REF_DIV = 0x34;
    private const uint CLK_REF_SELECTED = 0x38;
    private const uint CLK_SYS_CTRL = 0x3c;
    private const uint CLK_SYS_DIV = 0x40;
    private const uint CLK_SYS_SELECTED = 0x44;
    private const uint CLK_PERI_CTRL = 0x48;
    private const uint CLK_PERI_DIV = 0x4c;
    private const uint CLK_PERI_SELECTED = 0x50;
    private const uint CLK_USB_CTRL = 0x54;
    private const uint CLK_USB_DIV = 0x58;
    private const uint CLK_USB_SELECTED = 0x5c;
    private const uint CLK_ADC_CTRL = 0x60;
    private const uint CLK_ADC_DIV = 0x64;
    private const uint CLK_ADC_SELECTED = 0x68;
    private const uint CLK_RTC_CTRL = 0x6c;
    private const uint CLK_RTC_DIV = 0x70;
    private const uint CLK_RTC_SELECTED = 0x74;
    private const uint CLK_SYS_RESUS_CTRL = 0x78;
    private const uint CLK_SYS_RESUS_STATUS = 0x7c;

    // CLK_REF_CTRL
    private const uint CLK_REF_CTRL_SRC_MASK = 0x3;
    private const uint CLK_REF_CTRL_SRC_ROSC = 0x0;
    private const uint CLK_REF_CTRL_SRC_AUX = 0x1;
    private const uint CLK_REF_CTRL_SRC_XOSC = 0x2;
    private const int CLK_REF_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_REF_CTRL_AUXSRC_MASK = 0x3;
    private const uint CLK_REF_CTRL_AUXSRC_PLL_USB = 0x0;

    // CLK_REF_DIV has no fractional part, only INT (bits 9:8)
    private const uint CLK_REF_DIV_INT_BITS = 0x300;

    // CLK_SYS_CTRL
    private const uint CLK_SYS_CTRL_SRC_MASK = 0x1;
    private const uint CLK_SYS_CTRL_SRC_REF = 0x0;
    private const int CLK_SYS_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_SYS_CTRL_AUXSRC_MASK = 0x7;
    private const uint CLK_SYS_CTRL_AUXSRC_PLL_SYS = 0x0;
    private const uint CLK_SYS_CTRL_AUXSRC_PLL_USB = 0x1;
    private const uint CLK_SYS_CTRL_AUXSRC_ROSC = 0x2;
    private const uint CLK_SYS_CTRL_AUXSRC_XOSC = 0x3;

    // CLK_PERI_CTRL. clk_peri has no SRC mux and no divider: it is driven straight from AUXSRC,
    // which uses its own encoding (not the CLK_SYS one).
    private const uint CLK_PERI_CTRL_ENABLE = 1 << 11;
    private const uint CLK_PERI_CTRL_KILL = 1 << 10;
    private const int CLK_PERI_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_PERI_CTRL_AUXSRC_MASK = 0x7;
    private const uint CLK_PERI_CTRL_AUXSRC_CLK_SYS = 0x0;
    private const uint CLK_PERI_CTRL_AUXSRC_PLL_SYS = 0x1;
    private const uint CLK_PERI_CTRL_AUXSRC_PLL_USB = 0x2;
    private const uint CLK_PERI_CTRL_AUXSRC_ROSC = 0x3;
    private const uint CLK_PERI_CTRL_AUXSRC_XOSC = 0x4;

    // CLK_x_DIV: 24.8 fixed point (INT bits 31:8, FRAC bits 7:0)
    private const int CLK_DIV_INT_SHIFT = 8;
    private const uint CLK_DIV_FRAC_MASK = 0xff;

    public RPClocks(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public uint Gpout0Ctrl { get; set; }

    public uint Gpout0Div { get; set; } = 0x100;

    public uint Gpout1Ctrl { get; set; }

    public uint Gpout1Div { get; set; } = 0x100;

    public uint Gpout2Ctrl { get; set; }

    public uint Gpout2Div { get; set; } = 0x100;

    public uint Gpout3Ctrl { get; set; }

    public uint Gpout3Div { get; set; } = 0x100;

    public uint RefCtrl { get; set; }

    public uint RefDiv { get; set; } = 0x100;

    public uint PeriCtrl { get; set; }

    public uint PeriDiv { get; set; } = 0x100;

    public uint UsbCtrl { get; set; }

    public uint UsbDiv { get; set; } = 0x100;

    public uint SysCtrl { get; set; }

    public uint SysDiv { get; set; } = 0x100;

    public uint AdcCtrl { get; set; }

    public uint AdcDiv { get; set; } = 0x100;

    public uint RtcCtrl { get; set; }

    public uint RtcDiv { get; set; } = 0x100;

    /// <summary>Decodes a CLK_x_DIV register value. INT = 0 means divide by 2^16.</summary>
    private static double ClockDivisor(uint div)
    {
        var @int = div >> CLK_DIV_INT_SHIFT;
        return @int != 0 ? @int + (div & CLK_DIV_FRAC_MASK) / 256.0 : 0x10000;
    }

    /// <summary>clk_ref frequency, in Hz. GPIN0/GPIN1 are not modelled and yield 0.</summary>
    public double RefFreq => RefSourceFreq / ClockDivisor(RefDiv & CLK_REF_DIV_INT_BITS);

    /// <summary>clk_sys frequency, in Hz. GPIN0/GPIN1 are not modelled and yield 0.</summary>
    public double SysFreq => SysSourceFreq / ClockDivisor(SysDiv);

    /// <summary>
    /// clk_peri frequency, in Hz. Feeds the UART and SPI baud rate generators. Returns 0 while
    /// the clock generator is stopped, and for the GPIN0/GPIN1 sources we do not model.
    /// </summary>
    public double PeriFreq
    {
        get
        {
            var rp2040 = Rp2040;
            if ((PeriCtrl & CLK_PERI_CTRL_ENABLE) == 0 || (PeriCtrl & CLK_PERI_CTRL_KILL) != 0)
            {
                return 0;
            }

            switch ((PeriCtrl >> CLK_PERI_CTRL_AUXSRC_SHIFT) & CLK_PERI_CTRL_AUXSRC_MASK)
            {
                case CLK_PERI_CTRL_AUXSRC_CLK_SYS:
                    return SysFreq;
                case CLK_PERI_CTRL_AUXSRC_PLL_SYS:
                    return rp2040.PllSys.Frequency;
                case CLK_PERI_CTRL_AUXSRC_PLL_USB:
                    return rp2040.PllUsb.Frequency;
                case CLK_PERI_CTRL_AUXSRC_ROSC:
                    return rp2040.RoscFreq;
                case CLK_PERI_CTRL_AUXSRC_XOSC:
                    return rp2040.XoscFreq;
                default:
                    return 0;
            }
        }
    }

    private double RefSourceFreq
    {
        get
        {
            var rp2040 = Rp2040;
            switch (RefCtrl & CLK_REF_CTRL_SRC_MASK)
            {
                case CLK_REF_CTRL_SRC_ROSC:
                    return rp2040.RoscFreq;
                case CLK_REF_CTRL_SRC_XOSC:
                    return rp2040.XoscFreq;
                case CLK_REF_CTRL_SRC_AUX:
                {
                    var auxsrc = (RefCtrl >> CLK_REF_CTRL_AUXSRC_SHIFT) & CLK_REF_CTRL_AUXSRC_MASK;
                    return auxsrc == CLK_REF_CTRL_AUXSRC_PLL_USB ? rp2040.PllUsb.Frequency : 0;
                }
                default:
                    return 0;
            }
        }
    }

    private double SysSourceFreq
    {
        get
        {
            var rp2040 = Rp2040;
            if ((SysCtrl & CLK_SYS_CTRL_SRC_MASK) == CLK_SYS_CTRL_SRC_REF)
            {
                return RefFreq;
            }

            switch ((SysCtrl >> CLK_SYS_CTRL_AUXSRC_SHIFT) & CLK_SYS_CTRL_AUXSRC_MASK)
            {
                case CLK_SYS_CTRL_AUXSRC_PLL_SYS:
                    return rp2040.PllSys.Frequency;
                case CLK_SYS_CTRL_AUXSRC_PLL_USB:
                    return rp2040.PllUsb.Frequency;
                case CLK_SYS_CTRL_AUXSRC_ROSC:
                    return rp2040.RoscFreq;
                case CLK_SYS_CTRL_AUXSRC_XOSC:
                    return rp2040.XoscFreq;
                default:
                    return 0;
            }
        }
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case CLK_GPOUT0_CTRL:
                return Gpout0Ctrl & 0b100110001110111100000;
            case CLK_GPOUT0_DIV:
                return Gpout0Div;
            case CLK_GPOUT0_SELECTED:
                return 1;
            case CLK_GPOUT1_CTRL:
                return Gpout1Ctrl & 0b100110001110111100000;
            case CLK_GPOUT1_DIV:
                return Gpout1Div;
            case CLK_GPOUT1_SELECTED:
                return 1;
            case CLK_GPOUT2_CTRL:
                return Gpout2Ctrl & 0b100110001110111100000;
            case CLK_GPOUT2_DIV:
                return Gpout2Div;
            case CLK_GPOUT2_SELECTED:
                return 1;
            case CLK_GPOUT3_CTRL:
                return Gpout3Ctrl & 0b100110001110111100000;
            case CLK_GPOUT3_DIV:
                return Gpout3Div;
            case CLK_GPOUT3_SELECTED:
                return 1;
            case CLK_REF_CTRL:
                return RefCtrl & 0b000001100011;
            case CLK_REF_DIV:
                // kept from rp2040js: the mask is 0x30 (bits 5:4), so a divisor written reads back as 0; the silicon
                // reads INT in bits 9:8 (datasheet 2.15.7, CLK_REF_DIV)
                return RefDiv & 0x30; // b8..9 = int divisor. no frac divisor present
            case CLK_REF_SELECTED:
                return 1u << (int)(RefCtrl & 0x03);
            case CLK_SYS_CTRL:
                return SysCtrl & 0b000011100001;
            case CLK_SYS_DIV:
                return SysDiv;
            case CLK_SYS_SELECTED:
                return 1u << (int)(SysCtrl & 0x01);
            case CLK_PERI_CTRL:
                return PeriCtrl & 0b110011100000;
            case CLK_PERI_DIV:
                return PeriDiv;
            case CLK_PERI_SELECTED:
                return 1;
            case CLK_USB_CTRL:
                return UsbCtrl & 0b100110000110011100000;
            case CLK_USB_DIV:
                return UsbDiv;
            case CLK_USB_SELECTED:
                return 1;
            case CLK_ADC_CTRL:
                return AdcCtrl & 0b100110000110011100000;
            case CLK_ADC_DIV:
                // kept from rp2040js: the mask is 0x30 (bits 5:4); the silicon reads INT in bits 9:8 (CLK_ADC_DIV)
                return AdcDiv & 0x30;
            case CLK_ADC_SELECTED:
                return 1;
            case CLK_RTC_CTRL:
                return RtcCtrl & 0b100110000110011100000;
            case CLK_RTC_DIV:
                // kept from rp2040js: the mask is 0x30 (bits 5:4); the silicon reads INT in bits 31:8 and FRAC in 7:0
                // (CLK_RTC_DIV)
                return RtcDiv & 0x30;
            case CLK_RTC_SELECTED:
                return 1;
            case CLK_SYS_RESUS_CTRL:
                return 0xff;
            case CLK_SYS_RESUS_STATUS:
                return 0; /* clock resus not implemented */
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case CLK_GPOUT0_CTRL:
                Gpout0Ctrl = bits;
                break;
            case CLK_GPOUT0_DIV:
                Gpout0Div = bits;
                break;
            case CLK_GPOUT1_CTRL:
                Gpout1Ctrl = bits;
                break;
            case CLK_GPOUT1_DIV:
                Gpout1Div = bits;
                break;
            case CLK_GPOUT2_CTRL:
                Gpout2Ctrl = bits;
                break;
            case CLK_GPOUT2_DIV:
                Gpout2Div = bits;
                break;
            case CLK_GPOUT3_CTRL:
                Gpout3Ctrl = bits;
                break;
            case CLK_GPOUT3_DIV:
                Gpout3Div = bits;
                break;
            case CLK_REF_CTRL:
                RefCtrl = bits;
                Rp2040.UpdateClocks();
                break;
            case CLK_REF_DIV:
                RefDiv = bits;
                Rp2040.UpdateClocks();
                break;
            case CLK_SYS_CTRL:
                SysCtrl = bits;
                Rp2040.UpdateClocks();
                break;
            case CLK_SYS_DIV:
                SysDiv = bits;
                Rp2040.UpdateClocks();
                break;
            case CLK_PERI_CTRL:
                PeriCtrl = bits;
                Rp2040.UpdateClocks();
                break;
            case CLK_PERI_DIV:
                PeriDiv = bits;
                break;
            case CLK_USB_CTRL:
                UsbCtrl = bits;
                break;
            case CLK_USB_DIV:
                UsbDiv = bits;
                break;
            case CLK_ADC_CTRL:
                AdcCtrl = bits;
                break;
            case CLK_ADC_DIV:
                AdcDiv = bits;
                break;
            case CLK_RTC_CTRL:
                RtcCtrl = bits;
                break;
            case CLK_RTC_DIV:
                RtcDiv = bits;
                break;
            case CLK_SYS_RESUS_CTRL:
                return; /* clock resus not implemented */
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
