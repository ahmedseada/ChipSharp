namespace ChipSharp.Components;

/// <summary>
/// A <see cref="W25q"/> flash as a device of 512-byte blocks (<see cref="IBlockDevice"/>), for <see cref="Fat{TDevice}"/>:
/// a FAT16 volume on the flash, its files read and written by their path. Make one over an opened flash, give it to
/// <see cref="Fat{TDevice}"/>, and <see cref="Flush"/> it after the volume's own flush:
/// <code>
/// var flash = new W25q(bus: 0, cs: 17);
/// if (flash.Open())
/// {
///     var blocks = new W25qBlocks(flash);            // 8192 blocks on a W25Q32
///     Span&lt;byte&gt; sector = stackalloc byte[512];
///     var disk = new Fat&lt;W25qBlocks&gt;(blocks, sector);
///     if (disk.Mount() &amp;&amp; disk.Append("LOG.TXT", out var log))
///     {
///         disk.Write(ref log, "hello\r\n"u8);
///         disk.Close(ref log);                       // the data, its size and the FAT to the blocks
///         blocks.Flush();                            // and the last sector held in RAM to the flash
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// RAM: it needs about 4 KB of RAM, a sector's buffer of 4096 bytes, so it suits the RP2040, the ESP32s or an STM32, not
/// the Uno (2 KB in all). The buffer is a static field, one for the whole program (ChipSharp has no array in a struct's
/// field without a heap), so it costs those 4 KB whether a program makes one of these or several.
/// </para>
/// <para>
/// Wear: FAT on bare NOR flash has no wear levelling. The sectors that hold the FAT table are written each time a file
/// grows by a cluster, and wear out first, rated at about 100,000 erases a sector (the datasheets' features); so it is
/// for occasional writes (settings, a log written now and then), not a constant log. Each new cluster costs an erase of
/// its data's sector and one of the FAT's sector for each FAT (the volume writes the FAT between the data's blocks): a
/// volume made with one FAT (<c>mkfs.fat -f 1</c>) saves one of those, larger clusters make new ones rarer.
/// </para>
/// <para>
/// Why a buffer: the flash erases 4 KB sectors (Sector Erase, 20h) and programs only erased bytes, but a block is 512
/// bytes. So a block written is read, modified and written back as its whole sector: the sector read into the buffer,
/// the block put in it, then the sector erased and programmed a page (256 bytes) at a time, a page all FFh skipped as the
/// erase left it, and read back to check, as the flash does not say that it refused a program or an erase of a protected
/// area. Writes to the same sector are put together: the buffer keeps the sector and its changes until a block of
/// another sector is written or <see cref="Flush"/> is called, so a cluster written as several blocks in a row (FAT
/// writes it so) costs one erase. A block written as it already is changes nothing. A block read comes from the buffer
/// when its sector is there (with the changes not yet written), else straight from the flash (Fast Read, 0Bh), and does
/// not move the buffer, so reads between writes cost no erase.
/// </para>
/// <para>
/// Flush: <see cref="IBlockDevice"/> and <see cref="Fat{TDevice}"/> have no flush of the device's own
/// (<see cref="Fat{TDevice}.Flush()"/> writes the volume's buffer to the blocks), so after the volume's
/// <see cref="Fat{TDevice}.Close"/> or flush, call this one's <see cref="Flush"/>, or the last sector written stays in
/// RAM and is lost when the power goes. Every copy of it shares the buffer and what it holds (the volume keeps a copy of
/// the device it was given), so the program's own variable flushes what the volume wrote. Several over several flashes
/// share the one buffer too: a write to another's sector flushes the sector it held first.
/// </para>
/// <para>
/// The volume: FAT16 or FAT32 as <see cref="Fat{TDevice}"/> reads them, which a PC makes (<c>mkfs.fat -C -F 16 -S 512
/// -s 1 -f 1 flash.img 4096</c> for a W25Q32's 4096 KB) and something writes to the chip: a flash programmer, or a
/// program of the chip's own over <see cref="W25q.Program"/>. FAT16 needs 4085 clusters at least, so the W25Q32 (4 MB)
/// and larger: a W25Q16's 2 MB leaves fewer than 4085 clusters of 512 bytes, which is FAT12, which
/// <see cref="Fat{TDevice}"/> does not mount.
/// </para>
/// <para>
/// A struct of 12 bytes (the flash's 8 and a number that ties its copies to the buffer) besides the buffer, and no heap.
/// Nothing allocates and nothing stops the program: a block past the end, a span that is not 512 bytes, a flash that was
/// not open when it was made or one made with <c>default</c> make the methods say false; a flash that fails (a timeout,
/// a protected area, a sector that does not read back as written) makes them say false and keeps the changes in the
/// buffer, so a later <see cref="Flush"/> can try again. A block write that moves the buffer to another sector waits for
/// an erase (45 ms, at most 400) and 16 pages (3 ms each at most), so an interrupt handler cannot call it.
/// </para>
/// <para>
/// How it is tested so far: the logic is <see cref="W25qBlocksCore{TDevice}"/>, which runs on .NET over a model of the
/// chip in the test project: <see cref="Fat{TDevice}"/> mounts an mkfs.fat volume put on the model, reads each file of it
/// to the byte, writes files that read back after a remount; eight blocks of a sector cost one erase, a read between
/// writes none, the same block twice none; copies share what is held; a protected chip makes the flush say false and a
/// later one, unprotected, succeed. A PC test checks and lowers it in a program with <see cref="Fat{TDevice}"/>, for the
/// Pico (no heap, the buffer a static array). And on the simulated Pico, under <see cref="Fat{TDevice}"/> on the
/// simulators' W25Q32 model holding an mkfs.fat volume: a file read, an AS5600's angle appended to a log, the flash's
/// bytes whole after the run. A board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="W25q"/>: ChipSharp compiles what a program calls of it with the program, and nothing of it
/// (nor the buffer) into one that does not. On .NET itself a <see cref="W25q"/> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct W25qBlocks : IBlockDevice
{
    private W25qBlocksCore<SpiDevice> _core;

    /// <summary>
    /// The blocks of <paramref name="flash"/>, which <see cref="W25q.Open"/> has opened (a copy of it is kept: open it
    /// first). Nothing is read until a block is.
    /// </summary>
    public W25qBlocks(W25q flash) => _core = new W25qBlocksCore<SpiDevice>(flash.Core);

    /// <inheritdoc cref="W25qBlocksCore{TDevice}.BlockCount"/>
    public readonly uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="W25qBlocksCore{TDevice}.ReadBlock"/>
    public readonly bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="W25qBlocksCore{TDevice}.WriteBlock"/>
    public readonly bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);

    /// <inheritdoc cref="W25qBlocksCore{TDevice}.Flush"/>
    public readonly bool Flush() => _core.Flush();
}

