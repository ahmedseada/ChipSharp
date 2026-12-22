// Ported to C# from c1570/rp2350js src/peripherals/sha256_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values;
// the Uint32Arrays are uint[]s, whose additions wrap as the >>> 0 after JavaScript's exact sums does); the tables are
// read-only spans; transferState (the save state) is not ported. Nothing else.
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
/// RP2350 SHA-256 hardware accelerator.
/// Reference: RP2350 datasheet §12.13.
/// CSR.START resets state; 16 WDATA writes compress one block;
/// SUM0-7 hold the 256-bit digest. BSWAP (CSR bit 12, default 1)
/// byte-swaps each WDATA word before it enters the message schedule.
/// </summary>
public sealed class RP2350SHA256(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint CSR_OFFSET = 0x00;
    private const uint WDATA_OFFSET = 0x04;
    private const uint SUM0_OFFSET = 0x08;
    private const uint SUM7_OFFSET = 0x24;

    private const uint CSR_START_BIT = 1 << 0;
    private const uint CSR_WDATA_READY_BIT = 1 << 1;
    private const uint CSR_SUM_VALID_BIT = 1 << 2;
    private const uint CSR_BSWAP_BIT = 1 << 12;

    // SHA-256 initial hash values (FIPS-180-4 §5.3.3).
    private static ReadOnlySpan<uint> SHA256_IV =>
    [
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
    ];

    // SHA-256 round constants.
    private static ReadOnlySpan<uint> K =>
    [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    ];

    private uint[] _state = SHA256_IV.ToArray();
    private int _wordCount;
    private uint[] _block = new uint[16];
    private bool _sumValid = true; // CSR reset has SUM_VLD=1
    private bool _bswap = true; // CSR reset has BSWAP=1

    private static uint Rotr(uint x, int n) => (x >> n) | (x << (32 - n));

    private static uint Byteswap(uint w) =>
        ((w >> 24) & 0xff) | ((w >> 8) & 0xff00) | ((w << 8) & 0xff0000) | ((w << 24) & 0xff000000);

    /// <summary>Compress one 64-byte block (FIPS-180-4 §6.2.2).</summary>
    private static void Sha256Compress(uint[] state, uint[] block)
    {
        var w = new uint[64];
        for (var i = 0; i < 16; i++)
        {
            w[i] = block[i];
        }

        for (var i = 16; i < 64; i++)
        {
            var s0 = Rotr(w[i - 15], 7) ^ Rotr(w[i - 15], 18) ^ (w[i - 15] >> 3);
            var s1 = Rotr(w[i - 2], 17) ^ Rotr(w[i - 2], 19) ^ (w[i - 2] >> 10);
            w[i] = unchecked(w[i - 16] + s0 + w[i - 7] + s1);
        }

        var a = state[0];
        var b = state[1];
        var c = state[2];
        var d = state[3];
        var e = state[4];
        var f = state[5];
        var g = state[6];
        var h = state[7];

        for (var i = 0; i < 64; i++)
        {
            var S1 = Rotr(e, 6) ^ Rotr(e, 11) ^ Rotr(e, 25);
            var ch = (e & f) ^ (~e & g);
            var temp1 = unchecked(h + S1 + ch + K[i] + w[i]);
            var S0 = Rotr(a, 2) ^ Rotr(a, 13) ^ Rotr(a, 22);
            var maj = (a & b) ^ (a & c) ^ (b & c);
            var temp2 = unchecked(S0 + maj);
            h = g;
            g = f;
            f = e;
            e = unchecked(d + temp1);
            d = c;
            c = b;
            b = a;
            a = unchecked(temp1 + temp2);
        }

        unchecked
        {
            state[0] += a;
            state[1] += b;
            state[2] += c;
            state[3] += d;
            state[4] += e;
            state[5] += f;
            state[6] += g;
            state[7] += h;
        }
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset == CSR_OFFSET)
        {
            var csr = CSR_WDATA_READY_BIT | (0b10 << 8); // DMA_SIZE reset default
            if (_sumValid)
            {
                csr |= CSR_SUM_VALID_BIT;
            }

            if (_bswap)
            {
                csr |= CSR_BSWAP_BIT;
            }

            return csr;
        }

        if (offset >= SUM0_OFFSET && offset <= SUM7_OFFSET && (offset & 3) == 0)
        {
            return _state[(offset - SUM0_OFFSET) >> 2];
        }

        return 0;
    }

    public override void WriteUint32(uint offset, long value)
    {
        var v = unchecked((uint)value);
        if (offset == CSR_OFFSET)
        {
            _bswap = (v & CSR_BSWAP_BIT) != 0;
            if ((v & CSR_START_BIT) != 0)
            {
                _state = SHA256_IV.ToArray();
                _wordCount = 0;
                _block = new uint[16];
                _sumValid = false;
            }
        }
        else if (offset == WDATA_OFFSET)
        {
            if (_wordCount >= 16)
            {
                return;
            }

            _block[_wordCount] = _bswap ? Byteswap(v) : v;
            _wordCount++;
            if (_wordCount == 16)
            {
                Sha256Compress(_state, _block);
                _wordCount = 0;
                _sumValid = true;
            }
        }
    }
}
