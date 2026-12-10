using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The chip's own storage area (ChipSharp.Hardware's <see cref="Storage"/>) as a device of 512-byte blocks
/// (<see cref="IBlockDevice"/>), for <see cref="Fat{TDevice}"/>: a FAT volume in the flash the program leaves free. Make
/// one with the number of blocks the volume has, give it to <see cref="Fat{TDevice}"/>, and <see cref="Flush"/> it after
/// the volume's own flush, as <see cref="W25qBlocks"/>:
/// <code>
/// var blocks = new StorageBlocks(blocks: 1024);      // 512 KB of the area
/// Span&lt;byte&gt; sector = stackalloc byte[512];
/// var disk = new Fat&lt;StorageBlocks&gt;(blocks, sector);
/// if (disk.Mount() &amp;&amp; disk.Append("LOG.TXT", out var log))
/// {
///     disk.Write(ref log, "hello\r\n"u8);
///     disk.Close(ref log);
///     blocks.Flush();
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Where: the volume is the last <c>blocks</c> blocks of the area before the end that <see cref="Settings"/> keeps (its
/// two units), so both can be used, and a bigger program flashed later leaves the volume where it is as long as the area
/// still holds it (a bigger program takes the area's start). <see cref="BlockCount"/> is 0 when the area does not have room
/// for them, or when its erase unit is bigger than 4 KB (the STM32F411's and the H743's 128 KB sectors: no buffer that
/// big) or 1 byte (an EEPROM, too small for a volume).
/// </para>
/// <para>
/// How: as <see cref="W25qBlocks"/>, a buffer of one erase unit (4 KB on the RP2040, the RP2350, the ESP32s and the
/// nRF52840, 1 KB on the Blue Pill; a static field of 4 KB, so not for the AVRs nor the CH32V003, whose RAM is smaller):
/// a block written is put in its unit, read into the buffer, and the unit is erased and written back when a block of
/// another unit is written or <see cref="Flush"/> is called, then read back. FAT on flash has no wear levelling: for
/// files written now and then. The volume is made on a PC (mkfs.fat) and written to the area by a program of the chip's,
/// or by <see cref="Fat{TDevice}"/> itself where it can make one.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program: a block past the end or a span that is not 512 bytes make the methods
/// say false; a memory that fails makes them say false and keeps the changes in the buffer for a later
/// <see cref="Flush"/>. Its logic is <see cref="StorageBlocksCore{TArea}"/>, which runs on .NET over a model of an area in
/// the tests.
/// </para>
/// </remarks>
public struct StorageBlocks : IBlockDevice
{
    private StorageBlocksCore<StorageArea> _core;

    /// <summary>The last <paramref name="blocks"/> blocks of the area before Settings' units, as a device.</summary>
    public StorageBlocks(uint blocks) => _core = new StorageBlocksCore<StorageArea>(default, blocks);

    /// <inheritdoc cref="StorageBlocksCore{TArea}.BlockCount"/>
    public readonly uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="StorageBlocksCore{TArea}.ReadBlock"/>
    public readonly bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="StorageBlocksCore{TArea}.WriteBlock"/>
    public readonly bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);

    /// <inheritdoc cref="StorageBlocksCore{TArea}.Flush"/>
    public readonly bool Flush() => _core.Flush();
}

/// <summary>
/// The logic of <see cref="StorageBlocks"/> over any <see cref="IStorageArea"/>: where the volume is, the buffer of one
/// erase unit, the erase and write back of a unit and the check after it. The buffer and what it holds are static
/// fields, one set for each area type, shared by every copy (as <see cref="W25qBlocksCore{TDevice}"/>'s).
/// </summary>
public struct StorageBlocksCore<TArea> : IBlockDevice where TArea : struct, IStorageArea
{
    private const int BlockSize = 512;
    private const int Largest = 4096;

    private static byte[] _buffer = new byte[Largest];
    private static int _unit = -1;                  // the offset of the unit held; -1: nothing held
    private static bool _dirty;

    private readonly TArea _area;
    private readonly int _first;                    // the offset of block 0 in the area
    private readonly uint _blocks;

