// Ported to C# from c1570/rp2350js src/peripherals/trng_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values;
// the generator's state a uint, whose shifts and exclusive ors give the 32 bits JavaScript's do); transferState (the
// save state) is not ported. Nothing else.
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
/// RP2350 TRNG (True Random Number Generator) peripheral.
/// Models the Synopsys TRNG with a deterministic xorshift32 PRNG.
/// Enabling the source (RND_SOURCE_ENABLE) fills the 192-bit EHR and
/// raises EHR_VALID; reading EHR_DATA5 consumes the result and, while
/// enabled, collects the next one. TRNG_SW_RESET is a write-only strobe
/// that reads as 0.
/// See RP2350 datasheet §12.12
/// </summary>
public sealed class RP2350TRNG(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint RNG_ISR_OFFSET = 0x104;
    private const uint RNG_ICR_OFFSET = 0x108;
    private const uint TRNG_CONFIG_OFFSET = 0x10c;
    private const uint TRNG_VALID_OFFSET = 0x110;
    private const uint EHR_DATA0_OFFSET = 0x114;
    private const uint EHR_DATA5_OFFSET = 0x128;
    private const uint RND_SOURCE_ENABLE_OFFSET = 0x12c;
    private const uint TRNG_SW_RESET_OFFSET = 0x140;

    private const uint SEED = 0x2350c0de;

    // A fixed register file, rather than the sparse object this used to be: that was
    // keyed by byte offset, which indexed far past its allocation in the C build.
    private const uint REG_BYTES = 0x200;

    private uint _state = SEED;
    private readonly uint[] _ehr = new uint[6];
    private bool _valid;
    private bool _enabled;
    private readonly uint[] _regs = new uint[REG_BYTES >> 2];

    // kept from rp2350js: the same numbers every run (xorshift32 from a fixed seed); the silicon's are random
    private uint NextWord()
    {
        var x = _state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _state = x;
        return _state;
    }

    private void Collect()
    {
        for (var i = 0; i < 6; i++)
        {
            _ehr[i] = NextWord();
        }

        _valid = true;
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case RNG_ISR_OFFSET:
            case TRNG_VALID_OFFSET:
                return _valid ? 1u : 0;
            case RND_SOURCE_ENABLE_OFFSET:
                return _enabled ? 1u : 0;
            default:
                break;
        }

        if (offset >= EHR_DATA0_OFFSET && offset <= EHR_DATA5_OFFSET)
        {
            var value = _ehr[(offset - EHR_DATA0_OFFSET) >> 2];
            if (offset == EHR_DATA5_OFFSET)
            {
                _valid = false;
                if (_enabled)
                {
                    Collect();
                }
            }

            return value;
        }

        if (offset == TRNG_SW_RESET_OFFSET)
        {
            // Write-only strobe: reads as 0.
            return 0;
        }

        if (offset < REG_BYTES)
        {
            return _regs[offset >> 2];
        }

        return 0;
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case RND_SOURCE_ENABLE_OFFSET:
                _enabled = (value & 1) != 0;
                if (_enabled && !_valid)
                {
                    Collect();
                }

                return;
            case TRNG_SW_RESET_OFFSET:
                if ((value & 1) != 0)
                {
                    _state = SEED;
                    Array.Fill(_ehr, 0u);
                    _valid = false;
                    _enabled = false;
                }

                return;
            case RNG_ICR_OFFSET:
                return; // interrupt clear — no-op
            default:
                break;
        }

        if (offset < REG_BYTES)
        {
            _regs[offset >> 2] = unchecked((uint)value);
        }
    }
}
