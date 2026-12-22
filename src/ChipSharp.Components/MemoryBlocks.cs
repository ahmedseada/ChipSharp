namespace ChipSharp.Components;

/// <summary>
/// A memory read and written at any byte address: an FRAM or an EEPROM (<see cref="At24c"/>, and the logic of
/// <see cref="Mb85rs"/> and <see cref="Eeprom25"/>), which <see cref="MemoryBlocks{TMemory}"/> makes a device of
/// 512-byte blocks for <see cref="Fat{TDevice}"/>. A struct implements it, and code over it takes the memory as a type
/// argument (<c>where TMemory : struct, IByteMemory</c>), so ChipSharp calls the struct's methods directly, with no heap.
/// </summary>
public interface IByteMemory
{
    /// <summary>How many bytes the memory has; 0 for none (a size it does not take, or one made with <c>default</c>).</summary>
    int Size { get; }

    /// <summary>Fills <paramref name="data"/> from <paramref name="address"/> on: true when it did.</summary>
    bool Read(int address, Span<byte> data);

    /// <summary>
    /// Writes <paramref name="data"/> from <paramref name="address"/> on, any length (split at the chip's pages by the
    /// memory itself): true once the chip holds it.
    /// </summary>
    bool Write(int address, params ReadOnlySpan<byte> data);
}

/// <summary>
/// The logic of <see cref="Mb85rsBlocks"/>, <see cref="Eeprom25Blocks"/> and <see cref="At24cBlocks"/> over any
/// <see cref="IByteMemory"/>: block n is the memory's 512 bytes from n * 512, as many blocks as fit whole; with
/// <c>compare</c>, a block written goes to the memory only from its first byte that differs from what the memory holds
/// to its last, and not at all when none does. Those three run it over their part; a test on .NET runs it over a model
/// of a chip.
/// </summary>
/// <remarks>
/// <para>
/// Why compare: an EEPROM stores a page (8 to 256 bytes) in 5 ms or so and wears out after about a million writes, and
/// FAT writes whole blocks to change a few bytes of them (a file's directory entry, two entries of the FAT), so a block
/// that a change of 32 bytes rewrote whole would cost 8 or 16 page writes where one does. Reading the block first costs
/// a read of 512 bytes, 64 at a time, through 64 bytes of the stack. An FRAM writes as fast as it reads and does not
/// wear: <see cref="Mb85rsBlocks"/> writes its blocks as they come.
/// </para>
/// <para>
/// A struct of the memory and the flag, and no heap: the memory has no erase, so there is no buffer to keep and nothing
/// to flush; a block is on the chip when <see cref="WriteBlock"/> returns. Nothing allocates and nothing stops the
/// program: a block past the end, a span that is not 512 bytes, or a memory that fails (not open, a chip that does not
/// answer) make the methods say false.
/// </para>
/// </remarks>
public struct MemoryBlocks<TMemory> : IBlockDevice where TMemory : struct, IByteMemory
{
    private const int BlockSize = 512;
    private const int Piece = 64;                  // the bytes read at a time to compare

    private TMemory _memory;
    private readonly bool _compare;

    /// <summary>
    /// The blocks of <paramref name="memory"/>, which is open (a copy is kept); with <paramref name="compare"/>, each
    /// block written only where it changed. Nothing is read yet.
    /// </summary>
    public MemoryBlocks(TMemory memory, bool compare)
    {
        _memory = memory;
        _compare = compare;
    }

    /// <summary>How many blocks of 512 bytes the memory holds whole: its size / 512 (64 for 32 KB); 0 below 512 bytes.</summary>
    public uint BlockCount => (uint)(_memory.Size / BlockSize);

    /// <summary>
    /// Reads block <paramref name="block"/>, the memory's 512 bytes from <paramref name="block"/> * 512, into
    /// <paramref name="data"/>. False for a block past the end, a span that is not 512 bytes, or a memory that failed.
    /// </summary>
    public bool ReadBlock(uint block, Span<byte> data) =>
        Fits(block, data.Length) && _memory.Read((int)block * BlockSize, data);

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, as block <paramref name="block"/>: true once the memory holds it. With
    /// compare, the block is read first, and only its bytes from the first that differs to the last go to the memory.
    /// False as <see cref="ReadBlock"/> says.
    /// </summary>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        if (!Fits(block, data.Length))
        {
            return false;
        }

