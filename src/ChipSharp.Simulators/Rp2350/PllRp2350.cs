// Ported to C# from c1570/rp2350js src/peripherals/pll_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values;
// reg keeps each number written as a long, as JavaScript's array keeps it, since FBDIV's goes into the frequency as a
// number; the frequency a double); the info line prints the numbers as JavaScript's String does; transferState (the save
// state) is not ported. Nothing else.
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

using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's PLL: CS, FBDIV_INT and PRIM keep what is written (indexed by their byte offsets), and give the output
/// frequency from the crystal's; CS always reads locked.
/// </summary>
public sealed class RP2350PLL(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    // PLL_CS bits
    private const int PLL_CS_BYPASS = 1 << 8;
    private const int PLL_CS_REFDIV_MASK = 0x1f; // 5 bits on the RP2350 (6 on the RP2040, see pll.ts)

    public long[] Reg { get; } = [1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, (1 << 12) + (1 << 16), 0];

    // Recomputed from reg[] by every write below: derived, so not saved.
    public double Foutpostdiv { get; set; } = 1;

    private long Fbdiv => Reg[0x8];

    private int Postdiv1 => (unchecked((int)Reg[0xc]) >> 16) & 7;

    private int Postdiv2 => (unchecked((int)Reg[0xc]) >> 12) & 7;

    /// <summary>
    /// PLL output frequency, in Hz, derived from the current register values:
    /// f_out = (f_ref / REFDIV * FBDIV) / (POSTDIV1 * POSTDIV2), bypassed to the raw
    /// reference frequency while PLL_CS.BYPASS is set. This is what makes `RP2350.clkSys`
    /// follow `set_sys_clock_khz()` and friends.
    /// </summary>
    public double Frequency
    {
        get
        {
            var refdiv = unchecked((int)Reg[0x0]) & PLL_CS_REFDIV_MASK;
            var refFreq = Rpchip.XoscFreq / (refdiv != 0 ? refdiv : 1);
            if ((unchecked((int)Reg[0x0]) & PLL_CS_BYPASS) != 0)
            {
                return refFreq;
            }

            var postdiv1 = Postdiv1;
            var postdiv2 = Postdiv2;
            return (refFreq * Fbdiv) / ((postdiv1 != 0 ? postdiv1 : 1) * (postdiv2 != 0 ? postdiv2 : 1));
        }
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset == 0x0)
        {
            // kept from rp2350js: LOCK is set at once; the silicon's PLL locks some time after it is powered up
            return unchecked((uint)((int)Reg[0] | (1 << 31))); // PLL is always locked
        }

        if (offset <= 0xc)
        {
            return unchecked((uint)Reg[offset]);
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var handled = false;
        switch (offset)
        {
            case 0x00:
            case 0x08:
            case 0x0c:
                Reg[offset] = value;
                handled = true;
                break;
        }

        Foutpostdiv = Frequency;
        if (handled)
        {
            Rpchip.UpdateClocks();
            Rpchip.Logger.Info(Name, $"PLL write {JsText.Number(value)} to 0x{Hex(offset)}, foutpostdiv = {JsText.Number(Foutpostdiv)}");
            return;
        }

        base.WriteUint32(offset, value);
    }
}
