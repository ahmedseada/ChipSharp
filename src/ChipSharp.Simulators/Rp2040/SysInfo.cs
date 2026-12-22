// Ported to C# from wokwi/rp2040js src/peripherals/sysinfo.ts at v1.4.1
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

/// <summary>rp2040js's SYSINFO: the chip's id, its platform (ASIC) and the RP2040's git reference.</summary>
public sealed class RP2040SysInfo(RP2040 rp2040, string name) : BasePeripheral(rp2040, name)
{
    private const uint CHIP_ID = 0;
    private const uint PLATFORM = 0x4;
    private const uint GITREF_RP2040 = 0x40;

    public override uint ReadUint32(uint offset)
    {
        // All the values here were verified against the silicon
        switch (offset)
        {
            case CHIP_ID:
                return 0x10002927;

            case PLATFORM:
                return 0x00000002;

            case GITREF_RP2040:
                return 0xe0c912e8;
        }

        return base.ReadUint32(offset);
    }
}
