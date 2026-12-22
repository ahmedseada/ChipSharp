// Stand-ins for rp2350js's I2C, SPI and USB controller (peripherals/i2c.ts, spi.ts, usb.ts), which W6e P5's W2 ports:
// only the constructors rp2350.ts calls (their signatures, and the SPI's DREQs that its constructor raises and lowers)
// and the member the chip calls (the USB controller's DPRAMUpdated), so that the chip builds with the PIO, DMA, PWM and
// ADC wired in. Each answers as an unimplemented block. W2 deletes this file when it merges its ports.

namespace ChipSharp.Simulators.Rp2350;

/// <summary>spi.ts's ISPIDMAChannels: the DREQs of an SPI's receive and transmit FIFOs.</summary>
public readonly record struct ISPIDMAChannels(int Rx, int Tx);

/// <summary>Stand-in for rp2350js's RPI2C (W2 ports it).</summary>
public sealed class RPI2C : BasePeripheral<IRPChip>
{
    public RPI2C(IRPChip rpchip, string name, int irq)
        : base(rpchip, name)
    {
        Irq = irq;
    }

    public int Irq { get; }
}

/// <summary>Stand-in for rp2350js's RPSPI (W2 ports it).</summary>
public sealed class RPSPI : BasePeripheral<IRPChip>
{
    public RPSPI(IRPChip rpchip, string name, int irq, ISPIDMAChannels dreq)
        : base(rpchip, name)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        Irq = irq;
        Dreq = dreq;
        // spi.ts's constructor: updateDMATx (its TX FIFO is not full) and updateDMARx (its RX FIFO is empty)
        rpchip.DmaSetDREQ(dreq.Tx);
        rpchip.DmaClearDREQ(dreq.Rx);
    }

    public int Irq { get; }

    public ISPIDMAChannels Dreq { get; }
}

/// <summary>Stand-in for rp2350js's RPUSBController (W2 ports it).</summary>
public sealed class RPUSBController : BasePeripheral<IRPChip>
{
    public RPUSBController(IRPChip rpchip, string name, int usbctrl_irq)
        : base(rpchip, name)
    {
        UsbctrlIrq = usbctrl_irq;
        DPRAMUpdated = (offset, value) => { };
    }

    public int UsbctrlIrq { get; }

    /// <summary>What the memory map calls after a write of the DPRAM (its offset, the word written).</summary>
    public Action<uint, uint> DPRAMUpdated { get; set; }
}
