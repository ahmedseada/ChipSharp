// Ported to C# from c1570/rp2350js src/peripherals/psm_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values);
// transferState (the save state) is not ported. Nothing else.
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
/// RP2350 PSM (Power State Machine) peripheral.
/// Reference: RP2350 datasheet §7.4, base 0x40018000.
/// </summary>
public sealed class RP2350PSM(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint FRCE_ON = 0x00;
    private const uint FRCE_OFF = 0x04;
    private const uint WDSEL = 0x08;
    private const uint DONE = 0x0c;

    private const int PSM_BITS_MASK = 0x0001ffff;

    private int _frceOn;
    private int _frceOff;
    private int _wdsel;

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case FRCE_ON:
                return (uint)_frceOn;
            case FRCE_OFF:
                return (uint)_frceOff;
            case WDSEL:
                return (uint)_wdsel;
            case DONE:
                return (uint)((PSM_BITS_MASK & ~_frceOff) | (_frceOn & _frceOff));
        }

        return 0;
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case FRCE_ON:
                _frceOn = (int)(value & PSM_BITS_MASK);
                break;
            case FRCE_OFF:
                _frceOff = (int)(value & PSM_BITS_MASK);
                break;
            case WDSEL:
                _wdsel = (int)(value & PSM_BITS_MASK);
                break;
        }
    }
}
