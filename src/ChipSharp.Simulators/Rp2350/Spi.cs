// Ported to C# from c1570/rp2350js src/peripherals/spi.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// registers are kept as their 32 bits (uints: every use of them is a bitwise operator or a read); the FIFOs are
// Rp2040.FIFO (rp2350js's utils/fifo.ts differs from rp2040js's only in keeping its capacity apart from the buffer's
// length, which are the same); the ISPIDMAChannels interface is a record struct of its two channels; onTransmit is an
// Action property (the value a uint), set to its default in the constructor, and completeTransmit takes a uint;
// transferState (the save state) is not ported; the class implements Rp2.IRp2Spi (what rp2040-sim's devices/buses.mjs
// uses of it, the seam Rp2/Rp2Buses.cs is built on). Hooks for the harness: control0 and clockDivisor, private in the
// TypeScript, are readable (buses.mjs reads them for the bus's mode and clock); for rp2040-sim's device-mode.mjs, busy,
// control0, control1, dmaControl, clockDivisor, intRaw and intEnable are readable and settable and fifosUpdated is
// public. Nothing else.
//
// The class is Rp2040.RPSPI's port (rp2040js v1.4.1's spi.ts) but for two getters, which rp2350js has right and rp2040js
// v1.4.1 wrong: masterMode reads MS from SSPCR1, and spiMode gives 2 for CPOL 1, CPHA 0 and 3 for CPOL 1, CPHA 1.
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

using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>An SPI block's two DMA request lines, receive and transmit.</summary>
public readonly record struct ISPIDMAChannels(int Rx, int Tx);

/// <summary>
/// rp2350js's SPI (an Arm PL022): each frame the program writes goes to <see cref="OnTransmit"/> as the bus is free, and
/// the frame <see cref="CompleteTransmit"/> is given back goes into the receive FIFO.
/// </summary>
public sealed class RPSPI : BasePeripheral<IRPChip>, Rp2.IRp2Spi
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

    public RPSPI(IRPChip rpchip, string name, int irq, ISPIDMAChannels dreq)
        : base(rpchip, name)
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

    /// <summary>rp2350js's private busy: a frame is out; settable here for device-mode.mjs's reset.</summary>
    public bool Busy { get; set; }

    /// <summary>SSPCR0 as written: rp2350js's private control0, readable here for the harness, settable for device-mode.mjs.</summary>
    public uint Control0 { get; set; }

    /// <summary>SSPCR1 as written: rp2350js's private control1, readable and settable here for device-mode.mjs.</summary>
    public uint Control1 { get; set; }

    /// <summary>SSPDMACR as written: rp2350js's private dmaControl, settable here for device-mode.mjs's reset.</summary>
    public uint DmaControl { get; set; }

    /// <summary>SSPCPSR's CPSDVSR: rp2350js's private clockDivisor, readable here for the harness, settable for device-mode.mjs.</summary>
    public uint ClockDivisor { get; set; }

    /// <summary>SSPRIS: rp2350js's private intRaw, readable and settable here for device-mode.mjs.</summary>
    public uint IntRaw { get; set; }

    /// <summary>SSPIMSC: rp2350js's private intEnable, settable here for device-mode.mjs's reset.</summary>
    public uint IntEnable { get; set; }

    public uint IntStatus => IntRaw & IntEnable;

    public bool Enabled => (Control1 & SSE) != 0;

    /** Data size in bits: 4 to 16 bits */
    public int DataBits => (int)((Control0 >> DSS_SHIFT) & DSS_MASK) + 1;

    public bool MasterMode => (Control1 & MS) == 0;

    public int SpiMode
    {
        get
        {
            var cpol = Control0 & SPO;
            var cpha = Control0 & SPH;
            return cpol != 0 ? (cpha != 0 ? 3 : 2) : cpha != 0 ? 1 : 0;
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
            return Rpchip.ClkPeri / (ClockDivisor * (1 + scr));
        }
    }

    private void UpdateDMATx()
    {
        if (TxFIFO.Full)
        {
            Rpchip.DmaClearDREQ(Dreq.Tx);
        }
        else
        {
            Rpchip.DmaSetDREQ(Dreq.Tx);
        }
    }

    private void UpdateDMARx()
    {
        if (RxFIFO.Empty)
        {
            Rpchip.DmaClearDREQ(Dreq.Rx);
        }
        else
        {
            Rpchip.DmaSetDREQ(Dreq.Rx);
        }
    }

    private void DoTX()
    {
        if (!Busy && !TxFIFO.Empty)
        {
            var value = TxFIFO.Pull();
            Busy = true;
            OnTransmit(value);
            FifosUpdated();
        }
    }

    public void CompleteTransmit(uint rxValue)
    {
        Busy = false;
        if (!RxFIFO.Full)
        {
            RxFIFO.Push(rxValue);
        }
        else
        {
            IntRaw |= SSPRORINTR;
        }

        FifosUpdated();
        DoTX();
    }

    public void CheckInterrupts()
    {
        Rpchip.SetInterrupt(Irq, IntStatus != 0);
    }

    /// <summary>rp2350js's private fifosUpdated: the interrupts and DREQs after a FIFO changed; public here for device-mode.mjs.</summary>
    public void FifosUpdated()
    {
        var prevStatus = IntStatus;
        if (TxFIFO.ItemCount <= TxFIFO.Size / 2.0)
        {
            IntRaw |= SSPTXINTR;
        }
        else
        {
            IntRaw &= ~SSPTXINTR;
        }

        if (RxFIFO.ItemCount >= RxFIFO.Size / 2.0)
        {
            IntRaw |= SSPRXINTR;
        }
        else
        {
            IntRaw &= ~SSPRXINTR;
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
                return Control1;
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
                    (Busy || !TxFIFO.Empty ? BSY : 0) |
                    (RxFIFO.Full ? RFF : 0) |
                    (!RxFIFO.Empty ? RNE : 0) |
                    (!TxFIFO.Full ? TNF : 0) |
                    (TxFIFO.Empty ? TFE : 0);
            case SSPCPSR:
                return ClockDivisor;
            case SSPIMSC:
                return IntEnable;
            case SSPRIS:
                return IntRaw;
            case SSPMIS:
                return IntStatus;
            case SSPDMACR:
                return DmaControl;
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
                Control1 = bits;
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
                IntEnable = bits;
                CheckInterrupts();
                return;
            case SSPDMACR:
                DmaControl = bits;
                return;
            case SSPICR:
                IntRaw &= ~(bits & (SSPRTINTR | SSPRORINTR));
                CheckInterrupts();
                return;
            default:
                base.WriteUint32(offset, value);
                return;
        }
    }
}
