// Ported to C# from c1570/rp2350js src/peripherals/clocks.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); each
// register is kept as its 32 bits (a uint: JavaScript keeps the number written, but every use of it is a bitwise
// operator or a read, which give the same bits); the frequencies are doubles, and clockDivisor's fraction is divided as
// a double, as JavaScript's / does; transferState (the save state) is not ported. Nothing else.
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

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// RP2040/RP2350 CLOCKS peripheral.
///
/// Registers that only latch a value (GPOUT, USB, ADC and the RP2040 RTC / RP2350 HSTX
/// clock groups) are stored for read-back; the clk_ref and clk_sys generators are
/// actually derived, so `clkSys` follows `set_sys_clock_khz()` and friends:
///
///   clk_ref = src / REF_DIV.INT      (src = rosc, xosc, or aux: pll_usb)
///   clk_sys = clk_ref / CLK_SYS_DIV  (or an aux source: pll_sys, pll_usb, rosc, xosc)
///
/// Per-chip differences live in the readonly layout fields set by the constructor: the
/// later register groups move, the CLK_REF_DIV INT field widens from 2 to 8 bits, and
/// the general clock dividers go from 24.8 fixed point (RP2040) to 16.16 (RP2350).
/// </summary>
public sealed class RPClocks : BasePeripheral<IRPChip>
{
    // Register offsets shared by both chips. The GPOUT0-3, CLK_REF, CLK_SYS and CLK_PERI
    // groups sit at the same addresses on the RP2040 and the RP2350; the later groups
    // (USB/ADC/RTC-vs-HSTX/RESUS/FC0) move around, and get per-chip offsets below.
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

    // CLK_REF_CTRL: SRC is the same on both chips (rosc/aux/xosc, +lposc on RP2350,
    // which we do not model); AUXSRC uses the same encoding (pll_usb/gpin0/gpin1, and
    // on the RP2350 pll_usb_primary_ref_opcg, which we also do not model).
    private const uint CLK_REF_CTRL_SRC_MASK = 0x3;
    private const uint CLK_REF_CTRL_SRC_ROSC = 0x0;
    private const uint CLK_REF_CTRL_SRC_AUX = 0x1;
    private const uint CLK_REF_CTRL_SRC_XOSC = 0x2;
    private const int CLK_REF_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_REF_CTRL_AUXSRC_MASK = 0x3;
    private const uint CLK_REF_CTRL_AUXSRC_PLL_USB = 0x0;

    // CLK_SYS_CTRL (identical on both chips)
    private const uint CLK_SYS_CTRL_SRC_MASK = 0x1;
    private const uint CLK_SYS_CTRL_SRC_REF = 0x0;
    private const int CLK_SYS_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_SYS_CTRL_AUXSRC_MASK = 0x7;
    private const uint CLK_SYS_CTRL_AUXSRC_PLL_SYS = 0x0;
    private const uint CLK_SYS_CTRL_AUXSRC_PLL_USB = 0x1;
    private const uint CLK_SYS_CTRL_AUXSRC_ROSC = 0x2;
    private const uint CLK_SYS_CTRL_AUXSRC_XOSC = 0x3;

    // CLK_PERI_CTRL. clk_peri has no SRC mux: it is driven straight from AUXSRC, which uses
    // its own encoding (not the CLK_SYS one). Same bits on both chips; the RP2350 also has
    // a CLK_PERI_DIV integer divider (see clkPeriHasDiv).
    private const uint CLK_PERI_CTRL_ENABLE = 1 << 11;
    private const uint CLK_PERI_CTRL_KILL = 1 << 10;
    private const int CLK_PERI_CTRL_AUXSRC_SHIFT = 5;
    private const uint CLK_PERI_CTRL_AUXSRC_MASK = 0x7;
    private const uint CLK_PERI_CTRL_AUXSRC_CLK_SYS = 0x0;
    private const uint CLK_PERI_CTRL_AUXSRC_PLL_SYS = 0x1;
    private const uint CLK_PERI_CTRL_AUXSRC_PLL_USB = 0x2;
    private const uint CLK_PERI_CTRL_AUXSRC_ROSC = 0x3;
    private const uint CLK_PERI_CTRL_AUXSRC_XOSC = 0x4;

