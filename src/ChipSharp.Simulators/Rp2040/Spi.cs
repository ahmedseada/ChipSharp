// Ported to C# from wokwi/rp2040js src/peripherals/spi.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// registers are kept as their 32 bits (uints: every use of them is a bitwise operator or a read); the ISPIDMAChannels
// interface is a record struct of its two channels; onTransmit is an Action property (the value a uint), set to its
// default in the constructor, and completeTransmit takes a uint; the DMA's setDREQ and clearDREQ are placeholders until
// dma.ts is ported (rp2040js's RP2040.dma), each marked with the line to put back. Hooks for rp2040-sim's harness:
// control0 and clockDivisor, private in the TypeScript, are readable (devices/buses.mjs reads them for the bus's mode and
// clock); the class implements Rp2.IRp2Spi (what buses.mjs uses of it, the seam Rp2/Rp2Buses.cs is built on). Nothing
// else.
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

/// <summary>An SPI block's two DMA request lines, receive and transmit.</summary>
public readonly record struct ISPIDMAChannels(DREQChannel Rx, DREQChannel Tx);

/// <summary>
/// rp2040js's SPI (an Arm PL022): each frame the program writes goes to <see cref="OnTransmit"/> as the bus is free, and
/// the frame <see cref="CompleteTransmit"/> is given back goes into the receive FIFO.
/// </summary>
public sealed class RPSPI : BasePeripheral, Rp2.IRp2Spi
{
    private const uint SSPCR0 = 0x000; // Control register 0, SSPCR0 on page 3-4
    private const uint SSPCR1 = 0x004; // Control register 1, SSPCR1 on page 3-5
    private const uint SSPDR = 0x008; // Data register, SSPDR on page 3-6
    private const uint SSPSR = 0x00c; // Status register, SSPSR on page 3-7
    private const uint SSPCPSR = 0x010; // Clock prescale register, SSPCPSR on page 3-8
    private const uint SSPIMSC = 0x014; // Interrupt mask set or clear register, SSPIMSC on page 3-9
    private const uint SSPRIS = 0x018; // Raw interrupt status register, SSPRIS on page 3-10
    private const uint SSPMIS = 0x01c; // Masked interrupt status register, SSPMIS on page 3-11
    private const uint SSPICR = 0x020; // Interrupt clear register, SSPICR on page 3-11
    private const uint SSPDMACR = 0x024; // DMA control register, SSPDMACR on page 3-12
    private const uint SSPPERIPHID0 = 0xfe0; // Peripheral identification registers, SSPPeriphID0-3 on page 3-13
    private const uint SSPPERIPHID1 = 0xfe4; // Peripheral identification registers, SSPPeriphID0-3 on page 3-13
    private const uint SSPPERIPHID2 = 0xfe8; // Peripheral identification registers, SSPPeriphID0-3 on page 3-13
    private const uint SSPPERIPHID3 = 0xfec; // Peripheral identification registers, SSPPeriphID0-3 on page 3-13
    private const uint SSPPCELLID0 = 0xff0; // PrimeCell identification registers, SSPPCellID0-3 on page 3-16
    private const uint SSPPCELLID1 = 0xff4; // PrimeCell identification registers, SSPPCellID0-3 on page 3-16
    private const uint SSPPCELLID2 = 0xff8; // PrimeCell identification registers, SSPPCellID0-3 on page 3-16
    private const uint SSPPCELLID3 = 0xffc; // PrimeCell identification registers, SSPPCellID0-3 on page 3-16

    // SSPCR0 bits:
    private const uint SCR_MASK = 0xff;
    private const int SCR_SHIFT = 8;
    private const uint SPH = 1 << 7;
    private const uint SPO = 1 << 6;
    private const uint DSS_MASK = 0xf;
    private const int DSS_SHIFT = 0;

    // SSPCR1 bits:
    private const uint MS = 1 << 2;
    private const uint SSE = 1 << 1;

    // SSPSR bits:
    private const uint BSY = 1 << 4;
    private const uint RFF = 1 << 3;
    private const uint RNE = 1 << 2;
    private const uint TNF = 1 << 1;
    private const uint TFE = 1 << 0;

    // SSPCPSR bits:
    private const uint CPSDVSR_MASK = 0xfe;

    // Interrupts:
    private const uint SSPTXINTR = 1 << 3;
    private const uint SSPRXINTR = 1 << 2;
    private const uint SSPRTINTR = 1 << 1;
    private const uint SSPRORINTR = 1 << 0;

    // (spi.ts's FRF, SOD, LBM, CPSDVSR_SHIFT and SSPDMACR bits are left out: no line of it uses them)

    private bool _busy;
    private uint _control1;
    private uint _dmaControl;
    private uint _intRaw;
    private uint _intEnable;

    public RPSPI(RP2040 rp2040, string name, int irq, ISPIDMAChannels dreq)
        : base(rp2040, name)
    {
        Irq = irq;
        Dreq = dreq;

        // User provided callbacks
        OnTransmit = _ => CompleteTransmit(0);

        UpdateDMATx();
        UpdateDMARx();
    }

    public FIFO RxFIFO { get; } = new(8);

    public FIFO TxFIFO { get; } = new(8);

    // User provided callbacks
    public Action<uint> OnTransmit { get; set; }

    public int Irq { get; }

    public ISPIDMAChannels Dreq { get; }

    /// <summary>SSPCR0 as written: rp2040js's private control0, readable here for the harness.</summary>
    public uint Control0 { get; private set; }