        int address = (int)block * BlockSize;
        if (!_compare)
        {
            return _memory.Write(address, data);
        }

        Span<byte> held = stackalloc byte[Piece];
        int first = BlockSize, last = -1;
        for (int at = 0; at < BlockSize; at += Piece)
        {
            if (!_memory.Read(address + at, held))
            {
                return false;
            }

            for (int i = 0; i < Piece; i++)
            {
                if (held[i] != data[at + i])
                {
                    first = first < at + i ? first : at + i;
                    last = at + i;
                }
            }
        }

        return last < 0 || _memory.Write(address + first, data.Slice(first, last + 1 - first));
    }

    /// <summary>Whether <paramref name="block"/> is in the memory and the span is a block long.</summary>
    private bool Fits(uint block, int length) => length == BlockSize && block < BlockCount;
}

/// <summary>
/// An <see cref="Mb85rs"/> SPI FRAM as a device of 512-byte blocks (<see cref="IBlockDevice"/>), for
/// <see cref="Fat{TDevice}"/>: files on the FRAM, by their path. Make one over an opened FRAM and give it to the volume;
/// a new chip holds no volume, so format it once:
/// <code>
/// var fram = new Mb85rs(bus: 0, cs: 17, size: 32768);           // an MB85RS256B: 64 blocks
/// fram.Open();                                                    // before the blocks take their copy of it
/// Span&lt;byte&gt; sector = stackalloc byte[512];
/// var disk = new Fat&lt;Mb85rsBlocks&gt;(new Mb85rsBlocks(fram), sector);
/// if ((disk.Mount() || (disk.Error == FatError.NoFileSystem &amp;&amp; disk.Format())) &amp;&amp; disk.Append("LOG.TXT", out var log))
/// {
///     disk.Write(ref log, "hello\r\n"u8);
///     disk.Close(ref log);                                        // on the FRAM: nothing is left in RAM
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Block n is the FRAM's 512 bytes from n * 512: an MB85RS16's 2 KB is 4 blocks (a FAT12 volume of one cluster, 512
/// bytes of files), an MB85RS64's 8 KB 16 (13 clusters), an MB85RS256's 32 KB 64 (61), an MB85RS2MT's 256 KB 512, a
/// CY15B116QN's 2 MB 4096 (4051 clusters, the largest FAT12 volume <see cref="Fat{TDevice}.Format"/> makes). The FRAM
/// writes as fast as the bus and does not wear, so each block goes to it whole as it comes (about 0.6 ms at 8 MHz),
/// and a power cut loses only the block being written. Nothing waits.
/// </para>
/// <para>
/// A struct of 16 bytes (the FRAM's logic and a flag) and no heap; no buffer of its own, so no flush: a block is on the
/// chip when the write returns. It must be made from an FRAM that <see cref="Mb85rs.Open"/> has opened (it keeps a
/// copy); one that was not, or one made with <c>default</c>, makes the reads and writes say false. The logic is
/// <see cref="MemoryBlocks{TMemory}"/> over <see cref="Mb85rsCore{TDevice}"/>, which runs on .NET over a model of the
/// chip; on .NET itself this one reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/>
/// there.
/// </para>
/// </remarks>
public struct Mb85rsBlocks : IBlockDevice
{
    private MemoryBlocks<Mb85rsCore<SpiDevice>> _core;

    /// <summary>The blocks of <paramref name="memory"/>, which <see cref="Mb85rs.Open"/> has opened (a copy of it is kept: open it first).</summary>
    public Mb85rsBlocks(Mb85rs memory) => _core = new MemoryBlocks<Mb85rsCore<SpiDevice>>(memory.Core, compare: false);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.BlockCount"/>
    public uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="MemoryBlocks{TMemory}.ReadBlock"/>
    public bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.WriteBlock"/>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);
}

/// <summary>
/// An <see cref="Eeprom25"/> SPI EEPROM as a device of 512-byte blocks (<see cref="IBlockDevice"/>), for
/// <see cref="Fat{TDevice}"/>: files on the EEPROM, by their path. Make one over an opened EEPROM and give it to the
/// volume, as <see cref="Mb85rsBlocks"/> shows; a new chip holds no volume, so format it once
/// (<see cref="Fat{TDevice}.Format"/>).
/// </summary>
/// <remarks>
/// <para>
/// Block n is the EEPROM's 512 bytes from n * 512: a 25LC160's 2 KB is 4 blocks, a 25LC256's 32 KB 64 (a FAT12 volume
/// of 61 clusters), a 25LC1024's 128 KB 256, a 512 KB part 1024. Each block written is read first, and only its bytes
/// from the first that changed to the last go to the chip, a page at a time, each page 5 ms or so: a file's directory
/// entry or a FAT entry changed is one page, a block of a file's data all of its pages (8 of 64 bytes, a 25LC256's,
/// about 40 ms), a block written as it is none.
/// </para>
/// <para>
/// Wear: about a million writes a byte. The pages that change most are a file's directory entry (each
/// <see cref="Fat{TDevice}.Close"/> or flush that wrote) and the FAT's (each new cluster), so a log that closes its file
/// after every line wears that page out after a million lines: flush less often, or use an FRAM. A power cut while a
/// page is written loses that page.
/// </para>
/// <para>
/// A struct of 16 bytes and no heap; no buffer of its own, so no flush; 64 bytes of the stack to compare, with the
/// EEPROM's own 132. Each write waits for the chip, so an interrupt handler cannot call it. It must be made from an
/// EEPROM that <see cref="Eeprom25.Open"/> has opened. The logic is <see cref="MemoryBlocks{TMemory}"/> over
/// <see cref="Eeprom25Core{TDevice}"/>, which runs on .NET over a model of the chip.
/// </para>
/// </remarks>
public struct Eeprom25Blocks : IBlockDevice
{
    private MemoryBlocks<Eeprom25Core<SpiDevice>> _core;

    /// <summary>The blocks of <paramref name="memory"/>, which <see cref="Eeprom25.Open"/> has opened (a copy of it is kept: open it first).</summary>
    public Eeprom25Blocks(Eeprom25 memory) => _core = new MemoryBlocks<Eeprom25Core<SpiDevice>>(memory.Core, compare: true);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.BlockCount"/>
    public uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="MemoryBlocks{TMemory}.ReadBlock"/>
    public bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.WriteBlock"/>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);
}

/// <summary>
/// An <see cref="At24c"/> I2C EEPROM, or an MB85RC I2C FRAM through it, as a device of 512-byte blocks
/// (<see cref="IBlockDevice"/>), for <see cref="Fat{TDevice}"/>: files on the memory, by their path. Make one over an
/// <see cref="At24c"/> that answers and give it to the volume, as <see cref="Mb85rsBlocks"/> shows; a new chip holds no
/// volume, so format it once (<see cref="Fat{TDevice}.Format"/>).
/// </summary>
/// <remarks>
/// <para>
/// Block n is the memory's 512 bytes from n * 512: a 24C16's or an MB85RC16's 2 KB is 4 blocks, an AT24C32's 4 KB 8 (5
/// clusters), an AT24C256's or MB85RC256V's 32 KB 64 (61 clusters), a 24C512's 64 KB 128; an MB85RC1MT is two
/// <see cref="At24c"/> of 64 KB, so two volumes. Each block written is read first and only its bytes from the first
/// that changed to the last go to the chip, a page at a time, as <see cref="Eeprom25Blocks"/> does, for the same reason
/// (an EEPROM's page takes 5 ms and wears); on an FRAM that read costs time only (12 ms or so for a block at 400 kHz).
/// </para>
/// <para>
/// A struct of 5 bytes (the <see cref="At24c"/> and a flag) and no heap; no buffer of its own, so no flush;
/// 64 bytes of the stack to compare, with the <see cref="At24c"/>'s own 130. A write waits for the chip, so an
/// interrupt handler cannot call it. The logic is <see cref="MemoryBlocks{TMemory}"/>, which runs on .NET over a model
/// of a chip; on .NET itself this one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct At24cBlocks : IBlockDevice
{
    private MemoryBlocks<At24c> _core;

    /// <summary>The blocks of <paramref name="memory"/>: nothing is read until a block is.</summary>
    public At24cBlocks(At24c memory) => _core = new MemoryBlocks<At24c>(memory, compare: true);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.BlockCount"/>
    public uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="MemoryBlocks{TMemory}.ReadBlock"/>
    public bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="MemoryBlocks{TMemory}.WriteBlock"/>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);
}