    public RPClocks(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
        // Dynamic switch case offset — use if/else instead for C compatibility
        if (rpchip.Identifier == "rp2350")
        {
            ClkFc0StatusOffset = 0xa4;
            ClkUsbCtrlOffset = 0x60;
            ClkAdcCtrlOffset = 0x6c;
            ClkRtcCtrlOffset = 0x54; // HSTX clock
            ClkResusCtrlOffset = 0x84;
            RefDivIntShift = 16;
            RefDivIntMask = 0xff0000;
            ClkDivIntShift = 16;
            ClkDivFracMask = 0xffff;
            ClkPeriHasDiv = true;
        }
        else
        {
            ClkFc0StatusOffset = 0x98;
            ClkUsbCtrlOffset = 0x54;
            ClkAdcCtrlOffset = 0x60;
            ClkRtcCtrlOffset = 0x6c; // RTC clock
            ClkResusCtrlOffset = 0x78;
            RefDivIntShift = 8;
            RefDivIntMask = 0x300;
            ClkDivIntShift = 8;
            ClkDivFracMask = 0xff;
            ClkPeriHasDiv = false;
        }

        // Reset values for the dividers that matter, in each chip's fixed-point format.
        var divReset = 1u << ClkDivIntShift;
        Gpout0Div = divReset;
        Gpout1Div = divReset;
        Gpout2Div = divReset;
        Gpout3Div = divReset;
        RefDiv = 1u << RefDivIntShift;
        SysDiv = divReset;
        PeriDiv = divReset;
        UsbDiv = divReset;
        AdcDiv = divReset;
        RtcDiv = divReset;
    }

    public uint Gpout0Ctrl { get; set; }

    public uint Gpout0Div { get; set; }

    public uint Gpout1Ctrl { get; set; }

    public uint Gpout1Div { get; set; }

    public uint Gpout2Ctrl { get; set; }

    public uint Gpout2Div { get; set; }

    public uint Gpout3Ctrl { get; set; }

    public uint Gpout3Div { get; set; }

    public uint RefCtrl { get; set; }

    public uint RefDiv { get; set; }

    public uint SysCtrl { get; set; }

    public uint SysDiv { get; set; }

    public uint PeriCtrl { get; set; }

    public uint PeriDiv { get; set; }

    public uint UsbCtrl { get; set; }

    public uint UsbDiv { get; set; }

    public uint AdcCtrl { get; set; }

    public uint AdcDiv { get; set; }

    // Fourth general-purpose clock group: RTC on the RP2040, HSTX on the RP2350.
    public uint RtcCtrl { get; set; }

    public uint RtcDiv { get; set; }

    // Fixed by the chip type; readonly so the save-state coverage test can tell.
    public uint ClkFc0StatusOffset { get; }

    /// <summary>Offset of CLK_USB_CTRL (USB clock group: ctrl/div/selected at +0/+4/+8).</summary>
    public uint ClkUsbCtrlOffset { get; }

    /// <summary>Offset of CLK_ADC_CTRL (ADC clock group: ctrl/div/selected at +0/+4/+8).</summary>
    public uint ClkAdcCtrlOffset { get; }

    /// <summary>Offset of CLK_RTC_CTRL (RP2040) / CLK_HSTX_CTRL (RP2350), ctrl/div/selected.</summary>
    public uint ClkRtcCtrlOffset { get; }

    /// <summary>Offset of CLK_SYS_RESUS_CTRL; status follows at +4.</summary>
    public uint ClkResusCtrlOffset { get; }

    /// <summary>CLK_REF_DIV.INT shift: bits 9:8 on the RP2040, bits 23:16 on the RP2350.</summary>
    public int RefDivIntShift { get; }

    /// <summary>CLK_REF_DIV.INT field mask.</summary>
    public uint RefDivIntMask { get; }

    /// <summary>CLK_x_DIV fixed-point split: INT is bits 31:8 on the RP2040, bits 31:16 on the RP2350.</summary>
    public int ClkDivIntShift { get; }

    /// <summary>CLK_x_DIV fractional field mask: 0xff (24.8) on the RP2040, 0xffff (16.16) on the RP2350.</summary>
    public uint ClkDivFracMask { get; }

