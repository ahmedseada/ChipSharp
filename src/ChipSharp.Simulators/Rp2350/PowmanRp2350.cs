// Ported to C# from c1570/rp2350js src/peripherals/powman_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the
// milliseconds and nanoseconds doubles, as JavaScript works them out; the set words and registers a ushort[] and a
// uint[], as the typed arrays); transferState (the save state) is not ported. Nothing else.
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

using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// RP2350 POWMAN (Power Management) peripheral.
/// Models the AON millisecond timer and write-password gate.
/// See RP2350 datasheet §6.4
/// </summary>
public sealed class RP2350POWMAN(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint BADPASSWD = 0x00;
    private const uint SET_TIME_63TO48 = 0x60;
    private const uint SET_TIME_47TO32 = 0x64;
    private const uint SET_TIME_31TO16 = 0x68;
    private const uint SET_TIME_15TO0 = 0x6c;
    private const uint READ_TIME_UPPER = 0x70;
    private const uint READ_TIME_LOWER = 0x74;
    private const uint TIMER = 0x88;

    private const int PASSWORD = 0x5afe;

    private const int TIMER_RUN = 1 << 1;
    private const int TIMER_CLEAR = 1 << 2;
    private const int TIMER_USING_LPOSC = 1 << 17;

    private const double TWO32 = 0x100000000;
    private const int REG_WORDS = 0x100 >> 2;

    // Float64: baseMs carries fractional milliseconds (see nowMs()), which a plain
    // `number` would truncate to int32_t in C.
    private double _baseMs;
    private double _runStartNanos;
    private bool _running;
    private bool _badPasswd;
    private readonly ushort[] _setWords = new ushort[4];
    private readonly uint[] _regs = new uint[REG_WORDS];

    private double NowMs()
    {
        if (!_running)
        {
            return _baseMs;
        }

        return _baseMs + (Rpchip.Clock.Nanos - _runStartNanos) / 1e6;
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case BADPASSWD:
                return _badPasswd ? 1u : 0;
            case READ_TIME_LOWER:
                return Js.ToUint32(Math.Floor(NowMs()) % TWO32);
            case READ_TIME_UPPER:
                return Js.ToUint32(Math.Floor(Math.Floor(NowMs()) / TWO32));
            case TIMER:
                return _regs[TIMER >> 2] | (_running ? TIMER_RUN | TIMER_USING_LPOSC : 0u);
        }

        if (offset < 0x100)
        {
            return _regs[offset >> 2];
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (((unchecked((uint)value) >> 16) & 0xffff) != PASSWORD)
        {
            _badPasswd = true;
            return;
        }

        var data = (int)(value & 0xffff);
        switch (offset)
        {
            case BADPASSWD:
                _badPasswd = false;
                return;
            case SET_TIME_15TO0:
                ApplySet(0, data);
                return;
            case SET_TIME_31TO16:
                ApplySet(1, data);
                return;
            case SET_TIME_47TO32:
                ApplySet(2, data);
                return;
            case SET_TIME_63TO48:
                ApplySet(3, data);
                return;
            case TIMER:
                if ((data & TIMER_CLEAR) != 0)
                {
                    _baseMs = 0;
                    Array.Fill(_setWords, (ushort)0);
                    _runStartNanos = Rpchip.Clock.Nanos;
                }

                if ((data & TIMER_RUN) != 0)
                {
                    if (!_running)
                    {
                        _baseMs = NowMs();
                        _runStartNanos = Rpchip.Clock.Nanos;
                        _running = true;
                    }
                }
                else if (_running)
                {
                    _baseMs = NowMs();
                    _running = false;
                }

                _regs[TIMER >> 2] = (uint)(data & ~(TIMER_RUN | TIMER_CLEAR));
                return;
        }

        if (offset < 0x100)
        {
            _regs[offset >> 2] = (uint)data;
        }
    }

    private void ApplySet(int index, int data)
    {
        _setWords[index] = (ushort)(data & 0xffff);
        var lo = (uint)(_setWords[0] | (_setWords[1] << 16));
        var hi = (uint)(_setWords[2] | (_setWords[3] << 16));
        _baseMs = hi * TWO32 + lo;
        if (_running)
        {
            _runStartNanos = Rpchip.Clock.Nanos;
        }
    }
}
