// Ported to C# from wokwi/rp2040js src/peripherals/xosc.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values);
// CTRL and DORMANT are kept as the 32 bits written (a uint: they are only read back), DORMANT's two words compared with
// the number written (a long), as JavaScript's === compares them; void freqRange is _ = freqRange. Nothing else.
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
/// rp2040js's crystal oscillator (XOSC): enabled and stable at once when CTRL's ENABLE says so, dormant on "coma" until
/// "wake"; STARTUP and COUNT are kept, not counted down.
/// </summary>
public sealed class RPXOSC : BasePeripheral
{
    // XOSC register offsets
    private const uint XOSC_CTRL = 0x00;
    private const uint XOSC_STATUS = 0x04;
    private const uint XOSC_DORMANT = 0x08;
    private const uint XOSC_STARTUP = 0x0c;
    private const uint XOSC_COUNT = 0x1c;

    // CTRL register bits
    private const int CTRL_ENABLE_LSB = 12;
    private const uint CTRL_ENABLE_BITS = 0x00fff000;
    private const uint CTRL_FREQ_RANGE_BITS = 0x00000fff;

    // CTRL ENABLE values
    private const uint CTRL_ENABLE_DISABLE = 0xd1e;
    private const uint CTRL_ENABLE_ENABLE = 0xfab;

    // STATUS register bits
    private const uint STATUS_STABLE = 0x80000000; // bit 31
    private const uint STATUS_BADWRITE = 0x01000000; // bit 24
    private const uint STATUS_ENABLED = 0x00001000; // bit 12
    private const uint STATUS_FREQ_RANGE_BITS = 0x00000003;

    // DORMANT register values
    private const long DORMANT_VALUE = 0x636f6d61; // "coma" in ASCII
    private const long WAKE_VALUE = 0x77616b65; // "wake" in ASCII

    // STARTUP register bits
    private const uint STARTUP_X4 = 0x00100000; // bit 20
    private const uint STARTUP_DELAY_BITS = 0x00003fff;

    private uint _ctrl;
    private uint _status;
    private uint _dormant;
    private uint _startup;
    private uint _count;
    private bool _enabled;
    private bool _stable;
    private bool _isDormant;

    public RPXOSC(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case XOSC_CTRL:
                return _ctrl;

            case XOSC_STATUS:
            {
                var status = _status;
                if (_stable)
                {
                    status |= STATUS_STABLE;
                }

                if (_enabled)
                {
                    status |= STATUS_ENABLED;
                }

                return status;
            }

            case XOSC_DORMANT:
                return _dormant;

            case XOSC_STARTUP:
                return _startup;

            case XOSC_COUNT:
                return _count;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case XOSC_CTRL:
            {
                _ctrl = bits;
                var enableValue = (bits & CTRL_ENABLE_BITS) >> CTRL_ENABLE_LSB;
                var freqRange = bits & CTRL_FREQ_RANGE_BITS;
                _ = freqRange; // Currently unused, but could be logged or validated

                if (enableValue == CTRL_ENABLE_ENABLE)
                {
                    if (!_isDormant)
                    {
                        _enabled = true;
                        // For simplicity, become stable immediately
                        // In real hardware, this would take time based on STARTUP register
                        // (kept from rp2040js: stable at once; the silicon after STARTUP's delay, datasheet 2.16.3)
                        _stable = true;
                    }
                }
                else if (enableValue == CTRL_ENABLE_DISABLE)
                {
                    _enabled = false;
                    _stable = false;
                }
                else if (enableValue != 0)
                {
                    // Invalid write to ENABLE field
                    _status |= STATUS_BADWRITE;
                    Warn($"Invalid ENABLE value written: 0x{Hex(enableValue)}");
                }

                break;
            }

            case XOSC_STATUS:
                // Clear BADWRITE bit if written as 1 (write-1-to-clear)
                if ((bits & STATUS_BADWRITE) != 0)
                {
                    _status &= ~STATUS_BADWRITE;
                }

                break;

            case XOSC_DORMANT:
                if (value == DORMANT_VALUE)
                {
                    _isDormant = true;
                    _stable = false;
                }
                else if (value == WAKE_VALUE)
                {
                    _isDormant = false;
                    if (_enabled)
                    {
                        _stable = true;
                    }
                }

                _dormant = bits;
                break;

            case XOSC_STARTUP:
                _startup = bits & (STARTUP_X4 | STARTUP_DELAY_BITS);
                break;

            case XOSC_COUNT:
                // Writing to COUNT starts the countdown
                _count = bits & 0xff;
                // For simplicity, we don't actually implement the countdown
                // In real hardware, this would decrement at the XOSC frequency
                // (kept from rp2040js: COUNT reads back as written; the silicon counts it down to 0)
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
