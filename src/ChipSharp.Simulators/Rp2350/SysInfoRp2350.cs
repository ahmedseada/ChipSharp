// Ported to C# from c1570/rp2350js src/peripherals/sysinfo_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values).
// Nothing else.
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

/// <summary>rp2350js's SYSINFO: the chip's ID, package, platform and git reference, as the silicon reads them.</summary>
public sealed class RP2350SysInfo(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint CHIP_ID = 0;
    private const uint PACKAGE_SEL = 0x4;
    private const uint PLATFORM = 0x8;
    private const uint GITREF_RP2350 = 0x14;

    public override uint ReadUint32(uint offset)
    {
        // All the values here were verified against the silicon
        switch (offset)
        {
            case CHIP_ID:
                return 0x20004927;

            case PACKAGE_SEL:
                return 0x00000000; // QFN80

            case PLATFORM:
                return 0x00000000;

            case GITREF_RP2350:
                return 0x5a09d5a2;
        }

        return base.ReadUint32(offset);
    }
}