    /// <summary>SSPCPSR's CPSDVSR: rp2040js's private clockDivisor, readable here for the harness.</summary>
    public uint ClockDivisor { get; private set; }

    public uint IntStatus => _intRaw & _intEnable;

    public bool Enabled => (_control1 & SSE) != 0;

    /** Data size in bits: 4 to 16 bits */
    public int DataBits => (int)((Control0 >> DSS_SHIFT) & DSS_MASK) + 1;

    // kept from rp2040js: MS is SSPCR1's bit, but this reads it in SSPCR0 (nothing in rp2040js or the harness reads it)
    public bool MasterMode => (Control0 & MS) == 0;

    // kept from rp2040js: with CPOL set, CPHA 0 gives 3 and CPHA 1 gives 2 (the usual numbering is the other way round: mode
    // 2 is CPOL 1, CPHA 0); nothing in rp2040js or the harness reads it (buses.mjs works the mode out from SSPCR0 itself)
    public int SpiMode
    {
        get
        {
            var cpol = Control0 & SPO;
            var cpha = Control0 & SPH;
            return cpol != 0 ? (cpha != 0 ? 2 : 3) : cpha != 0 ? 1 : 0;
        }
    }

    public double ClockFrequency
    {
        get
        {
            if (ClockDivisor == 0)
            {
                return 0;
            }

            var scr = (Control0 >> SCR_SHIFT) & SCR_MASK;
            return Rp2040.ClkPeri / (ClockDivisor * (1 + scr));
        }
    }

    private void UpdateDMATx()
    {
        if (TxFIFO.Full)
        {
            // placeholder until dma.ts is ported: Rp2040.Dma.ClearDREQ(Dreq.Tx);
        }
        else
        {
            // placeholder until dma.ts is ported: Rp2040.Dma.SetDREQ(Dreq.Tx);
        }
    }

    private void UpdateDMARx()
    {
        if (RxFIFO.Empty)
        {
            // placeholder until dma.ts is ported: Rp2040.Dma.ClearDREQ(Dreq.Rx);
        }
        else
        {
            // placeholder until dma.ts is ported: Rp2040.Dma.SetDREQ(Dreq.Rx);
        }
    }

    private void DoTX()
    {
        if (!_busy && !TxFIFO.Empty)
        {
            var value = TxFIFO.Pull();
            _busy = true;
            OnTransmit(value);
            FifosUpdated();
        }
    }

    public void CompleteTransmit(uint rxValue)
    {
        _busy = false;
        if (!RxFIFO.Full)
        {
            RxFIFO.Push(rxValue);
        }
        else
        {
            _intRaw |= SSPRORINTR;
        }

        FifosUpdated();
        DoTX();
    }

    public void CheckInterrupts()
    {
        Rp2040.SetInterrupt(Irq, IntStatus != 0);
    }

    private void FifosUpdated()
    {
        var prevStatus = IntStatus;
        if (TxFIFO.ItemCount <= TxFIFO.Size / 2.0)
        {
            _intRaw |= SSPTXINTR;
        }
        else
        {
            _intRaw &= ~SSPTXINTR;
        }

        if (RxFIFO.ItemCount >= RxFIFO.Size / 2.0)
        {
            _intRaw |= SSPRXINTR;
        }
        else
        {
            _intRaw &= ~SSPRXINTR;
        }

        if (IntStatus != prevStatus)
        {
            CheckInterrupts();
        }

        UpdateDMATx();
        UpdateDMARx();
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case SSPCR0:
                return Control0;
            case SSPCR1:
                return _control1;
            case SSPDR:
                if (!RxFIFO.Empty)
                {
                    var value = RxFIFO.Pull();
                    FifosUpdated();
                    return value;
                }

                return 0;
            case SSPSR:
                return
                    (_busy || !TxFIFO.Empty ? BSY : 0) |
                    (RxFIFO.Full ? RFF : 0) |
                    (!RxFIFO.Empty ? RNE : 0) |
                    (!TxFIFO.Full ? TNF : 0) |
                    (TxFIFO.Empty ? TFE : 0);
            case SSPCPSR:
                return ClockDivisor;
            case SSPIMSC:
                return _intEnable;
            case SSPRIS:
                return _intRaw;
            case SSPMIS:
                return IntStatus;
            case SSPDMACR:
                return _dmaControl;
            case SSPPERIPHID0:
                return 0x22;
            case SSPPERIPHID1:
                return 0x10;
            case SSPPERIPHID2:
                return 0x34;
            case SSPPERIPHID3:
                return 0x00;
            case SSPPCELLID0:
                return 0x0d;
            case SSPPCELLID1:
                return 0xf0;
            case SSPPCELLID2:
                return 0x05;
            case SSPPCELLID3:
                return 0xb1;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case SSPCR0:
                Control0 = bits;
                return;
            case SSPCR1:
                _control1 = bits;
                return;
            case SSPDR:
                if (!TxFIFO.Full)
                {
                    // decoded with respect to SSPCR0.DSS
                    TxFIFO.Push(bits & ((1u << DataBits) - 1));
                    DoTX();
                    FifosUpdated();
                }

                return;
            case SSPCPSR:
                ClockDivisor = bits & CPSDVSR_MASK;
                return;
            case SSPIMSC:
                _intEnable = bits;
                CheckInterrupts();
                return;
            case SSPDMACR:
                _dmaControl = bits;
                return;
            case SSPICR:
                _intRaw &= ~(bits & (SSPRTINTR | SSPRORINTR));
                CheckInterrupts();
                return;
            default:
                base.WriteUint32(offset, value);
                return;
        }
    }
}