/// <summary>
/// The logic of <see cref="W25qBlocks"/> over a <see cref="W25qCore{TDevice}"/> of any <see cref="ISpiDevice"/>: the
/// sector buffer, the read-modify-erase-program of a sector and the check after it. <see cref="W25qBlocks"/> runs it over
/// a <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip.
/// </summary>
/// <remarks>
/// The buffer and what it holds are static fields, one set for each device type (ChipSharp compiles the struct for each
/// as a template, with no heap and no boxing): every copy of every one of these over that type shares them. Each one
/// made with <c>new</c> gets a number of its own, which its copies keep, so the buffer knows whose sector it holds.
/// </remarks>
public struct W25qBlocksCore<TDevice> : IBlockDevice where TDevice : struct, ISpiDevice
{
    private const int BlockSize = 512;
    private const int SectorSize = W25q.SectorSize;
    private const int PageSize = W25q.PageSize;

    // the program's one sector buffer, and what it holds: the sector of which blocks (their number), from which flash,
    // and whether it differs from the flash's
    private static byte[] _buffer = new byte[SectorSize];
    private static W25qCore<TDevice> _holder;
    private static int _owner;                     // the number of the blocks that hold it; 0: nothing held
    private static int _sector;
    private static bool _dirty;
    private static int _made;                      // the numbers given out