    /// <summary>
    /// The last <paramref name="blocks"/> blocks of <paramref name="area"/> before the end that Settings keeps, from the
    /// start of a unit (an erase unit, or 512 bytes where those are smaller); none when they do not fit, or when the
    /// area's erase unit is 1 byte (an EEPROM) or more than 4 KB.
    /// </summary>
    public StorageBlocksCore(TArea area, uint blocks)
    {
        _area = area;
        var erase = area.EraseSize;
        var unit = erase < BlockSize ? BlockSize : erase;
        var end = area.Size - new SettingsCore<TArea>(area).Bytes;
        var bytes = (long)blocks * BlockSize;
        var fits = erase > 1 && erase <= Largest && blocks > 0 && bytes <= end;
        // the volume starts on a unit, so each unit holds blocks of the volume alone
        _first = fits ? (int)((end - bytes) / unit * unit) : 0;
        _blocks = fits ? blocks : 0;
    }

    /// <summary>How many blocks of 512 bytes the volume has: those it was made with, or 0 when they did not fit.</summary>
    public readonly uint BlockCount => _blocks;

    /// <summary>
    /// Reads block <paramref name="block"/> into <paramref name="data"/>, 512 bytes: from the buffer when it holds the
    /// block's unit, with what was written to it, else from the area.
    /// </summary>
    public readonly bool ReadBlock(uint block, Span<byte> data)
    {
        if (!Fits(block, data.Length))
        {
            return false;
        }

        var offset = _first + (int)block * BlockSize;
        var unit = UnitOf(offset);
        if (_unit == unit)
        {
            _buffer.AsSpan(offset - unit, BlockSize).CopyTo(data);
            return true;
        }

        return _area.Read(offset, data);
    }

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, to block <paramref name="block"/>, in the buffer: when it held another
    /// unit, that one is written back first (<see cref="Flush"/>) and the block's unit read into it.
    /// </summary>
    public readonly bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        if (!Fits(block, data.Length))
        {
            return false;
        }

        var offset = _first + (int)block * BlockSize;
        var unit = UnitOf(offset);
        var erase = Erase;
        if (_unit != unit)
        {
            if (!Flush())
            {
                return false;
            }

            _unit = -1;
            for (var at = 0; at < erase; at += BlockSize < erase ? BlockSize : erase)
            {
                var count = BlockSize < erase ? BlockSize : erase;
                if (!_area.Read(unit + at, _buffer.AsSpan(at, count)))
                {
                    return false;
                }
            }

            _unit = unit;
        }

        var place = _buffer.AsSpan(offset - unit, BlockSize);
        if (!place.SequenceEqual(data))
        {
            data.CopyTo(place);
            _dirty = true;
        }

        return true;
    }

    /// <summary>
    /// Writes the unit the buffer holds back to the area, when it has changes: erased, its write units that are not all
    /// 0xFF written, then read back. True when the area has it (or there was nothing to write).
    /// </summary>
    public readonly bool Flush()
    {
        if (!_dirty || _unit < 0)
        {
            return true;
        }

        var erase = Erase;
        if (!_area.Erase(_unit, erase))
        {
            return false;
        }

        var piece = BlockSize < erase ? BlockSize : erase;
        for (var at = 0; at < erase; at += piece)
        {
            var bytes = _buffer.AsSpan(at, piece);
            if (!Erased(bytes) && !_area.Write(_unit + at, bytes))
            {
                return false;
            }
        }

        _dirty = false;
        return true;
    }

    /// <summary>The bytes of the buffer a unit takes: the area's erase unit, or a block where a unit is smaller.</summary>
    private readonly int Erase => _area.EraseSize < BlockSize ? BlockSize : _area.EraseSize;

    /// <summary>The offset of the unit (of <see cref="Erase"/> bytes) that holds <paramref name="offset"/>.</summary>
    private readonly int UnitOf(int offset) => offset / Erase * Erase;

    private readonly bool Fits(uint block, int length) => length == BlockSize && block < _blocks;

    private static bool Erased(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != 0xFF)
            {
                return false;
            }
        }

        return true;
    }
}
