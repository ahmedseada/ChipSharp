using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;

namespace RenodeDiff;

/// <summary>
/// The memories of the platforms (Renode's Memory.MappedMemory, whose port is not in src/), as the differentials need
/// them: bytes that read 0 until written, kept in pages so that the Blue Pill's 512 MB of flash costs nothing, every
/// width answered, unchanged by a reset (MappedMemory's Reset does not clear it), and a range outside the memory logged
/// and left alone (MappedMemory's WriteBytes and ReadBytes).
/// </summary>
internal sealed class SparseMemory(long size) : IMemory
{
    private const int PageBits = 12;
    private readonly Dictionary<long, byte[]> _pages = [];

    public long Size { get; } = size;

    public void Reset()
    {
    }

    public byte ReadByte(long offset) => _pages.TryGetValue(offset >> PageBits, out var page) ? page[offset & ((1 << PageBits) - 1)] : (byte)0;

    public void WriteByte(long offset, byte value)
    {
        if (!_pages.TryGetValue(offset >> PageBits, out var page))
        {
            if (value == 0)
            {
                return;
            }

            page = _pages[offset >> PageBits] = new byte[1 << PageBits];
        }

        page[offset & ((1 << PageBits) - 1)] = value;
    }

    public ushort ReadWord(long offset) => (ushort)(ReadByte(offset) | ReadByte(offset + 1) << 8);

    public void WriteWord(long offset, ushort value)
    {
        WriteByte(offset, (byte)value);
        WriteByte(offset + 1, (byte)(value >> 8));
    }

    public uint ReadDoubleWord(long offset) => ReadWord(offset) | (uint)ReadWord(offset + 2) << 16;

    public void WriteDoubleWord(long offset, uint value)
    {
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
        if (offset < 0 || offset > Size - count)
        {
            this.Log(LogLevel.Error, "Tried to read {0} bytes at offset 0x{1:X} outside the range of the peripheral 0x0 - 0x{2:X}", count, offset, Size);
            return result;
        }

        for (var i = 0; i < count; i++)
        {
            result[i] = ReadByte(offset + i);
        }

        return result;
    }

    public void WriteBytes(long offset, byte[] array, int startingIndex, int count, IPeripheral? context = null)
    {
        if (offset < 0 || offset > Size - count)
        {
            this.Log(LogLevel.Error, "Tried to write {0} bytes at offset 0x{1:X} outside the range of the peripheral 0x0 - 0x{2:X}", count, offset, Size);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            WriteByte(offset + i, array[startingIndex + i]);
        }
    }
}
