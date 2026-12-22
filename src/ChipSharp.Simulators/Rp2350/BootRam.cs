// Ported to C# from c1570/rp2350js src/peripherals/bootram.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// RAM's words and the write-once registers are kept as their 32 bits (JavaScript keeps the number written, an int32 or
// a uint32, but every use of it is a read or a bitwise operator, which give the same bits); write_once and spinLock
// are the properties WriteOnce and SpinLock; transferState (the save state) is not ported. Nothing else.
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
/// rp2350js's BOOTRAM: 2 KB of RAM a byte or a halfword at a time (byte-addressable), the two write-once registers and
/// the eight boot locks (a read claims a lock, a write frees it).
/// </summary>
public sealed class RPBootRAM(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint BOOTLOCK_ST = 0x808;
    private const uint BOOTLOCK0 = 0x80c;
    private const uint BOOTLOCK7 = 0x828;

    private const uint WRITE_ONCE0 = 0x800;
    private const uint WRITE_ONCE1 = 0x804;

    // Everything below the register block falls through to the RAM array. The SDK's
    // bootram variables live above 0x400: a JS array grows to hold them, but the C build's
    // fixed array does not, and those accesses overran it.
    private const uint BOOTRAM_BYTES = 0x800;
    private const uint BOOTRAM_WORDS = BOOTRAM_BYTES >> 2;

    private readonly uint[] _bootram = new uint[BOOTRAM_WORDS];

    public uint[] WriteOnce { get; } = [0, 0];

    public int SpinLock { get; set; }

    public override bool ByteAddressable() => true;

    public override uint ReadUint32(uint offset)
    {
        if (offset >= BOOTLOCK0 && offset <= BOOTLOCK7)
        {
            var bitIndexMask = 1 << (int)((offset - BOOTLOCK0) / 4);
            if ((SpinLock & bitIndexMask) != 0)
            {
                return 0;
            }
            else
            {
                SpinLock |= bitIndexMask;
                return (uint)bitIndexMask;
            }
        }

        if (offset == BOOTLOCK_ST)
        {
            return (uint)SpinLock;
        }

        if (offset >= WRITE_ONCE0 && offset <= WRITE_ONCE1)
        {
            return WriteOnce[(offset - WRITE_ONCE0) >> 2];
        }

        var index = offset >> 2;
        return index < BOOTRAM_WORDS ? _bootram[index] : 0;
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset >= BOOTLOCK0 && offset <= BOOTLOCK7)
        {
            var bitIndexMask = ~(1 << (int)((offset - BOOTLOCK0) / 4));
            SpinLock &= bitIndexMask;
            return;
        }

        if (offset >= WRITE_ONCE0 && offset <= WRITE_ONCE1)
        {
            WriteOnce[(offset - WRITE_ONCE0) >> 2] |= unchecked((uint)value);
            return;
        }

        if (offset < BOOTRAM_BYTES)
        {
            _bootram[offset >> 2] = unchecked((uint)value);
        }
    }
}
