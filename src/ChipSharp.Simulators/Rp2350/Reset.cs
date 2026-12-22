// Ported to C# from c1570/rp2350js src/peripherals/reset.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the
// registers kept as their 32 bits, every use of them a bitwise operator or a read); the private field reset is the
// property Reset, readable from outside, as rp2040-sim's device-mode.mjs reads resets.reset (two-chips.mjs, for an
// RP2350 too: a hook); transferState (the save state) is not ported. Nothing else.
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
/// rp2350js's RESETS: RESET and WDSEL keep what is written; RESET_DONE always says every block is out of reset.
/// </summary>
public sealed class RPReset : BasePeripheral<IRPChip>
{
    private const uint RESET = 0x0; //Reset control.
    private const uint WDSEL = 0x4; //Watchdog select.
    private const uint RESET_DONE = 0x8; //Reset Done

    private uint _wdsel;
    private readonly uint _resetDone = 0x1ffffff;
    private readonly uint _resetMask = 0x1ffffff;

    public RPReset(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
        if (rpchip is RP2350)
        {
            _resetDone = _resetMask = 0x1fffffff;
        }
    }

    /// <summary>The RESET register: rp2350js's private reset, readable here for rp2040-sim's device-mode.mjs.</summary>
    public uint Reset { get; private set; }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case RESET:
                return Reset;
            case WDSEL:
                return _wdsel;
            case RESET_DONE:
                // kept from rp2350js: every block reads as out of reset, whatever RESET holds
                return _resetDone;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case RESET:
                Reset = unchecked((uint)value) & _resetMask;
                break;
            case WDSEL:
                _wdsel = unchecked((uint)value) & _resetMask;
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
