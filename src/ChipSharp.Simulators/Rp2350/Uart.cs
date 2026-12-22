// Ported to C# from c1570/rp2350js src/peripherals/uart.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// registers are kept as their 32 bits (uints: every use of them is a bitwise operator or a read); the receive FIFO is
// Rp2040.FIFO (rp2350js's utils/fifo.ts differs from rp2040js's only in keeping its capacity apart from the buffer's
// length, which are the same); the IUARTDMAChannels interface is a record struct of its two channels; onByte and
// onBaudRateChange are Action properties (the baud rate a double, as Math.round of a quotient gives it, Infinity before
// the divider is set); transferState (the save state) is not ported.
// Hooks for the harness (as Rp2040.RPUART's): lineCtrlRegister, rxFIFO and interruptStatus, private in the TypeScript,
// are readable (tools/rp2040-sim's uart-line.mjs and uart-wire.mjs read them; uart-wire.mjs also sets interruptStatus);
// the flags getter can be replaced (ReplacedFlags: uart-line.mjs's --uart-timing defines its own flags on the object,
// which readUint32 reads and which calls the class's). Nothing else.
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

using System.Diagnostics;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>A UART's two DMA request lines, receive and transmit.</summary>
public readonly record struct IUARTDMAChannels(int Rx, int Tx);

/// <summary>
/// rp2350js's UART (an Arm PL011): each byte the program writes is handed to <see cref="OnByte"/> at once, each byte
/// <see cref="FeedByte"/> is given goes into the receive FIFO; the divisors give <see cref="BaudRate"/> from clk_peri.
/// </summary>
public sealed class RPUART : BasePeripheral<IRPChip>
{
    private const uint UARTDR = 0x0;
    private const uint UARTFR = 0x18;
    private const uint UARTIBRD = 0x24;
    private const uint UARTFBRD = 0x28;
    private const uint UARTLCR_H = 0x2c;
    private const uint UARTCR = 0x30;
    private const uint UARTIMSC = 0x38;
    private const uint UARTIRIS = 0x3c;
    private const uint UARTIMIS = 0x40;
    private const uint UARTICR = 0x44;
    private const uint UARTPERIPHID0 = 0xfe0;
    private const uint UARTPERIPHID1 = 0xfe4;
    private const uint UARTPERIPHID2 = 0xfe8;
    private const uint UARTPERIPHID3 = 0xfec;
    private const uint UARTPCELLID0 = 0xff0;
    private const uint UARTPCELLID1 = 0xff4;
    private const uint UARTPCELLID2 = 0xff8;
    private const uint UARTPCELLID3 = 0xffc;

    // UARTFR bits:
    private const uint TXFE = 1 << 7;
    private const uint RXFF = 1 << 6;
    private const uint RXFE = 1 << 4;

    // UARTLCR_H bits:
    private const uint FEN = 1 << 4;

    // UARTCR bits:
    private const uint RXE = 1 << 9;
    private const uint TXE = 1 << 8;
    private const uint UARTEN = 1 << 0;

    // Interrupt bits
    private const uint UARTTXINTR = 1 << 5;
    private const uint UARTRXINTR = 1 << 4;

    private uint _ctrlRegister = RXE | TXE;
    private uint _interruptMask;
    private uint _intDivisor;
    private uint _fracDivisor;

    public RPUART(IRPChip rpchip, string name, int irq, IUARTDMAChannels dreq)
        : base(rpchip, name)
    {
        Irq = irq;
        Dreq = dreq;
    }

    public int Irq { get; }

    public IUARTDMAChannels Dreq { get; }

    /// <summary>LCR_H as written: rp2350js's private lineCtrlRegister, readable here for the harness.</summary>
    public uint LineCtrlRegister { get; private set; }

    /// <summary>The receive FIFO: rp2350js's private rxFIFO, readable here for the harness.</summary>
    public FIFO RxFIFO { get; } = new(32);

    /// <summary>The raw interrupt status: rp2350js's private interruptStatus, readable and settable here for the harness.</summary>
    public uint InterruptStatus { get; set; }

    public Action<uint>? OnByte { get; set; }

    public Action<double>? OnBaudRateChange { get; set; }

    /// <summary>
    /// The harness's replacement of the flags getter, which readUint32 reads for FR (rp2040-sim's uart-line.mjs defines
    /// its own on the object); a replacement calls <see cref="Flags"/> for the class's. Not rp2350js's: a hook.
    /// </summary>
    public Func<uint>? ReplacedFlags { get; set; }

