// Ported to C# from wokwi/rp2040js src/peripherals/busctrl.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// counters and event selects are uint[4] (JavaScript arrays of numbers that only ever hold 0 and 0 to 0x1f). Nothing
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
/// rp2040js's BUSCTRL (the bus fabric's control): the bus priority acknowledged at once, four performance counters that
/// stay at 0 and their event selects.
/// </summary>
public sealed class RPBUSCTRL : BasePeripheral
{
    /// <summary>Bus priority acknowledge</summary>
    private const uint BUS_PRIORITY_ACK = 0x004;

    /// <summary>Bus fabric performance counter 0</summary>
    private const uint PERFCTR0 = 0x008;
    /// <summary>Bus fabric performance event select for PERFCTR0</summary>
    private const uint PERFSEL0 = 0x00c;

    /// <summary>Bus fabric performance counter 1</summary>
    private const uint PERFCTR1 = 0x010;
    /// <summary>Bus fabric performance event select for PERFCTR1</summary>
    private const uint PERFSEL1 = 0x014;

    /// <summary>Bus fabric performance counter 2</summary>
    private const uint PERFCTR2 = 0x018;
    /// <summary>Bus fabric performance event select for PERFCTR2</summary>
    private const uint PERFSEL2 = 0x01c;

    /// <summary>Bus fabric performance counter 3</summary>
    private const uint PERFCTR3 = 0x020;
    /// <summary>Bus fabric performance event select for PERFCTR3</summary>
    private const uint PERFSEL3 = 0x024;

    public RPBUSCTRL(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public uint VoltageSelect { get; set; }

    // kept from rp2040js: the performance counters never count (the silicon counts the events PERFSELn selects)
    public uint[] PerfCtr { get; } = [0, 0, 0, 0];

    public uint[] PerfSel { get; } = [0x1f, 0x1f, 0x1f, 0x1f];

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case BUS_PRIORITY_ACK:
                return 1;
            case PERFCTR0:
                return PerfCtr[0];
            case PERFSEL0:
                return PerfSel[0];
            case PERFCTR1:
                return PerfCtr[1];
            case PERFSEL1:
                return PerfSel[1];
            case PERFCTR2:
                return PerfCtr[2];
            case PERFSEL2:
                return PerfSel[2];
            case PERFCTR3:
                return PerfCtr[3];
            case PERFSEL3:
                return PerfSel[3];
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case PERFCTR0:
                PerfCtr[0] = 0;
                break;
            case PERFSEL0:
                PerfSel[0] = bits & 0x1f;
                break;
            case PERFCTR1:
                PerfCtr[1] = 0;
                break;
            case PERFSEL1:
                PerfSel[1] = bits & 0x1f;
                break;
            case PERFCTR2:
                PerfCtr[2] = 0;
                break;
            case PERFSEL2:
                PerfSel[2] = bits & 0x1f;
                break;
            case PERFCTR3:
                PerfCtr[3] = 0;
                break;
            case PERFSEL3:
                PerfSel[3] = bits & 0x1f;
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
