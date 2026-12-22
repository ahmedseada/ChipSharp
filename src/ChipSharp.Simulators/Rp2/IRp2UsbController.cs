// ChipSharp's own (W6e P2): the seam between rp2040-sim's USB host (usb-host.mjs, ported in UsbHost.cs) and an RP2 chip's
// USB controller: rp2040js's RPUSBController (Rp2040/Usb.cs) implements it; rp2350js's will.

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// What the USB host (usb-host.mjs) uses of an RP2 chip's USB controller (rp2040js's RPUSBController; rp2350js's later):
/// the block's register writes (to see them after the block took them), its DPRAM writes (to see each before the block
/// takes it, and to put off a bulk IN buffer's), its callbacks, the bus reset and the SETUP packets it hands the device.
/// </summary>
public interface IRp2UsbController
{
    /// <summary>The harness's replacement of the block's writeUint32Atomic (null: the block's own), as usb-host.mjs assigns it.</summary>
    Action<uint, long, uint>? ReplacedWriteUint32Atomic { get; set; }

    /// <summary>The block's own writeUint32Atomic.</summary>
    void WriteUint32Atomic(uint offset, long value, uint atomicType);

    /// <summary>What the memory map calls after a write of the DPRAM (its offset, the word written); replaceable.</summary>
    Action<uint, uint> DPRAMUpdated { get; set; }

    /// <summary>The program enabled the controller in device mode.</summary>
    Action? OnUSBEnabled { get; set; }

    /// <summary>The program cleared SIE_STATUS's BUS_RESET.</summary>
    Action? OnResetReceived { get; set; }

    /// <summary>An IN packet the device sent: its endpoint and its bytes.</summary>
    Action<int, byte[]>? OnEndpointWrite { get; set; }

    /// <summary>The device made an OUT buffer AVAILABLE: its endpoint and its length.</summary>
    Action<int, int>? OnEndpointRead { get; set; }

    /// <summary>A bus reset: BUS_RESET some time later.</summary>
    void ResetDevice();

    /// <summary>A SETUP packet put in the DPRAM, with SETUP_REC set.</summary>
    void SendSetupPacket(byte[] setupPacket);
}
