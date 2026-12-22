// Ported to C# from c1570/rp2350js src/sio-core.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: C# names and types (offsets uints; a written value a long, the JavaScript
// number as the chip gives it: the core's uint32, or the int32 a byte or halfword write makes; a read gives the uint32
// the core's register keeps of the number, its ToUint32); the divider's dividend and divisor longs (the numbers as
// written) and its quotient and remainder doubles, JavaScript's / and % (a signed quotient is not truncated until it is
// read); the interpolators are rp2040js's, ported as Rp2040.Interpolator (rp2350js's interpolator.ts differs only in
// reusing its two InterpolatorConfig objects and in its save-state code), given the uint32 of a written value; the
// FIFOs are Rp2040.FIFO (rp2350js's utils/fifo.ts differs only in keeping its capacity apart and in its save-state
// code), pushed the uint32 its Uint32Array stores; the chip is an IRPChip (not generic); console.warn writes to the
// chip's ConsoleWarn. No save-state code (transferState). Nothing else.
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

using System.Globalization;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's RPSIOCore: one core's view of the SIO's per-core parts, the hardware divider, the two interpolators and
/// its ends of the inter-core FIFOs (FIFO_ST, FIFO_WR, FIFO_RD).
/// </summary>
public sealed class RPSIOCore
{
    //HARDWARE DIVIDER
    private const uint DIV_UDIVIDEND = 0x060; //  Divider unsigned dividend
    private const uint DIV_UDIVISOR = 0x064; //  Divider unsigned divisor
    private const uint DIV_SDIVIDEND = 0x068; //  Divider signed dividend
    private const uint DIV_SDIVISOR = 0x06c; //  Divider signed divisor
    private const uint DIV_QUOTIENT = 0x070; //  Divider result quotient
    private const uint DIV_REMAINDER = 0x074; //Divider result remainder
    private const uint DIV_CSR = 0x078;

    //INTERPOLATOR
    private const uint INTERP0_ACCUM0 = 0x080; // Read/write access to accumulator 0
    private const uint INTERP0_ACCUM1 = 0x084; // Read/write access to accumulator 1
    private const uint INTERP0_BASE0 = 0x088; // Read/write access to BASE0 register
    private const uint INTERP0_BASE1 = 0x08c; // Read/write access to BASE1 register
    private const uint INTERP0_BASE2 = 0x090; // Read/write access to BASE2 register
    // Read LANE0 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_POP_LANE0 = 0x094;
    // Read LANE1 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_POP_LANE1 = 0x098;
    // Read FULL result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_POP_FULL = 0x09c;
    private const uint INTERP0_PEEK_LANE0 = 0x0a0; // Read LANE0 result, without altering any internal state (PEEK)
    private const uint INTERP0_PEEK_LANE1 = 0x0a4; // Read LANE1 result, without altering any internal state (PEEK)
    private const uint INTERP0_PEEK_FULL = 0x0a8; // Read FULL result, without altering any internal state (PEEK)
    private const uint INTERP0_CTRL_LANE0 = 0x0ac; // Control register for lane 0
    private const uint INTERP0_CTRL_LANE1 = 0x0b0; // Control register for lane 1
    private const uint INTERP0_ACCUM0_ADD = 0x0b4; // Values written here are atomically added to ACCUM0
    private const uint INTERP0_ACCUM1_ADD = 0x0b8; // Values written here are atomically added to ACCUM1
    // On write, the lower 16 bits go to BASE0, upper bits to BASE1 simultaneously
    private const uint INTERP0_BASE_1AND0 = 0x0bc;
    private const uint INTERP1_ACCUM0 = 0x0c0; // Read/write access to accumulator 0
    private const uint INTERP1_ACCUM1 = 0x0c4; // Read/write access to accumulator 1
    private const uint INTERP1_BASE0 = 0x0c8; // Read/write access to BASE0 register
    private const uint INTERP1_BASE1 = 0x0cc; // Read/write access to BASE1 register
    private const uint INTERP1_BASE2 = 0x0d0; // Read/write access to BASE2 register
    // Read LANE0 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_POP_LANE0 = 0x0d4;
    // Read LANE1 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_POP_LANE1 = 0x0d8;
    // Read FULL result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_POP_FULL = 0x0dc;
    private const uint INTERP1_PEEK_LANE0 = 0x0e0; // Read LANE0 result, without altering any internal state (PEEK)
    private const uint INTERP1_PEEK_LANE1 = 0x0e4; // Read LANE1 result, without altering any internal state (PEEK)
    private const uint INTERP1_PEEK_FULL = 0x0e8; // Read FULL result, without altering any internal state (PEEK)
    private const uint INTERP1_CTRL_LANE0 = 0x0ec; // Control register for lane 0
    private const uint INTERP1_CTRL_LANE1 = 0x0f0; // Control register for lane 1
    private const uint INTERP1_ACCUM0_ADD = 0x0f4; // Values written here are atomically added to ACCUM0
    private const uint INTERP1_ACCUM1_ADD = 0x0f8; // Values written here are atomically added to ACCUM1
    // On write, the lower 16 bits go to BASE0, upper bits to BASE1 simultaneously
    private const uint INTERP1_BASE_1AND0 = 0x0fc;

