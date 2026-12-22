// Ported to C# from wokwi/rp2040js src/sio.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; offsets and values are uint (the chip gives
// the core's 32-bit values); the divider's quotient and remainder are doubles, JavaScript's / and % (a signed quotient is
// not truncated until it is read: the read converts it as the core's register does); its console.warn calls write to
// the chip's ConsoleWarn. Nothing else.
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

using System.Globalization;
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// rp2040js's SIO (datasheet 2.3.1): the GPIO and QSPI output and output-enable registers, the hardware divider, the
/// two interpolators and the spinlocks. Not modelled, as in rp2040js: the inter-core FIFOs (FIFO_ST, FIFO_WR and FIFO_RD
/// are invalid addresses) and core 1 (CPUID reads 0).
/// </summary>
public sealed class RPSIO
{
    private const uint CPUID = 0x000;

    // GPIO
    private const uint GPIO_IN = 0x004; // Input value for GPIO pins
    private const uint GPIO_HI_IN = 0x008; // Input value for QSPI pins
    private const uint GPIO_OUT = 0x010; // GPIO output value
    private const uint GPIO_OUT_SET = 0x014; // GPIO output value set
    private const uint GPIO_OUT_CLR = 0x018; // GPIO output value clear
    private const uint GPIO_OUT_XOR = 0x01c; // GPIO output value XOR
    private const uint GPIO_OE = 0x020; // GPIO output enable
    private const uint GPIO_OE_SET = 0x024; // GPIO output enable set
    private const uint GPIO_OE_CLR = 0x028; // GPIO output enable clear
    private const uint GPIO_OE_XOR = 0x02c; // GPIO output enable XOR
    private const uint GPIO_HI_OUT = 0x030; // QSPI output value
    private const uint GPIO_HI_OUT_SET = 0x034; // QSPI output value set
    private const uint GPIO_HI_OUT_CLR = 0x038; // QSPI output value clear
    private const uint GPIO_HI_OUT_XOR = 0x03c; // QSPI output value XOR
    private const uint GPIO_HI_OE = 0x040; // QSPI output enable
    private const uint GPIO_HI_OE_SET = 0x044; // QSPI output enable set
    private const uint GPIO_HI_OE_CLR = 0x048; // QSPI output enable clear
    private const uint GPIO_HI_OE_XOR = 0x04c; // QSPI output enable XOR

    private const uint GPIO_MASK = 0x3fffffff;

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
    private const uint INTERP0_POP_LANE0 = 0x094; // Read LANE0 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_POP_LANE1 = 0x098; // Read LANE1 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_POP_FULL = 0x09c; // Read FULL result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP0_PEEK_LANE0 = 0x0a0; // Read LANE0 result, without altering any internal state (PEEK)
    private const uint INTERP0_PEEK_LANE1 = 0x0a4; // Read LANE1 result, without altering any internal state (PEEK)
    private const uint INTERP0_PEEK_FULL = 0x0a8; // Read FULL result, without altering any internal state (PEEK)
    private const uint INTERP0_CTRL_LANE0 = 0x0ac; // Control register for lane 0
    private const uint INTERP0_CTRL_LANE1 = 0x0b0; // Control register for lane 1
    private const uint INTERP0_ACCUM0_ADD = 0x0b4; // Values written here are atomically added to ACCUM0
    private const uint INTERP0_ACCUM1_ADD = 0x0b8; // Values written here are atomically added to ACCUM1
    private const uint INTERP0_BASE_1AND0 = 0x0bc; // On write, the lower 16 bits go to BASE0, upper bits to BASE1 simultaneously
    private const uint INTERP1_ACCUM0 = 0x0c0; // Read/write access to accumulator 0
    private const uint INTERP1_ACCUM1 = 0x0c4; // Read/write access to accumulator 1
    private const uint INTERP1_BASE0 = 0x0c8; // Read/write access to BASE0 register
    private const uint INTERP1_BASE1 = 0x0cc; // Read/write access to BASE1 register
    private const uint INTERP1_BASE2 = 0x0d0; // Read/write access to BASE2 register
    private const uint INTERP1_POP_LANE0 = 0x0d4; // Read LANE0 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_POP_LANE1 = 0x0d8; // Read LANE1 result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_POP_FULL = 0x0dc; // Read FULL result, and simultaneously write lane results to both accumulators (POP)
    private const uint INTERP1_PEEK_LANE0 = 0x0e0; // Read LANE0 result, without altering any internal state (PEEK)
    private const uint INTERP1_PEEK_LANE1 = 0x0e4; // Read LANE1 result, without altering any internal state (PEEK)
    private const uint INTERP1_PEEK_FULL = 0x0e8; // Read FULL result, without altering any internal state (PEEK)
    private const uint INTERP1_CTRL_LANE0 = 0x0ec; // Control register for lane 0
    private const uint INTERP1_CTRL_LANE1 = 0x0f0; // Control register for lane 1
    private const uint INTERP1_ACCUM0_ADD = 0x0f4; // Values written here are atomically added to ACCUM0
    private const uint INTERP1_ACCUM1_ADD = 0x0f8; // Values written here are atomically added to ACCUM1
    private const uint INTERP1_BASE_1AND0 = 0x0fc; // On write, the lower 16 bits go to BASE0, upper bits to BASE1 simultaneously

