namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Spi"/>: each span handed to the chip's runtime
/// (<see cref="ChipRuntime"/>) as a reference to its first byte and its length (an empty one as a reference to a local
/// and 0). Frames of other sizes than bytes are packed by <see cref="SpiFrames"/> into a buffer on the stack, 16 at a time,
/// and handed to the same functions.
/// </summary>
/// <remarks>
/// 16 frames of any size are whole bytes, two for each of a frame's bits, so every 16 begin and end at a byte, and the spare
/// bits are those of the frames that are left: they go last when the spare bits do, and first when the spare bits come first.
/// </remarks>
[Substitute(typeof(ChipSharp.Hardware.Spi))]
internal static class Spi
{
    public static void Open(int bus, int sck, int tx, int rx, int frequency, int mode) =>
        ChipRuntime.SpiOpen(bus, sck, tx, rx, frequency, mode);

    public static void Write(int bus, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.SpiWrite(bus, in none, 0);
        }
        else
        {
            ChipRuntime.SpiWrite(bus, in data[0], data.Length);
        }
    }

    public static void Read(int bus, Span<byte> data)
    {
        if (data.IsEmpty)
        {
            byte none = 0;
            ChipRuntime.SpiRead(bus, ref none, 0);
        }
        else
        {
            ChipRuntime.SpiRead(bus, ref data[0], data.Length);
        }
    }

    public static void Transfer(int bus, ReadOnlySpan<byte> write, Span<byte> read)
    {
        byte none = 0;
        if (write.IsEmpty && read.IsEmpty)
        {
            ChipRuntime.SpiTransfer(bus, in none, 0, ref none, 0);
        }
        else if (write.IsEmpty)
        {
            ChipRuntime.SpiTransfer(bus, in none, 0, ref read[0], read.Length);
        }
        else if (read.IsEmpty)
        {
            ChipRuntime.SpiTransfer(bus, in write[0], write.Length, ref none, 0);
        }
        else
        {
            ChipRuntime.SpiTransfer(bus, in write[0], write.Length, ref read[0], read.Length);
        }
    }

    public static void WriteByte(int bus, byte value) => ChipRuntime.SpiWrite(bus, in value, 1);

    public static int ReadByte(int bus)
    {
        byte value = 0;
        ChipRuntime.SpiRead(bus, ref value, 1);
        return value;
    }

    public static int TransferByte(int bus, byte value)
    {
        byte received = 0;
        ChipRuntime.SpiTransfer(bus, in value, 1, ref received, 1);
        return received;
    }

    public static void WriteFrames(int bus, int bits, ReadOnlySpan<ushort> frames) =>
        WriteFrames(bus, bits, frames, SpareBits.Last);

    public static void WriteFrames(int bus, int bits, ReadOnlySpan<ushort> frames, SpareBits spare)
    {
        Span<byte> bytes = stackalloc byte[2 * Chunk];
        do
        {
            // (with no frames too: the size and the bus are checked, and nothing is sent)
            var now = Next(frames.Length, spare);
            Write(bus, bytes[..SpiFrames.Pack(bits, frames[..now], bytes, spare)]);
            frames = frames[now..];
        }
        while (frames.Length != 0);
    }

    public static void TransferFrames(int bus, int bits, ReadOnlySpan<ushort> write, Span<ushort> read, SpareBits spare)
    {
        if (write.Length != read.Length)
        {
            Runtime.Throw("System.ArgumentException", "Spi.TransferFrames receives a frame for each frame it sends: write and " +
                "read must be as long as each other.", "read");
        }

        Span<byte> bytes = stackalloc byte[2 * Chunk];
        do
        {
            var now = Next(write.Length, spare);
            var sent = bytes[..SpiFrames.Pack(bits, write[..now], bytes, spare)];
            Transfer(bus, sent, sent);
            SpiFrames.Unpack(bits, bytes, read[..now], spare);
            write = write[now..];
            read = read[now..];
        }
        while (write.Length != 0);
    }

    /// <summary>How many of <paramref name="left"/> frames go next: 16, or those that are left beside the sixteens.</summary>
    private static int Next(int left, SpareBits spare)
    {
        var odd = left & (Chunk - 1);
        return left >= Chunk && (odd == 0 || spare != SpareBits.First) ? Chunk : odd;
    }

    private const int Chunk = 16;
}
