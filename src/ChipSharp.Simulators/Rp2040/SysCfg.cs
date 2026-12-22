// Ported to C# from wokwi/rp2040js src/peripherals/syscfg.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// core's interruptNMIMask is a uint (the CortexM0Core port's), given the 32 bits written. Nothing else.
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

/// <summary>rp2040js's SYSCFG: core 0's NMI mask (the core's interruptNMIMask); the other registers are not modelled.</summary>
public sealed class RP2040SysCfg(RP2040 rp2040, string name) : BasePeripheral(rp2040, name)
{
    private const uint PROC0_NMI_MASK = 0;
    private const uint PROC1_NMI_MASK = 4;

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case PROC0_NMI_MASK:
                return Rp2040.Core.InterruptNMIMask;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case PROC0_NMI_MASK:
                Rp2040.Core.InterruptNMIMask = unchecked((uint)value);
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
