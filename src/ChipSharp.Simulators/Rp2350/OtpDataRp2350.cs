// Ported to C# from c1570/rp2350js src/peripherals/otp_data_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values;
// the fuse array a ushort[], the registers a uint[], as the Uint16Array and Uint32Array); transferState (the save
// state) and the RP2350OTPDataLegacy alias (an export name nothing uses) are not ported. Nothing else.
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
/// RP2350 OTP control/interface registers at OTP_BASE (0x40120000).
/// Modelled as store-and-readback. The fuse array (shared with the
/// OTP_DATA read window) is a separate Uint16Array seeded blank.
/// RP2350 datasheet §4.5
/// </summary>
public sealed class RP2350OTP : BasePeripheral<IRPChip>
{
    private const int OTP_ROWS = 4096;

    private readonly uint[] _regs = new uint[0x200 >> 2];

    // Explicit pass-through constructor: cts2c only synthesizes a `_new()` for a class
    // with its own declared constructor — a subclass relying on the parent's implicit
    // constructor would get no allocator at all.
    public RP2350OTP(IRPChip rpchip, string name)
        : base(rpchip, name)
    {
    }

    public ushort[] Fuse { get; } = new ushort[OTP_ROWS];

    public override uint ReadUint32(uint offset)
    {
        if (offset < _regs.Length * 4)
        {
            return _regs[offset >> 2];
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset < _regs.Length * 4)
        {
            _regs[offset >> 2] = unchecked((uint)value);
            return;
        }

        base.WriteUint32(offset, value);
    }
}

/// <summary>
/// RP2350 OTP_DATA read window (0x40130000+). Read-only: row N is at
/// byte offset N*4 and returns the 16-bit fuse value from the shared
/// fuse array. Writes are ignored.
/// </summary>
public sealed class RP2350OTPData(IRPChip rpchip, string name, RP2350OTP otp) : BasePeripheral<IRPChip>(rpchip, name)
{
    public override uint ReadUint32(uint offset)
    {
        var row = offset >> 2;
        if (row < otp.Fuse.Length)
        {
            return otp.Fuse[row];
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        // The guarded data window is read-only.
    }
}
