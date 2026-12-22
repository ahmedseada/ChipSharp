namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.SpiPeripheral"/>: each span handed to the chip's runtime
/// (<see cref="ChipRuntime"/>) as a reference to its first byte and its length. Open's two the runtime keeps:
/// <c>chipsharp check</c> has seen that they are static (ChipSharp.Frontend's DeviceModeRules).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.SpiPeripheral))]
internal static class SpiPeripheral
{
    public static void Open(int bus, int sck, int tx, int rx, int select, int mode, Span<byte> received, Span<byte> reply)
    {
        byte none = 0; // an empty buffer: the runtime refuses it
        ChipRuntime.SpiPeripheralOpen(bus, sck, tx, rx, select, mode, ref received.IsEmpty ? ref none : ref received[0],
            received.Length, ref reply.IsEmpty ? ref none : ref reply[0], reply.Length);
    }

    public static int Read(int bus, Span<byte> data)
    {
        byte none = 0;
        return ChipRuntime.SpiPeripheralRead(bus, ref data.IsEmpty ? ref none : ref data[0], data.Length);
    }

    public static bool Reply(int bus, ReadOnlySpan<byte> data)
    {
        byte none = 0;
        return ChipRuntime.SpiPeripheralReply(bus, in data.IsEmpty ? ref none : ref data[0], data.Length);
    }

    public static void Close(int bus) => ChipRuntime.SpiPeripheralClose(bus);
}
