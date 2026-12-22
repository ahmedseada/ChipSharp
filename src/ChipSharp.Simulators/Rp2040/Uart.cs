// Ported to C# from wokwi/rp2040js src/peripherals/uart.ts at v1.4.1 (8693315df527adce8bf2bc315aeb4a1ca61c02a3), with
// the DREQChannel enum of src/peripherals/dma.ts (here until dma.ts is ported, which then takes it), changed: C# names
// and types (see peripheral.ts's port for the values); the registers are kept as their 32 bits (uints: every use of them
// is a bitwise operator or a read); the IUARTDMAChannels interface is a record struct of its two channels; onByte and
// onBaudRateChange are Action properties (the baud rate a double, as Math.round of a quotient gives it, Infinity before
// the divider is set); the DMA's setDREQ and clearDREQ are placeholders until dma.ts is ported (rp2040js's RP2040.dma).
// Hooks for rp2040-sim's harness: lineCtrlRegister, rxFIFO and interruptStatus, private in the TypeScript, are readable
// (uart-line.mjs, serial-devices.mjs and uart-wire.mjs read them; uart-wire.mjs also sets interruptStatus); the flags
// getter can be replaced (ReplacedFlags: uart-line.mjs's --uart-timing defines its own flags on the object, which
// readUint32 reads and which calls the class's). Nothing else.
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

using System.Diagnostics;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>rp2040js's DMA request lines (dma.ts's DREQChannel), by number: the DREQ a block raises for the DMA.</summary>
public enum DREQChannel
{
    DREQ_PIO0_TX0,
    DREQ_PIO0_TX1,
    DREQ_PIO0_TX2,
    DREQ_PIO0_TX3,
    DREQ_PIO0_RX0,
    DREQ_PIO0_RX1,
    DREQ_PIO0_RX2,
    DREQ_PIO0_RX3,
    DREQ_PIO1_TX0,
    DREQ_PIO1_TX1,
    DREQ_PIO1_TX2,
    DREQ_PIO1_TX3,
    DREQ_PIO1_RX0,
    DREQ_PIO1_RX1,
    DREQ_PIO1_RX2,
    DREQ_PIO1_RX3,
    DREQ_SPI0_TX,
    DREQ_SPI0_RX,
    DREQ_SPI1_TX,
    DREQ_SPI1_RX,
    DREQ_UART0_TX,
    DREQ_UART0_RX,
    DREQ_UART1_TX,
    DREQ_UART1_RX,
    DREQ_PWM_WRAP0,
    DREQ_PWM_WRAP1,
    DREQ_PWM_WRAP2,
    DREQ_PWM_WRAP3,
    DREQ_PWM_WRAP4,
    DREQ_PWM_WRAP5,
    DREQ_PWM_WRAP6,
    DREQ_PWM_WRAP7,
    DREQ_I2C0_TX,
    DREQ_I2C0_RX,
    DREQ_I2C1_TX,
    DREQ_I2C1_RX,
    DREQ_ADC,
    DREQ_XIP_STREAM,
    DREQ_XIP_SSITX,
    DREQ_XIP_SSIRX,
    DREQ_MAX,
}

/// <summary>A UART's two DMA request lines, receive and transmit.</summary>
public readonly record struct IUARTDMAChannels(DREQChannel Rx, DREQChannel Tx);

/// <summary>
/// rp2040js's UART (an Arm PL011): each byte the program writes is handed to <see cref="OnByte"/> at once, each byte
/// <see cref="FeedByte"/> is given goes into the receive FIFO; the divisors give <see cref="BaudRate"/> from clk_peri.
/// </summary>
public sealed class RPUART : BasePeripheral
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

    public RPUART(RP2040 rp2040, string name, int irq, IUARTDMAChannels dreq)
        : base(rp2040, name)
    {
        Irq = irq;
        Dreq = dreq;
    }

    public int Irq { get; }

    public IUARTDMAChannels Dreq { get; }

    /// <summary>LCR_H as written: rp2040js's private lineCtrlRegister, readable here for the harness.</summary>
    public uint LineCtrlRegister { get; private set; }

    /// <summary>The receive FIFO: rp2040js's private rxFIFO, readable here for the harness.</summary>
    public FIFO RxFIFO { get; } = new(32);

    /// <summary>The raw interrupt status: rp2040js's private interruptStatus, readable and settable here for the harness.</summary>
    public uint InterruptStatus { get; set; }

    public Action<uint>? OnByte { get; set; }

    public Action<double>? OnBaudRateChange { get; set; }

    /// <summary>
    /// The harness's replacement of the flags getter, which readUint32 reads for FR (rp2040-sim's uart-line.mjs defines
    /// its own on the object); a replacement calls <see cref="Flags"/> for the class's. Not rp2040js's: a hook.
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

    public double BaudRate => JsText.Round(Rp2040.ClkPeri / (BaudDivider * 16));

    /// <summary>Re-reports the baud rate, unless the firmware has not set the divider yet.</summary>
    public void ClkPeriChanged()
    {
        if (BaudDivider != 0)
        {
            OnBaudRateChange?.Invoke(BaudRate);
        }
    }

    // kept from rp2040js: TXFE is always set and TXFF never (a byte is sent the moment it is written, with no TX FIFO);
    // the silicon's TX FIFO fills and drains at the baud rate
    public uint Flags => (RxFIFO.Full ? RXFF : 0) | (RxFIFO.Empty ? RXFE : 0) | TXFE;

    public void CheckInterrupts()
    {
        // TODO We should actually implement a proper FIFO for TX
        // (kept from rp2040js: the TX interrupt is always raised)
        InterruptStatus |= UARTTXINTR;
        Rp2040.SetInterrupt(Irq, (InterruptStatus & _interruptMask) != 0);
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
                    // placeholder until dma.ts is ported: Rp2040.Dma.SetDREQ(Dreq.Tx);
                }
                else
                {
                    // placeholder until dma.ts is ported: Rp2040.Dma.ClearDREQ(Dreq.Tx);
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
