namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.I2cTarget"/>: each span handed to the chip's runtime
/// (<see cref="ChipRuntime"/>) as a reference to its first byte and its length. Open's two the runtime keeps:
/// <c>chipsharp check</c> has seen that they are static (ChipSharp.Frontend's DeviceModeRules).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.I2cTarget))]
internal static class I2cTarget
{
    public static void Open(int bus, int sda, int scl, int address, Span<byte> received, Span<byte> reply)
    {
        byte none = 0; // an empty buffer: the runtime refuses it
        ChipRuntime.I2cTargetOpen(bus, sda, scl, address, ref received.IsEmpty ? ref none : ref received[0], received.Length,
            ref reply.IsEmpty ? ref none : ref reply[0], reply.Length);
    }

    public static int Read(int bus, Span<byte> data)
    {
        byte none = 0;
        return ChipRuntime.I2cTargetRead(bus, ref data.IsEmpty ? ref none : ref data[0], data.Length);
    }

    public static bool IsRequested(int bus) => ChipRuntime.I2cTargetRequested(bus);

    public static bool Reply(int bus, ReadOnlySpan<byte> data)
    {
        byte none = 0;
        return ChipRuntime.I2cTargetReply(bus, in data.IsEmpty ? ref none : ref data[0], data.Length);
    }

    public static void Close(int bus) => ChipRuntime.I2cTargetClose(bus);
}