    /// <summary>Whether clk_peri has a divider (CLK_PERI_DIV): RP2350 yes, RP2040 no.</summary>
    public bool ClkPeriHasDiv { get; }

    /// <summary>clk_ref frequency, in Hz. GPIN0/GPIN1 and (RP2350) LPOSC are not modelled and yield 0.</summary>
    public double RefFreq => RefSourceFreq / RefDivisor();

    /// <summary>clk_sys frequency, in Hz. GPIN0/GPIN1 are not modelled and yield 0.</summary>
    public double SysFreq => SysSourceFreq / ClockDivisor(SysDiv);

    /// <summary>
    /// clk_peri frequency, in Hz. Feeds the UART and SPI baud rate generators. Returns 0
    /// while the clock generator is stopped, and for the GPIN0/GPIN1 sources we do not
    /// model. The RP2350's CLK_PERI_DIV applies on top of the source; the RP2040 has no
    /// clk_peri divider.
    /// </summary>
    public double PeriFreq
    {
        get
        {
            if ((PeriCtrl & CLK_PERI_CTRL_ENABLE) == 0 || (PeriCtrl & CLK_PERI_CTRL_KILL) != 0)
            {
                return 0;
            }

            double freq;
            switch ((PeriCtrl >> CLK_PERI_CTRL_AUXSRC_SHIFT) & CLK_PERI_CTRL_AUXSRC_MASK)
            {
                case CLK_PERI_CTRL_AUXSRC_CLK_SYS:
                    freq = SysFreq;
                    break;
                case CLK_PERI_CTRL_AUXSRC_PLL_SYS:
                    freq = Rpchip.GetPllSysFrequency();
                    break;
                case CLK_PERI_CTRL_AUXSRC_PLL_USB:
                    freq = Rpchip.GetPllUsbFrequency();
                    break;
                case CLK_PERI_CTRL_AUXSRC_ROSC:
                    freq = Rpchip.RoscFreq;
                    break;
                case CLK_PERI_CTRL_AUXSRC_XOSC:
                    freq = Rpchip.XoscFreq;
                    break;
                default:
                    return 0;
            }

            return freq / PeriDivisor();
        }
    }

    /// <summary>Decodes CLK_PERI_DIV: a no-op on the RP2040, an INT divisor on the RP2350.</summary>
    private double PeriDivisor()
    {
        if (!ClkPeriHasDiv)
        {
            return 1;
        }

        var @int = (PeriDiv >> 16) & 0x3;
        return @int != 0 ? @int : 0x10000;
    }

