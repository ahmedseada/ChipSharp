namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Storage"/>: the arguments checked here, the same way on every chip
/// (an offset or length below 0, a range past the area's end, a Write or an Erase not in whole units of its size stop
/// the program with an ArgumentOutOfRangeException, which needs no heap to say), then the runtime's functions (on the
/// RP2040, rp2040_storage.c), the bytes handed over as their first byte and their length. An empty span or a length of
/// 0 does nothing and gives true. Every size is a power of two, so a multiple is a test of the low bits.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Storage))]
internal static class Storage
{
    public static int Size => ChipRuntime.StorageSize();

    public static int EraseSize => ChipRuntime.StorageEraseSize();

    public static int WriteSize => ChipRuntime.StorageWriteSize();

    public static bool Read(int offset, Span<byte> buffer)
    {
        CheckRange(offset, buffer.Length);
        return buffer.IsEmpty || ChipRuntime.StorageRead(offset, ref buffer[0], buffer.Length);
    }

    public static bool Write(int offset, ReadOnlySpan<byte> data)
    {
        CheckRange(offset, data.Length);
        var unit = ChipRuntime.StorageWriteSize() - 1;
        if ((offset & unit) != 0)
        {
            Runtime.ThrowValue("Storage.Write takes whole write units: the offset must be a multiple of Storage.WriteSize.",
                "offset", offset);
        }

        if ((data.Length & unit) != 0)
        {
            Runtime.ThrowValue("Storage.Write takes whole write units: the length must be a multiple of Storage.WriteSize.",
                "data", data.Length);
        }

        return data.IsEmpty || ChipRuntime.StorageWrite(offset, in data[0], data.Length);
    }

    public static bool Erase(int offset, int length)
    {
        if (length < 0)
        {
            Runtime.ThrowValue("The length to erase must not be negative.", "length", length);
        }

        CheckRange(offset, length);
        var unit = ChipRuntime.StorageEraseSize() - 1;
        if ((offset & unit) != 0)
        {
            Runtime.ThrowValue("Storage.Erase takes whole erase units: the offset must be a multiple of Storage.EraseSize.",
                "offset", offset);
        }

        if ((length & unit) != 0)
        {
            Runtime.ThrowValue("Storage.Erase takes whole erase units: the length must be a multiple of Storage.EraseSize.",
                "length", length);
        }

        return length == 0 || ChipRuntime.StorageErase(offset, length);
    }

    /// <summary>
    /// Stops the program when <paramref name="offset"/> is outside the area (0 to its size, the end included for 0
    /// bytes), or when <paramref name="length"/> bytes from it run past its end.
    /// </summary>
    private static void CheckRange(int offset, int length)
    {
        var size = ChipRuntime.StorageSize();
        if (offset < 0 || offset > size)
        {
            Runtime.ThrowValue("The offset must be inside the storage area: 0 to Storage.Size.", "offset", offset);
        }

        if (length > size - offset)
        {
            Runtime.ThrowValue("The range runs past the end of the storage area (Storage.Size bytes from offset 0).",
                "length", length);
        }
    }
}