    private readonly W25qCore<TDevice> _flash;
    private readonly int _number;                  // 0 for one made with default, or over a flash not open

    /// <summary>
    /// The blocks of <paramref name="flash"/>, which is open (a copy is kept); over one that is not, the methods say
    /// false. Nothing is read yet.
    /// </summary>
    public W25qBlocksCore(W25qCore<TDevice> flash)
    {
        _flash = flash;
        _number = flash.Size == 0 ? 0 : ++_made;
    }

    /// <summary>How many blocks of 512 bytes the flash has: its size / 512, 4096 (W25Q16) to 32768 (W25Q128); 0 when not open.</summary>
    public readonly uint BlockCount => _number == 0 ? 0 : (uint)(_flash.Size / BlockSize);

    /// <summary>
    /// Reads block <paramref name="block"/> into <paramref name="data"/>, 512 bytes: from the buffer when it holds the
    /// block's sector, with what was written to it, else from the flash. False for a block past the end or a span that
    /// is not 512 bytes.
    /// </summary>
    public readonly bool ReadBlock(uint block, Span<byte> data)
    {
        if (!Fits(block, data.Length))
        {
            return false;
        }

        if (Holds((int)(block >> 3)))
        {
            _buffer.AsSpan((int)(block & 7) * BlockSize, BlockSize).CopyTo(data);
            return true;
        }

        return _flash.FastRead((int)block * BlockSize, data);
    }

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, to block <paramref name="block"/>, in the buffer: when the buffer held
    /// another sector, that one is written to the flash first (<see cref="Flush"/>) and the block's sector read into it.
    /// True once the buffer has it; false for a block past the end, a span that is not 512 bytes, or when the sector held
    /// before could not be written (it stays in the buffer).
    /// </summary>
    public readonly bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        if (!Fits(block, data.Length))
        {
            return false;
        }

        var sector = (int)(block >> 3);
        if (!Holds(sector))
        {
            if (!Flush())
            {
                return false;
            }

            _owner = 0;                            // nothing held while the buffer fills
            if (!_flash.FastRead(sector * SectorSize, _buffer))
            {
                return false;
            }

            _holder = _flash;
            _owner = _number;
            _sector = sector;
        }

        var place = _buffer.AsSpan((int)(block & 7) * BlockSize, BlockSize);
        if (!place.SequenceEqual(data))
        {
            data.CopyTo(place);
            _dirty = true;
        }

        return true;
    }

    /// <summary>
    /// Writes the sector the buffer holds to its flash, when it has changes: the sector erased, its pages that are not all
    /// 0xFF programmed, then read back. True when the flash has it (or there was nothing to write); false when the
    /// erase, a program or the check failed, and the changes stay in the buffer for another try.
    /// </summary>
    public readonly bool Flush()
    {
        if (!_dirty)
        {
            return true;
        }

        var flash = _holder;
        var address = _sector * SectorSize;
        if (!flash.EraseSector(address))
        {
            return false;
        }

        for (var page = 0; page < SectorSize; page += PageSize)
        {
            var bytes = _buffer.AsSpan(page, PageSize);
            if (!Erased(bytes) && !flash.Program(address + page, bytes))
            {
                return false;
            }
        }

        // read back: the flash does not say that it refused a protected area, nor a worn sector that it did not erase
        Span<byte> back = stackalloc byte[PageSize];
        for (var page = 0; page < SectorSize; page += PageSize)
        {
            if (!flash.FastRead(address + page, back) || !back.SequenceEqual(_buffer.AsSpan(page, PageSize)))
            {
                return false;
            }
        }

        _dirty = false;
        return true;
    }

    /// <summary>Whether the buffer holds <paramref name="sector"/> of these blocks.</summary>
    private readonly bool Holds(int sector) => _owner == _number && _number != 0 && _sector == sector;

    /// <summary>Whether <paramref name="block"/> is on the flash and the span is a block long.</summary>
    private readonly bool Fits(uint block, int length) => length == BlockSize && block < BlockCount;

    /// <summary>Whether every byte of <paramref name="bytes"/> is 0xFF, as an erase leaves it.</summary>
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
