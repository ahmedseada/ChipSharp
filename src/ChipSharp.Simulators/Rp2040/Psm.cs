// Ported to C# from wokwi/rp2040js src/peripherals/psm.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values).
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
/// rp2040js's PSM (datasheet 2.13.5): FRCE_ON, FRCE_OFF and WDSEL keep what is written; DONE says every domain is
/// powered up unless forced off.
/// </summary>
public sealed class RPPSM(RP2040 rp2040, string name) : BasePeripheral(rp2040, name)
{
    private const uint FRCE_ON = 0x00;
    private const uint FRCE_OFF = 0x04;
    private const uint WDSEL = 0x08;
    private const uint DONE = 0x0c;

    private const uint PSM_BITS_MASK = 0x0001ffff;

    private uint _frceOn;
    private uint _frceOff;
    private uint _wdsel;

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case FRCE_ON:
                return _frceOn;
            case FRCE_OFF:
                return _frceOff;
            case WDSEL:
                return _wdsel;
            case DONE:
                // Domains are ready unless forced off (FRCE_ON overrides FRCE_OFF)
                return (PSM_BITS_MASK & ~_frceOff) | (_frceOn & _frceOff);
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case FRCE_ON:
                _frceOn = unchecked((uint)(value & PSM_BITS_MASK));
                break;
            case FRCE_OFF:
                _frceOff = unchecked((uint)(value & PSM_BITS_MASK));
                break;
            case WDSEL:
                _wdsel = unchecked((uint)(value & PSM_BITS_MASK));
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
