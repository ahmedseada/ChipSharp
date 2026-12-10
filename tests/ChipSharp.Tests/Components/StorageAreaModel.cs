using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A storage area on .NET, as ChipSharp.Hardware's Storage behaves on a chip: flash (a write only to bytes that read
/// 0xFF, whole write units, an erase of whole units to 0xFF) or an EEPROM (any byte at any time, an erase unit of 1, a
/// fresh one reading 0x00 as the STM8S103's does). It counts erases and writes, and can stop after a number of writes as a
/// power cut would: the write that is cut leaves only its first half written, and every later one fails.
/// </summary>
internal sealed class StorageAreaModel(int size, int eraseSize, int writeSize, bool eeprom = false)
{
    public byte[] Memory { get; } = Enumerable.Repeat(eeprom ? (byte)0x00 : (byte)0xFF, size).ToArray();

    public int EraseSize { get; } = eraseSize;

    public int WriteSize { get; } = writeSize;

    public int Erases { get; private set; }

    public int Writes { get; private set; }

    /// <summary>Writes left before the power cut; null for none.</summary>
    public int? WritesLeft { get; set; }

    public bool Read(int offset, Span<byte> buffer)
    {
        Assert.InRange(offset, 0, Memory.Length - buffer.Length);
        Memory.AsSpan(offset, buffer.Length).CopyTo(buffer);
        return true;
    }

    public bool Write(int offset, ReadOnlySpan<byte> data)
    {
        Assert.InRange(offset, 0, Memory.Length - data.Length);
        Assert.Equal(0, offset % WriteSize);
        Assert.Equal(0, data.Length % WriteSize);
        if (WritesLeft is 0)
        {
            return false;
        }

        var cut = WritesLeft is 1;
        WritesLeft--;
        Writes++;
        var target = Memory.AsSpan(offset, data.Length);
        if (EraseSize > 1 && target.IndexOfAnyExcept((byte)0xFF) >= 0)
        {
            return false; // Storage writes nothing over bytes that are not erased
        }

        var count = cut ? data.Length / 2 : data.Length;
        data[..count].CopyTo(target);
        if (cut)
        {
            WritesLeft = 0;
            return false;
        }

        return true;
    }

    public bool Erase(int offset, int length)
    {
        Assert.Equal(0, offset % EraseSize);
        Assert.Equal(0, length % EraseSize);
        if (WritesLeft is 0)
        {
            return false;
        }

        Erases += EraseSize > 1 ? length / EraseSize : 1;
        Memory.AsSpan(offset, length).Fill(0xFF);
        return true;
    }
}

/// <summary>A <see cref="StorageAreaModel"/> as the struct the Components take.</summary>
internal readonly struct FakeArea(StorageAreaModel model) : IStorageArea
{
    public int Size => model.Memory.Length;

    public int EraseSize => model.EraseSize;

    public int WriteSize => model.WriteSize;

    public bool Read(int offset, Span<byte> buffer) => model.Read(offset, buffer);

    public bool Write(int offset, ReadOnlySpan<byte> data) => model.Write(offset, data);

    public bool Erase(int offset, int length) => model.Erase(offset, length);
}
