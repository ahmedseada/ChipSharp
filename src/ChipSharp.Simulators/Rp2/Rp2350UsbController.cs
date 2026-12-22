// ChipSharp's own (W6e P5): rp2350js's USB controller (Rp2350/Usb.cs) on the shared USB host's seam
// (IRp2UsbController), as rp2350-sim's run.mjs hands mcu.usbCtrl to rp2040-sim's usb-host.mjs.

using Rp2350Usb = ChipSharp.Simulators.Rp2350.RPUSBController;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// rp2350js's RPUSBController as the USB host (UsbHost.cs) takes a controller. All but one member are the block's own;
/// <see cref="OnEndpointWrite"/> is not: rp2350js hands an IN packet over as a reused 1024-byte slot and its length,
/// which usb-host.mjs cuts to that length (buffer.subarray(0, length)), and so does this, before the host sees it.
/// </summary>
public sealed class Rp2350UsbController(Rp2350Usb usb) : IRp2UsbController
{
    private Action<int, byte[]>? _onEndpointWrite;

    /// <summary>The block itself, for what the host's seam does not carry (endpointReadDone: the runner's deliver).</summary>
    public Rp2350Usb Block { get; } = usb ?? throw new ArgumentNullException(nameof(usb));

    public Action<uint, long, uint>? ReplacedWriteUint32Atomic
    {
        get => Block.ReplacedWriteUint32Atomic;
        set => Block.ReplacedWriteUint32Atomic = value;
    }

    public void WriteUint32Atomic(uint offset, long value, uint atomicType) => Block.WriteUint32Atomic(offset, value, atomicType);

    public Action<uint, uint> DPRAMUpdated
    {
        get => Block.DPRAMUpdated;
        set => Block.DPRAMUpdated = value;
    }

    public Action? OnUSBEnabled
    {
        get => Block.OnUSBEnabled;
        set => Block.OnUSBEnabled = value;
    }

    public Action? OnResetReceived
    {
        get => Block.OnResetReceived;
        set => Block.OnResetReceived = value;
    }

    public Action<int, byte[]>? OnEndpointWrite
    {
        get => _onEndpointWrite;
        set
        {
            _onEndpointWrite = value;
            Block.OnEndpointWrite = value is null ? null : (endpoint, buffer, length) => value(endpoint, buffer[..length]);
        }
    }

    public Action<int, int>? OnEndpointRead
    {
        get => Block.OnEndpointRead;
        set => Block.OnEndpointRead = value;
    }

    public void ResetDevice() => Block.ResetDevice();

    public void SendSetupPacket(byte[] setupPacket) => Block.SendSetupPacket(setupPacket);
}