    // FIFO
    private const uint FIFO_ST_VLD_BITS = 0x01;
    private const uint FIFO_ST_RDY_BITS = 0x02;
    private const uint FIFO_ST_WOF_BITS = 0x04;
    private const uint FIFO_ST_ROE_BITS = 0x08;

    private const uint FIFO_ST = 0x50;
    private const uint FIFO_WR = 0x54;
    private const uint FIFO_RD = 0x58;

    private readonly IRPChip _rpchip;
    private readonly FIFO _rxFIFO;
    private readonly FIFO _txFIFO;
    private readonly int _sioInterrupt;
    private readonly int _sioInterruptOtherCore;
    private readonly int _cpuCore;
    private readonly int _cpuCoreOther;

    public RPSIOCore(
        IRPChip rpchip,
        FIFO rxFIFO,
        FIFO txFIFO,
        int sioInterrupt,
        int sioInterruptOtherCore,
        int cpuCore,
        int cpuCoreOther)
    {
        _rpchip = rpchip;
        _rxFIFO = rxFIFO;
        _txFIFO = txFIFO;
        _sioInterrupt = sioInterrupt;
        _sioInterruptOtherCore = sioInterruptOtherCore;
        _cpuCore = cpuCore;
        _cpuCoreOther = cpuCoreOther;
    }

    public long DivDividend { get; set; }

    public long DivDivisor { get; set; } = 1;

    public double DivQuotient { get; set; }

    public double DivRemainder { get; set; }

    public uint DivCSR { get; set; }

    public Interpolator Interp0 { get; set; } = new(0);

    public Interpolator Interp1 { get; set; } = new(1);

    public bool ROE { get; set; }

    public bool WOF { get; set; }

    public uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case DIV_UDIVIDEND:
                return Js.ToUint32(DivDividend);
            case DIV_SDIVIDEND:
                return Js.ToUint32(DivDividend);
            case DIV_UDIVISOR:
                return Js.ToUint32(DivDivisor);
            case DIV_SDIVISOR:
                return Js.ToUint32(DivDivisor);
            case DIV_QUOTIENT:
                DivCSR &= ~0b10u;
                return Js.ToUint32(DivQuotient);
            case DIV_REMAINDER:
                return Js.ToUint32(DivRemainder);
            case DIV_CSR:
                return DivCSR;
            case INTERP0_ACCUM0:
                return Js.ToUint32(Interp0.Accum0);
            case INTERP0_ACCUM1:
                return Js.ToUint32(Interp0.Accum1);
            case INTERP0_BASE0:
                return Interp0.Base0;
            case INTERP0_BASE1:
                return Interp0.Base1;
            case INTERP0_BASE2:
                return Interp0.Base2;
            case INTERP0_CTRL_LANE0:
                return Interp0.Ctrl0;
            case INTERP0_CTRL_LANE1:
                return Interp0.Ctrl1;
            case INTERP0_PEEK_LANE0:
                return Interp0.Result0;
            case INTERP0_PEEK_LANE1:
                return Interp0.Result1;
            case INTERP0_PEEK_FULL:
                return Interp0.Result2;
            case INTERP0_POP_LANE0:
            {
                var value = Interp0.Result0;
                Interp0.Writeback();
                return value;
            }

            case INTERP0_POP_LANE1:
            {
                var value = Interp0.Result1;
                Interp0.Writeback();
                return value;
            }