    //SPINLOCK
    private const uint SPINLOCK_ST = 0x5c;
    private const uint SPINLOCK0 = 0x100;
    private const uint SPINLOCK31 = 0x17c;

    private readonly RP2040 _rp2040;

    public RPSIO(RP2040 rp2040)
    {
        _rp2040 = rp2040;
    }

    public uint GpioValue { get; set; }

    public uint GpioOutputEnable { get; set; }

    public uint QspiGpioValue { get; set; }

    public uint QspiGpioOutputEnable { get; set; }

    public uint DivDividend { get; set; }

    public uint DivDivisor { get; set; } = 1;

    public double DivQuotient { get; set; }

    public double DivRemainder { get; set; }

    public uint DivCSR { get; set; }

    public uint SpinLock { get; set; }

    public Interpolator Interp0 { get; set; } = new(0);

    public Interpolator Interp1 { get; set; } = new(1);

    public void UpdateHardwareDivider(bool signed)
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
                DivQuotient = (double)(int)DivDividend / (int)DivDivisor;
                DivRemainder = (double)(int)DivDividend % (int)DivDivisor;
            }
            else
            {
                DivQuotient = (double)DivDividend / DivDivisor;
                DivRemainder = (double)DivDividend % DivDivisor;
            }
        }

        DivCSR = 0b11;
        _rp2040.Core.Cycles += 8;
    }

    public uint ReadUint32(uint offset)
    {
        if (offset >= SPINLOCK0 && offset <= SPINLOCK31)
        {
            var bitIndexMask = 1u << (int)((offset - SPINLOCK0) / 4);
            if ((SpinLock & bitIndexMask) != 0)
            {
                return 0;
            }

            SpinLock |= bitIndexMask;
            return bitIndexMask;
        }

        switch (offset)
        {
            case GPIO_IN:
                return _rp2040.GpioValues;
            case GPIO_HI_IN:
            {
                var qspi = _rp2040.Qspi;
                var result = 0u;
                for (var qspiIndex = 0; qspiIndex < qspi.Length; qspiIndex++)
                {
                    if (qspi[qspiIndex].InputValue)
                    {
                        result |= 1u << qspiIndex;
                    }
                }

                return result;
            }
            case GPIO_OUT:
                return GpioValue;
            case GPIO_OE:
                return GpioOutputEnable;
            case GPIO_HI_OUT:
                return QspiGpioValue;
            case GPIO_HI_OE:
                return QspiGpioOutputEnable;
            case GPIO_OUT_SET:
            case GPIO_OUT_CLR:
            case GPIO_OUT_XOR:
            case GPIO_OE_SET:
            case GPIO_OE_CLR:
            case GPIO_OE_XOR:
            case GPIO_HI_OUT_SET:
            case GPIO_HI_OUT_CLR:
            case GPIO_HI_OUT_XOR:
            case GPIO_HI_OE_SET:
            case GPIO_HI_OE_CLR:
            case GPIO_HI_OE_XOR:
                return 0; // TODO verify with silicone
            case CPUID:
                // Returns the current CPU core id (always 0 for now)
                return 0;
            case SPINLOCK_ST:
                return SpinLock;
            case DIV_UDIVIDEND:
                return DivDividend;
            case DIV_SDIVIDEND:
                return DivDividend;
            case DIV_UDIVISOR:
                return DivDivisor;
            case DIV_SDIVISOR:
                return DivDivisor;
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
        }

        _rp2040.ConsoleWarn.WriteLine($"Read from invalid SIO address: {offset.ToString("x", CultureInfo.InvariantCulture)}");
        return 0xffffffff;
    }

    public void WriteUint32(uint offset, uint value)
    {
        if (offset >= SPINLOCK0 && offset <= SPINLOCK31)
        {
            var bitIndexMask = ~(1u << (int)((offset - SPINLOCK0) / 4));
            SpinLock &= bitIndexMask;
            return;
        }

        var prevGpioValue = GpioValue;
        var prevGpioOutputEnable = GpioOutputEnable;
        switch (offset)
        {
            case GPIO_OUT:
                GpioValue = value & GPIO_MASK;
                break;
            case GPIO_OUT_SET:
                GpioValue |= value & GPIO_MASK;
                break;
            case GPIO_OUT_CLR:
                GpioValue &= ~value;
                break;
            case GPIO_OUT_XOR:
                GpioValue ^= value & GPIO_MASK;
                break;
            case GPIO_OE:
                GpioOutputEnable = value & GPIO_MASK;
                break;
            case GPIO_OE_SET:
                GpioOutputEnable |= value & GPIO_MASK;
                break;
            case GPIO_OE_CLR:
                GpioOutputEnable &= ~value;
                break;
            case GPIO_OE_XOR:
                GpioOutputEnable ^= value & GPIO_MASK;
                break;
            case GPIO_HI_OUT:
                QspiGpioValue = value & GPIO_MASK;
                break;
            case GPIO_HI_OUT_SET:
                QspiGpioValue |= value & GPIO_MASK;
                break;
            case GPIO_HI_OUT_CLR:
                QspiGpioValue &= ~value;
                break;
            case GPIO_HI_OUT_XOR:
                QspiGpioValue ^= value & GPIO_MASK;
                break;
            case GPIO_HI_OE:
                QspiGpioOutputEnable = value & GPIO_MASK;
                break;
            case GPIO_HI_OE_SET:
                QspiGpioOutputEnable |= value & GPIO_MASK;
                break;
            case GPIO_HI_OE_CLR:
                QspiGpioOutputEnable &= ~value;
                break;
            case GPIO_HI_OE_XOR:
                QspiGpioOutputEnable ^= value & GPIO_MASK;
                break;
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
                Interp0.Base0 = value;
                Interp0.Update();
                break;
            case INTERP0_BASE1:
                Interp0.Base1 = value;
                Interp0.Update();
                break;
            case INTERP0_BASE2:
                Interp0.Base2 = value;
                Interp0.Update();
                break;
            case INTERP0_CTRL_LANE0:
                Interp0.Ctrl0 = value;
                Interp0.Update();
                break;
            case INTERP0_CTRL_LANE1:
                Interp0.Ctrl1 = value;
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
                Interp0.SetBase01(value);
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
                Interp1.Base0 = value;
                Interp1.Update();
                break;
            case INTERP1_BASE1:
                Interp1.Base1 = value;
                Interp1.Update();
                break;
            case INTERP1_BASE2:
                Interp1.Base2 = value;
                Interp1.Update();
                break;
            case INTERP1_CTRL_LANE0:
                Interp1.Ctrl0 = value;
                Interp1.Update();
                break;
            case INTERP1_CTRL_LANE1:
                Interp1.Ctrl1 = value;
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
                Interp1.SetBase01(value);
                break;
            default:
                _rp2040.ConsoleWarn.WriteLine(
                    $"Write to invalid SIO address: {offset.ToString("x", CultureInfo.InvariantCulture)}, value={value.ToString("x", CultureInfo.InvariantCulture)}");
                break;
        }

        var pinsToUpdate = (GpioValue ^ prevGpioValue) | (GpioOutputEnable ^ prevGpioOutputEnable);
        if (pinsToUpdate != 0)
        {
            var gpio = _rp2040.Gpio;
            for (var gpioIndex = 0; gpioIndex < gpio.Length; gpioIndex++)
            {
                if ((pinsToUpdate & (1u << gpioIndex)) != 0)
                {
                    gpio[gpioIndex].CheckForUpdates();
                }
            }
        }
    }
}