    public bool Enabled => (_ctrlRegister & UARTEN) != 0;

    public bool TxEnabled => (_ctrlRegister & TXE) != 0;

    public bool RxEnabled => (_ctrlRegister & RXE) != 0;

    public bool FifosEnabled => (LineCtrlRegister & FEN) != 0;

    /// <summary>
    /// Number of bits per UART character
    /// </summary>
    public int WordLength
    {
        get
        {
            switch ((LineCtrlRegister >> 5) & 0x3)
            {
                case 0b00:
                    return 5;
                case 0b01:
                    return 6;
                case 0b10:
                    return 7;
                case 0b11:
                    return 8;
            }

            throw new UnreachableException();
        }
    }

    public double BaudDivider => _intDivisor + _fracDivisor / 64.0;

    public double BaudRate => JsText.Round(Rpchip.ClkPeri / (BaudDivider * 16));

    /// <summary>Re-reports the baud rate, unless the firmware has not set the divider yet.</summary>
    public void ClkPeriChanged()
    {
        if (BaudDivider != 0)
        {
            OnBaudRateChange?.Invoke(BaudRate);
        }
    }

    // kept from rp2350js: TXFE is always set and TXFF never (a byte is sent the moment it is written, with no TX FIFO);
    // the silicon's TX FIFO fills and drains at the baud rate
    public uint Flags => (RxFIFO.Full ? RXFF : 0) | (RxFIFO.Empty ? RXFE : 0) | TXFE;

    public void CheckInterrupts()
    {
        // TODO We should actually implement a proper FIFO for TX
        // (kept from rp2350js: the TX interrupt is always raised)
        InterruptStatus |= UARTTXINTR;
        Rpchip.SetInterrupt(Irq, (InterruptStatus & _interruptMask) != 0);
    }

    public void FeedByte(uint value)
    {
        RxFIFO.Push(value);
        // TODO check if the FIFO has reached the threshold level
        InterruptStatus |= UARTRXINTR;
        CheckInterrupts();
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case UARTDR:
            {
                var value = RxFIFO.Pull();
                if (!RxFIFO.Empty)
                {
                    InterruptStatus |= UARTRXINTR;
                }
                else
                {
                    InterruptStatus &= ~UARTRXINTR;
                }

                CheckInterrupts();
                return value;
            }
            case UARTFR:
                return ReplacedFlags is { } replaced ? replaced() : Flags;
            case UARTIBRD:
                return _intDivisor;
            case UARTFBRD:
                return _fracDivisor;
            case UARTLCR_H:
                return LineCtrlRegister;
            case UARTCR:
                return _ctrlRegister;
            case UARTIMSC:
                return _interruptMask;
            case UARTIRIS:
                return InterruptStatus;
            case UARTIMIS:
                return InterruptStatus & _interruptMask;
            case UARTPERIPHID0:
                return 0x11;
            case UARTPERIPHID1:
                return 0x10;
            case UARTPERIPHID2:
                return 0x34;
            case UARTPERIPHID3:
                return 0x00;
            case UARTPCELLID0:
                return 0x0d;
            case UARTPCELLID1:
                return 0xf0;
            case UARTPCELLID2:
                return 0x05;
            case UARTPCELLID3:
                return 0xb1;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case UARTDR:
                OnByte?.Invoke(bits & 0xff);
                break;

            case UARTIBRD:
                _intDivisor = bits & 0xffff;
                OnBaudRateChange?.Invoke(BaudRate);
                break;

            case UARTFBRD:
                _fracDivisor = bits & 0x3f;
                OnBaudRateChange?.Invoke(BaudRate);
                break;

            case UARTLCR_H:
                LineCtrlRegister = bits;
                break;

            case UARTCR:
                _ctrlRegister = bits;
                if (Enabled)
                {
                    Rpchip.DmaSetDREQ(Dreq.Tx);
                }
                else
                {
                    Rpchip.DmaClearDREQ(Dreq.Tx);
                }

                break;

            case UARTIMSC:
                _interruptMask = bits & 0x7ff;
                CheckInterrupts();
                break;

            case UARTICR:
                InterruptStatus &= ~unchecked((uint)RawWriteValue);
                CheckInterrupts();
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
