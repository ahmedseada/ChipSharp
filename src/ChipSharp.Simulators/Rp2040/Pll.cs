// Ported to C# from wokwi/rp2040js src/peripherals/pll.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); each
// register is kept as its 32 bits (a uint: every use of the number written is a bitwise operator or a read). Nothing
// else.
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
/// RP2040 PLL peripheral.
///
/// Always reports locked (we have no startup delay to model), and computes its output
/// frequency from the divider registers:
///
///   f_out = (f_ref / REFDIV * FBDIV) / (POSTDIV1 * POSTDIV2)
///
/// The frequency is what makes `RP2040.clkSys` follow `set_sys_clock_khz()` and friends.
/// </summary>
public sealed class RPPLL : BasePeripheral
{
    // PLL register offsets
    private const uint PLL_CS = 0x00; // Control and Status
    private const uint PLL_PWR = 0x04; // Power control
    private const uint PLL_FBDIV_INT = 0x08; // Feedback divisor
    private const uint PLL_PRIM = 0x0c; // Primary post dividers

    // PLL_CS bits
    private const uint PLL_CS_LOCK = 1u << 31;
    private const uint PLL_CS_BYPASS = 1 << 8;
    private const uint PLL_CS_REFDIV_MASK = 0x3f;

    // PLL_FBDIV_INT bits
    private const uint PLL_FBDIV_INT_MASK = 0xfff;

    // PLL_PRIM bits
    private const int PLL_PRIM_POSTDIV1_SHIFT = 16;
    private const int PLL_PRIM_POSTDIV2_SHIFT = 12;
    private const uint PLL_PRIM_POSTDIV_MASK = 0x7;

    private uint _cs = 0x1; // REFDIV = 1
    private uint _pwr = 0x2d; // VCO and post dividers powered down
    private uint _fbdivInt;
    private uint _prim = 0x77000; // POSTDIV1 = 7, POSTDIV2 = 7

    public RPPLL(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public uint Refdiv => _cs & PLL_CS_REFDIV_MASK;

    public uint Fbdiv => _fbdivInt & PLL_FBDIV_INT_MASK;

    public uint Postdiv1 => (_prim >> PLL_PRIM_POSTDIV1_SHIFT) & PLL_PRIM_POSTDIV_MASK;

    public uint Postdiv2 => (_prim >> PLL_PRIM_POSTDIV2_SHIFT) & PLL_PRIM_POSTDIV_MASK;

    /// <summary>PLL output frequency, in Hz, derived from the current register values.</summary>
    public double Frequency
    {
        get
        {
            var refdiv = Refdiv;
            var refFreq = Rp2040.XoscFreq / (refdiv != 0 ? refdiv : 1);
            if ((_cs & PLL_CS_BYPASS) != 0)
            {
                return refFreq;
            }

            var postdiv1 = Postdiv1;
            var postdiv2 = Postdiv2;
            var postdiv = (double)(postdiv1 != 0 ? postdiv1 : 1) * (postdiv2 != 0 ? postdiv2 : 1);
            return (refFreq * Fbdiv) / postdiv;
        }
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case PLL_CS:
                return _cs | PLL_CS_LOCK;
            case PLL_PWR:
                return _pwr;
            case PLL_FBDIV_INT:
                return _fbdivInt;
            case PLL_PRIM:
                return _prim;
            default:
                return base.ReadUint32(offset);
        }
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case PLL_CS:
                _cs = bits;
                break;
            case PLL_PWR:
                _pwr = bits;
                break;
            case PLL_FBDIV_INT:
                _fbdivInt = bits;
                break;
            case PLL_PRIM:
                _prim = bits;
                break;
            default:
                base.WriteUint32(offset, value);
                return;
        }

        Rp2040.UpdateClocks();
    }
}
