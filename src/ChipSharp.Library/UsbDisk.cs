namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.UsbDisk"/>: the lengths checked, and the blocks handed to the runtime
/// as their first byte. What the PC sends, the runtime has checked (chipsharp_usb_disk.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.UsbDisk))]
internal static class UsbDisk
{
    public static bool IsConnected => ChipRuntime.UsbDiskConnected();

    public static void Open(uint blockCount, bool writable)
    {
        if (blockCount == 0 || blockCount > int.MaxValue)
        {
            Runtime.ThrowValue("A USB disk has 1 to 2147483647 blocks.", "blockCount", (int)blockCount);
        }

        ChipRuntime.UsbDiskOpen((int)blockCount, writable);
    }

    public static void Close() => ChipRuntime.UsbDiskClose();

    public static UsbDiskRequest NextRequest(out uint block)
    {
        var request = ChipRuntime.UsbDiskRequest();
        block = request == 0 ? 0 : (uint)ChipRuntime.UsbDiskBlock();
        return (UsbDiskRequest)request;
    }

    public static bool TakeBlock(Span<byte> block)
    {
        CheckLength(block.Length);
        return ChipRuntime.UsbDiskTake(ref block[0]);
    }

    public static bool GiveBlock(ReadOnlySpan<byte> block)
    {
        CheckLength(block.Length);
        return ChipRuntime.UsbDiskGive(in block[0]);
    }

    public static void Complete(bool done) => ChipRuntime.UsbDiskComplete(done);

    private static void CheckLength(int length)
    {
        if (length != ChipSharp.Hardware.UsbDisk.BlockSize)
        {
            Runtime.ThrowValue("A block of a USB disk is 512 bytes.", "block", length);
        }
    }
}

/// <summary><see cref="ChipSharp.Hardware.UsbDiskRequest"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.UsbDiskRequest))]
internal enum UsbDiskRequest
{
    None = 0,
    Read = 1,
    Write = 2,
    Flush = 3,
    Eject = 4,
}
