// Ported to C# from wokwi/rp2040js src/peripherals/reset.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// private field reset is the property Reset, readable from outside, as rp2040-sim's device-mode.mjs reads resets.reset
// (a hook). Nothing else.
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
/// rp2040js's RESETS (datasheet 2.14.3): RESET and WDSEL keep what is written; RESET_DONE always says every block is
/// out of reset.
/// </summary>
public sealed class RPReset(RP2040 rp2040, string name) : BasePeripheral(rp2040, name)
{
    private const uint RESET = 0x0; //Reset control.
    private const uint WDSEL = 0x4; //Watchdog select.
    private const uint RESET_DONE = 0x8; //Reset Done

    private readonly uint _resetDone = 0x1ffffff;
    private uint _wdsel;

    /// <summary>The RESET register: rp2040js's private reset, readable here for rp2040-sim's device-mode.mjs.</summary>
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
                return _resetDone;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case RESET:
                Reset = unchecked((uint)(value & 0x1ffffff));
                break;
            case WDSEL:
                _wdsel = unchecked((uint)(value & 0x1ffffff));
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