    private double RefSourceFreq
    {
        get
        {
            switch (RefCtrl & CLK_REF_CTRL_SRC_MASK)
            {
                case CLK_REF_CTRL_SRC_ROSC:
                    return Rpchip.RoscFreq;
                case CLK_REF_CTRL_SRC_XOSC:
                    return Rpchip.XoscFreq;
                case CLK_REF_CTRL_SRC_AUX:
                {
                    var auxsrc = (RefCtrl >> CLK_REF_CTRL_AUXSRC_SHIFT) & CLK_REF_CTRL_AUXSRC_MASK;
                    return auxsrc == CLK_REF_CTRL_AUXSRC_PLL_USB ? Rpchip.GetPllUsbFrequency() : 0;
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
            if ((SysCtrl & CLK_SYS_CTRL_SRC_MASK) == CLK_SYS_CTRL_SRC_REF)
            {
                return RefFreq;
            }

            switch ((SysCtrl >> CLK_SYS_CTRL_AUXSRC_SHIFT) & CLK_SYS_CTRL_AUXSRC_MASK)
            {
                case CLK_SYS_CTRL_AUXSRC_PLL_SYS:
                    return Rpchip.GetPllSysFrequency();
                case CLK_SYS_CTRL_AUXSRC_PLL_USB:
                    return Rpchip.GetPllUsbFrequency();
                case CLK_SYS_CTRL_AUXSRC_ROSC:
                    return Rpchip.RoscFreq;
                case CLK_SYS_CTRL_AUXSRC_XOSC:
                    return Rpchip.XoscFreq;
                default:
                    return 0;
            }
        }
    }

    /// <summary>
    /// Decodes a CLK_SYS_DIV/CLK_GPOUTx_DIV value: 24.8 fixed point on the RP2040, 16.16 on
    /// the RP2350. INT = 0 means divide by 2^16.
    /// </summary>
    private double ClockDivisor(uint div)
    {
        var @int = div >> ClkDivIntShift;
        return @int != 0 ? @int + (div & ClkDivFracMask) / (double)(ClkDivFracMask + 1) : 0x10000;
    }

    /// <summary>Decodes CLK_REF_DIV, which has no fractional part on either chip.</summary>
    private double RefDivisor()
    {
        var @int = (RefDiv >> RefDivIntShift) & (RefDivIntMask >> RefDivIntShift);
        return @int != 0 ? @int : 0x10000;
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset == ClkFc0StatusOffset)
        {
            // kept from rp2350js: the frequency counter always says done and passed, and counts nothing
            return 0b10001; // done, passed
        }

        // The later clock groups move between the chips; ctrl/div/selected at +0/+4/+8.
        if (offset == ClkUsbCtrlOffset)
        {
            return UsbCtrl & 0b100110000110011100000;
        }

        if (offset == ClkUsbCtrlOffset + 4)
        {
            return UsbDiv;
        }

        if (offset == ClkUsbCtrlOffset + 8)
        {
            return 1;
        }

        if (offset == ClkAdcCtrlOffset)
        {
            return AdcCtrl & 0b100110000110011100000;
        }

        if (offset == ClkAdcCtrlOffset + 4)
        {
            return AdcDiv & (0x3u << ClkDivIntShift); // INT only, no frac
        }

        if (offset == ClkAdcCtrlOffset + 8)
        {
            return 1;
        }

        if (offset == ClkRtcCtrlOffset)
        {
            return RtcCtrl & 0b100110000110011100000;
        }

        if (offset == ClkRtcCtrlOffset + 4)
        {
            return RtcDiv & (0x3u << ClkDivIntShift); // INT only, no frac
        }

        if (offset == ClkRtcCtrlOffset + 8)
        {
            return 1;
        }

        if (offset == ClkResusCtrlOffset)
        {
            return 0xff;
        }

        if (offset == ClkResusCtrlOffset + 4)
        {
            return 0; /* clock resus not implemented */
        }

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
                return RefDiv & RefDivIntMask; // INT divisor only: no frac on either chip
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
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        // The later clock groups move between the chips; ctrl/div at +0/+4.
        if (offset == ClkUsbCtrlOffset)
        {
            UsbCtrl = bits;
            return;
        }

        if (offset == ClkUsbCtrlOffset + 4)
        {
            UsbDiv = bits;
            return;
        }

        if (offset == ClkAdcCtrlOffset)
        {
            AdcCtrl = bits;
            return;
        }

        if (offset == ClkAdcCtrlOffset + 4)
        {
            AdcDiv = bits;
            return;
        }

        if (offset == ClkRtcCtrlOffset)
        {
            RtcCtrl = bits;
            return;
        }

        if (offset == ClkRtcCtrlOffset + 4)
        {
            RtcDiv = bits;
            return;
        }

        if (offset == ClkResusCtrlOffset)
        {
            return; /* clock resus not implemented */
        }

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
                Rpchip.UpdateClocks();
                break;
            case CLK_REF_DIV:
                RefDiv = bits;
                Rpchip.UpdateClocks();
                break;
            case CLK_SYS_CTRL:
                SysCtrl = bits;
                Rpchip.UpdateClocks();
                break;
            case CLK_SYS_DIV:
                SysDiv = bits;
                Rpchip.UpdateClocks();
                break;
            case CLK_PERI_CTRL:
                PeriCtrl = bits;
                Rpchip.UpdateClocks();
                break;
            case CLK_PERI_DIV:
                PeriDiv = bits;
                if (ClkPeriHasDiv)
                {
                    Rpchip.UpdateClocks();
                }

                break;
            case CLK_REF_SELECTED:
            case CLK_SYS_SELECTED:
            case CLK_PERI_SELECTED:
            case CLK_GPOUT0_SELECTED:
            case CLK_GPOUT1_SELECTED:
            case CLK_GPOUT2_SELECTED:
            case CLK_GPOUT3_SELECTED:
                return; // read-only status
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
