using System.Buffers.Binary;
using ChipSharp.Simulators.Renode.Peripherals;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// A memory of an STM32 platform (Renode's Memory.MappedMemory, which is not ported: the platforms' flash, SRAM and FSMC
/// bank, and the Black Pill's system memory), as the CPU, the DMA and the flash interfaces reach it: bytes that read 0
/// until written, kept in pages of 4 KB made at the first write of a byte other than 0, so that the Blue Pill's 512 MB of
/// flash and 256 MB of SRAM cost what the program uses; every width at any offset, aligned or not, little-endian; a reset
/// leaves it as it is (MappedMemory's Reset does not clear it); a range of bytes outside it is left alone (MappedMemory's
/// ReadBytes and WriteBytes). ChipSharp's own code.
/// </summary>
public sealed class Stm32Memory : IMemory
{
    private const int PageBits = 12;
    private const int PageSize = 1 << PageBits;
    private const int PageMask = PageSize - 1;

    private readonly byte[]?[] _pages;

    /// <summary>A memory of <paramref name="size"/> bytes, all 0.</summary>
    public Stm32Memory(long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        Size = size;
        _pages = new byte[]?[(size + PageSize - 1) >> PageBits];
    }

    /// <summary>How many bytes it holds.</summary>
    public long Size { get; }

    /// <summary>Nothing: a memory keeps its bytes through a reset.</summary>
    public void Reset()
    {
    }

    public byte ReadByte(long offset) => _pages[offset >> PageBits] is { } page ? page[offset & PageMask] : (byte)0;

    public void WriteByte(long offset, byte value)
    {
        var page = _pages[offset >> PageBits];
        if (page is null)
        {
            if (value == 0)
            {
                return;
            }

            page = _pages[offset >> PageBits] = new byte[PageSize];
        }

        page[offset & PageMask] = value;
    }

    public ushort ReadWord(long offset)
    {
        var at = (int)(offset & PageMask);
        if (at <= PageSize - 2)
        {
            return _pages[offset >> PageBits] is { } page ? BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(at)) : (ushort)0;
        }

        return (ushort)(ReadByte(offset) | ReadByte(offset + 1) << 8);
    }

    public void WriteWord(long offset, ushort value)
    {
        var at = (int)(offset & PageMask);
        if (at <= PageSize - 2 && Page(offset, value != 0) is { } page)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(page.AsSpan(at), value);
            return;
        }

        WriteByte(offset, (byte)value);
        WriteByte(offset + 1, (byte)(value >> 8));
    }

    public uint ReadDoubleWord(long offset)
    {
        var at = (int)(offset & PageMask);
        if (at <= PageSize - 4)
        {
            return _pages[offset >> PageBits] is { } page ? BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(at)) : 0u;
        }

        return ReadWord(offset) | (uint)ReadWord(offset + 2) << 16;
    }

    public void WriteDoubleWord(long offset, uint value)
    {
        var at = (int)(offset & PageMask);
        if (at <= PageSize - 4 && Page(offset, value != 0) is { } page)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(at), value);
            return;
        }

        WriteWord(offset, (ushort)value);
        WriteWord(offset + 2, (ushort)(value >> 16));
    }

    public ulong ReadQuadWord(long offset) => ReadDoubleWord(offset) | (ulong)ReadDoubleWord(offset + 4) << 32;

    public void WriteQuadWord(long offset, ulong value)
    {
        WriteDoubleWord(offset, (uint)value);
        WriteDoubleWord(offset + 4, (uint)(value >> 32));
    }

    public byte[] ReadBytes(long offset, int count, IPeripheral? context = null)
    {
        var result = new byte[count];
        if (offset >= 0 && offset <= Size - count)
        {
            for (var i = 0; i < count; i++)
            {
                result[i] = ReadByte(offset + i);
            }
        }

        return result;
    }

    public void WriteBytes(long offset, byte[] array, int startingIndex, int count, IPeripheral? context = null)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (offset < 0 || offset > Size - count)
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            WriteByte(offset + i, array[startingIndex + i]);
        }
    }

    // the page an offset is in; made when the write puts a byte other than 0 there, else null when it has none yet
    private byte[]? Page(long offset, bool make)
    {
        var index = offset >> PageBits;
        if (_pages[index] is { } page)
        {
            return page;
        }

        return make ? _pages[index] = new byte[PageSize] : null;
    }
}