            case INTERP0_POP_FULL:
            {
                var value = Interp0.Result2;
                Interp0.Writeback();
                return value;
            }

            case INTERP0_ACCUM0_ADD:
                return Interp0.Smresult0;
            case INTERP0_ACCUM1_ADD:
                return Interp0.Smresult1;
            case INTERP1_ACCUM0:
                return Js.ToUint32(Interp1.Accum0);
            case INTERP1_ACCUM1:
                return Js.ToUint32(Interp1.Accum1);
            case INTERP1_BASE0:
                return Interp1.Base0;
            case INTERP1_BASE1:
                return Interp1.Base1;
            case INTERP1_BASE2:
                return Interp1.Base2;
            case INTERP1_CTRL_LANE0:
                return Interp1.Ctrl0;
            case INTERP1_CTRL_LANE1:
                return Interp1.Ctrl1;
            case INTERP1_PEEK_LANE0:
                return Interp1.Result0;
            case INTERP1_PEEK_LANE1:
                return Interp1.Result1;
            case INTERP1_PEEK_FULL:
                return Interp1.Result2;
            case INTERP1_POP_LANE0:
            {
                var value = Interp1.Result0;
                Interp1.Writeback();
                return value;
            }

            case INTERP1_POP_LANE1:
            {
                var value = Interp1.Result1;
                Interp1.Writeback();
                return value;
            }

            case INTERP1_POP_FULL:
            {
                var value = Interp1.Result2;
                Interp1.Writeback();
                return value;
            }

            case INTERP1_ACCUM0_ADD:
                return Interp1.Smresult0;
            case INTERP1_ACCUM1_ADD:
                return Interp1.Smresult1;
            case FIFO_ST:
            {
                var value = 0u;
                if (!_rxFIFO.Empty)
                {
                    value |= FIFO_ST_VLD_BITS;
                }

                if (!_txFIFO.Full)
                {
                    value |= FIFO_ST_RDY_BITS;
                }

                if (WOF)
                {
                    value |= FIFO_ST_WOF_BITS;
                }

                if (ROE)
                {
                    value |= FIFO_ST_ROE_BITS;
                }

                return value;
            }

            case FIFO_RD:
                if (_rxFIFO.Empty)
                {
                    ROE = true;
                    _rpchip.SetInterruptCore(_sioInterrupt, true, _cpuCore);
                    return 0;
                }

