// Ported to C# from c1570/rp2350js src/peripherals/io_qspi_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the
// registers a uint[], as the Uint32Array); transferState (the save state) is not ported. Nothing else.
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
/// IO_QSPI pin block (QSPI flash pads + USB PHY debug pads).
///
/// Only the pin STATUS/CTRL registers (0x00-0x3C) are modelled, as stored
/// values with hardware reset defaults (STATUS=0, CTRL=0x1F/FUNCSEL=NULL).
/// This is load-bearing for the bootrom's flash routines: they gate
/// erase/program on the SD1 input-override field and bitbang chip-select
/// through these registers, so the previous all-ones reads made every
/// flash_range_erase/program a silent no-op.
/// </summary>
public sealed class RPIOQSPI : BasePeripheral<IRPChip>
{
    private const uint PIN_REGS_BYTES = 0x40;

    private readonly uint[] _regs = new uint[PIN_REGS_BYTES >> 2];

    public RPIOQSPI(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
        for (var i = 0; i < _regs.Length; i += 2)
        {
            _regs[i] = 0x0; // STATUS
            _regs[i + 1] = 0x1f; // CTRL (FUNCSEL=NULL, no overrides)
        }
    }

    /// <summary>Raw stored register value (no side effects), for QMI chip-select tracking.</summary>
    public uint ReadReg(uint offset) => offset < PIN_REGS_BYTES ? _regs[offset >> 2] : 0;

    public override uint ReadUint32(uint offset)
    {
        if (offset < PIN_REGS_BYTES)
        {
            return _regs[offset >> 2];
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset < PIN_REGS_BYTES)
        {
            _regs[offset >> 2] = unchecked((uint)value);
            return;
        }

        base.WriteUint32(offset, value);
    }
}