                return _rxFIFO.Pull();
            default:
                _rpchip.ConsoleWarn.WriteLine(
                    $"Read from invalid SIO address: {offset.ToString("x", CultureInfo.InvariantCulture)} " +
                    $"({_cpuCore.ToString(CultureInfo.InvariantCulture)})");
                return 0xffffffff;
        }
    }

    public void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case DIV_UDIVIDEND:
                DivDividend = value;
                UpdateHardwareDivider(false);
                break;
            case DIV_SDIVIDEND:
                DivDividend = value;
                UpdateHardwareDivider(true);
                break;
            case DIV_UDIVISOR:
                DivDivisor = value;
                UpdateHardwareDivider(false);
                break;
            case DIV_SDIVISOR:
                DivDivisor = value;
                UpdateHardwareDivider(true);
                break;
            case DIV_QUOTIENT:
                DivQuotient = value;
                DivCSR = 0b11;
                break;
            case DIV_REMAINDER:
                DivRemainder = value;
                DivCSR = 0b11;
                break;
            case INTERP0_ACCUM0:
                Interp0.Accum0 = value;
                Interp0.Update();
                break;
            case INTERP0_ACCUM1:
                Interp0.Accum1 = value;
                Interp0.Update();
                break;
            case INTERP0_BASE0:
                Interp0.Base0 = Js.ToUint32(value);
                Interp0.Update();
                break;
            case INTERP0_BASE1:
                Interp0.Base1 = Js.ToUint32(value);
                Interp0.Update();
                break;
            case INTERP0_BASE2:
                Interp0.Base2 = Js.ToUint32(value);
                Interp0.Update();
                break;
            case INTERP0_CTRL_LANE0:
                Interp0.Ctrl0 = Js.ToUint32(value);
                Interp0.Update();
                break;
            case INTERP0_CTRL_LANE1:
                Interp0.Ctrl1 = Js.ToUint32(value);
                Interp0.Update();
                break;
            case INTERP0_ACCUM0_ADD:
                Interp0.Accum0 += value;
                Interp0.Update();
                break;
            case INTERP0_ACCUM1_ADD:
                Interp0.Accum1 += value;
                Interp0.Update();
                break;
            case INTERP0_BASE_1AND0:
                Interp0.SetBase01(Js.ToUint32(value));
                break;
            case INTERP1_ACCUM0:
                Interp1.Accum0 = value;
                Interp1.Update();
                break;
            case INTERP1_ACCUM1:
                Interp1.Accum1 = value;
                Interp1.Update();
                break;
            case INTERP1_BASE0:
                Interp1.Base0 = Js.ToUint32(value);
                Interp1.Update();
                break;
            case INTERP1_BASE1:
                Interp1.Base1 = Js.ToUint32(value);
                Interp1.Update();
                break;
            case INTERP1_BASE2:
                Interp1.Base2 = Js.ToUint32(value);
                Interp1.Update();
                break;
            case INTERP1_CTRL_LANE0:
                Interp1.Ctrl0 = Js.ToUint32(value);
                Interp1.Update();
                break;
            case INTERP1_CTRL_LANE1:
                Interp1.Ctrl1 = Js.ToUint32(value);
                Interp1.Update();
                break;
            case INTERP1_ACCUM0_ADD:
                Interp1.Accum0 += value;
                Interp1.Update();
                break;
            case INTERP1_ACCUM1_ADD:
                Interp1.Accum1 += value;
                Interp1.Update();
                break;
            case INTERP1_BASE_1AND0:
                Interp1.SetBase01(Js.ToUint32(value));
                break;
            case FIFO_ST:
                // kept from rp2350js: `value | FIFO_ST_WOF_BITS` (and ROE's) is never 0, so any write clears both
                // flags; on the silicon only a 1 written to a flag's bit clears it
                WOF = false;
                ROE = false;
                if (!WOF && !ROE && _rxFIFO.Empty)
                {
                    _rpchip.SetInterruptCore(_sioInterrupt, false, _cpuCore);
                }

                break;
            case FIFO_WR:
                // kept from rp2350js: the FIFO interrupt is raised by a push (the other core's), WOF and ROE, and
                // lowered only by a FIFO_ST write that finds the FIFO empty, not as reads empty it; on the silicon it
                // is the RX FIFO's VLD, WOF or ROE (RP2350 datasheet, SIO: the inter-processor FIFOs)
                if (_txFIFO.Full)
                {
                    WOF = true;
                    _rpchip.SetInterruptCore(_sioInterrupt, true, _cpuCore);
                }
                else
                {
                    _txFIFO.Push(Js.ToUint32(value));
                    _rpchip.SetInterruptCore(_sioInterruptOtherCore, true, _cpuCoreOther);
                }

                break;
            default:
                _rpchip.ConsoleWarn.WriteLine(
                    $"Write to invalid SIO address: {offset.ToString("x", CultureInfo.InvariantCulture)}, " +
                    $"value={JsHex(value)} ({_cpuCore.ToString(CultureInfo.InvariantCulture)})");
                break;
        }
    }

    private void UpdateHardwareDivider(bool signed)
    {
        if (DivDivisor == 0)
        {
            DivQuotient = DivDividend > 0 ? -1 : 1;
            DivRemainder = DivDividend;
        }
        else
        {
            if (signed)
            {
                DivQuotient = (double)Js.ToInt32(DivDividend) / Js.ToInt32(DivDivisor);
                DivRemainder = (double)Js.ToInt32(DivDividend) % Js.ToInt32(DivDivisor);
            }
            else
            {
                DivQuotient = (double)Js.ToUint32(DivDividend) / Js.ToUint32(DivDivisor);
                DivRemainder = (double)Js.ToUint32(DivDividend) % Js.ToUint32(DivDivisor);
            }
        }

        DivCSR = 0b11;
        _rpchip.Core[_cpuCore].AddCycles(8);
    }

    /// <summary>
    /// JavaScript's value.toString(16) of an integer: lowercase digits, a minus sign before a negative one's.
    /// </summary>
    private static string JsHex(long value) =>
        value < 0
            ? "-" + (-value).ToString("x", CultureInfo.InvariantCulture)
            : value.ToString("x", CultureInfo.InvariantCulture);
}
