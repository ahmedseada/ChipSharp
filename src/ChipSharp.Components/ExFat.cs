using System.Buffers.Binary;

namespace ChipSharp.Components;

/// <summary>
/// An exFAT file system on a block device, to read: what SD cards of 64 GB and more come formatted with, which
/// <see cref="Fat{TDevice}"/> does not take. Make one over the device and a buffer of 512 bytes, <see cref="Mount"/> it,
/// then open, read and list files and directories by their path, with <see cref="Fat{TDevice}"/>'s method names:
/// <code>
/// Span&lt;byte&gt; sector = stackalloc byte[512];           // the volume's one sector buffer
/// var disk = new ExFat&lt;SdCard&gt;(card, sector);
/// if (disk.Mount() &amp;&amp; disk.Open("Data/Settings 2026.txt", out var file))
/// {
///     int read = disk.Read(ref file, data);              // file.Size and file.Position are 64-bit
/// }
/// </code>
/// It never writes to the card: <see cref="Create"/>, <see cref="Append"/>, <see cref="Write"/>, <see cref="Delete"/> and
/// <see cref="CreateDirectory"/> are refused with <see cref="FatError.ReadOnly"/>. A card to log on is best formatted FAT32.
/// </summary>
/// <remarks>
/// <para>
/// As Microsoft's "exFAT file system specification" has it (revision 1.00, the text of 26 August 2019:
/// https://learn.microsoft.com/windows/win32/fileio/exfat-specification); the section numbers here are its. The volume is
/// on block 0, or in the first of an MBR's four partitions that holds an exFAT boot sector, whatever its type byte says
/// (a GPT is not read). Its boot region is taken only when its checksum is right (3.4), and when it is not, the backup
/// region, 12 blocks on; then its numbers must add up within the partition and the device, so nothing outside the volume
/// is ever read. Sectors of 512 bytes, clusters up to 32 MB, one FAT or TexFAT's two (the active one, 3.1.13.1), and up to
/// 2 TB, what an <see cref="IBlockDevice"/>'s 32-bit block numbers reach.
/// </para>
/// <para>
/// A file's clusters are one run (NoFatChain, 6.3.4.2: how a card's files mostly are, and its FAT entries then mean
/// nothing) or a chain in the FAT. What a file's size claims past what was written (ValidDataLength, 7.6.5) reads as
/// zeros. Its name is up to 255 chars, any but the control characters and <c>" * / : &lt; &gt; ? \ |</c> (7.7.3); a path is
/// such names separated by '/' or '\', compared without case: ASCII's by itself, any other letter by the volume's own
/// up-case table (7.2.5), and as it is where that table's checksum is wrong.
/// </para>
/// <para>
/// A damaged or hostile volume is <see cref="FatError.Damaged"/>, not a hang and not a read outside the volume. Each file's
/// directory entries are taken only when their checksum is right (6.3.3) and they are the ones a file must have, in
/// order (7.4, 7.6, 7.7), its size fits the volume and its first cluster (and its run) is in it. Every cluster number read
/// from the FAT is checked, and a chain that comes back to a cluster it has been through is found (4.1.3 forbids one). A
/// directory has at most 8,388,608 entries (9.5). <see cref="Next"/> stops at a damaged file and goes on after it when it is
/// called again; <see cref="Find"/> and <see cref="Open(ReadOnlySpan{char}, out ExFatFile)"/> look past it.
/// </para>
/// <para>
/// As in <see cref="Fat{TDevice}"/>, the buffer is the volume's only one, a file is a few numbers and no buffer, nothing
/// allocates and nothing stops the program: each method returns false (or -1, or fewer bytes than asked) and sets
/// <see cref="Error"/>, which a call that succeeds sets to <see cref="FatError.None"/>. The volume is a <c>ref struct</c>
/// over the buffer, so it lives in a method, and an interrupt handler cannot use it. <see cref="Fat{TDevice}"/> and an
/// <see cref="ExFat{TDevice}"/> can use the same buffer one after the other, to take a card of either kind.
/// </para>
/// <para>
/// Plain C# over <see cref="IBlockDevice"/>, a type of its own so that a program that uses only
/// <see cref="Fat{TDevice}"/> has none of it. It has no code that writes a block.
/// </para>
/// </remarks>
/// <typeparam name="TDevice">The device's type: <see cref="SdCard"/>, or a test's own.</typeparam>
public ref struct ExFat<TDevice> where TDevice : struct, IBlockDevice
{
    private const uint None = uint.MaxValue;    // no block in the buffer
    private const uint Last = 0xFFFFFFFF;       // the FAT entry of a chain's last cluster (4.1.3)
    private const uint MostEntries = 8388608;   // the entries of a directory of 256 MB, the longest (9.5)
    private const uint LeastBlocks = 2048;      // the smallest volume, 1 MB (3.1.5)
    private const uint Backup = 12;             // the backup boot region is that many blocks after the main one (2)

    // the directory entries' types (6.2.1): in use 0x80, secondary 0x40, benign 0x20
    private const byte Bitmap = 0x81;
    private const byte UpCase = 0x82;
    private const byte VolumeLabel = 0x83;
    private const byte File = 0x85;
    private const byte Stream = 0xC0;
    private const byte FileName = 0xC1;
    private const int NameChars = 15;           // the chars of the name in each FileName entry (7.7)

    private TDevice _device;
    private readonly Span<byte> _sector;
    private uint _cached;                       // the block in _sector; None for none
    private uint _fat;                          // the first block of the active FAT
    private uint _data;                         // the first block of cluster 2
    private uint _root;                         // the root directory's first cluster
    private uint _clusters;                     // ClusterCount: the clusters are 2 to _clusters + 1; 0 when not mounted
    private uint _table;                        // the up-case table's first cluster; 0 when it is not looked for yet
    private uint _tableSize;                    // its bytes; 0 for no usable one
    private byte _shift;                        // the blocks of a cluster are 1 << _shift
    private FatError _error;

    /// <summary>
    /// A volume on <paramref name="device"/>, which the program has opened, with <paramref name="sector"/> as its
    /// buffer: 512 bytes (a longer span's first 512). It reads nothing yet: <see cref="Mount"/>.
    /// </summary>
    public ExFat(TDevice device, Span<byte> sector)
    {
        _device = device;
        _sector = sector.Length > 512 ? sector.Slice(0, 512) : sector;
        _cached = None;
    }

    /// <summary>Why the last call failed; <see cref="FatError.None"/> when it did not.</summary>
    public readonly FatError Error => _error;

    /// <summary>The device, as the volume has it (a copy): e.g. its own error, after <see cref="FatError.Device"/>.</summary>
    public readonly TDevice Device => _device;

    /// <summary>The bytes of a cluster, 512 to 33554432 (32 MB); 0 before <see cref="Mount"/>.</summary>
    public readonly uint ClusterBytes => _clusters == 0 ? 0 : 512u << _shift;

    /// <summary>The clusters of the volume (ClusterCount); 0 before <see cref="Mount"/>.</summary>
    public readonly uint Clusters => _clusters;

    /// <summary>
    /// Finds the volume (block 0, or the first of the MBR's partitions that holds an exFAT boot sector) and checks its boot
    /// region, or the backup one when the first is damaged. True when it is an exFAT volume it reads; false with
    /// <see cref="FatError.NoFileSystem"/> (none is there), <see cref="FatError.Unsupported"/> (another file system,
    /// a FAT's: <see cref="Fat{TDevice}"/>; sectors that are not 512 bytes; a later major revision),
    /// <see cref="FatError.Damaged"/> (both boot regions are, or their numbers do not add up) or
    /// <see cref="FatError.Device"/>.
    /// </summary>
    public bool Mount()
    {
        _clusters = 0;
        _table = 0;
        _tableSize = 0;
        _cached = None;
        _error = FatError.None;
        uint blocks = _device.BlockCount;
        uint most = blocks == 0 ? None : blocks;        // the most blocks the volume can have
        uint start = 0;
        int kind = Kind(0);
        if (kind > 0)
        {
            // an MBR (0x55AA, each entry's boot flag 0x00 or 0x80): the first partition with an exFAT boot sector
            var error = kind == 1 ? FatError.Unsupported : FatError.NoFileSystem;
            for (int at = 446; kind > 0 && at < 510; at += 16)
            {
                if (!Load(0))
                {
                    return false;
                }

                if (U16(510) != 0xAA55 || (_sector[at] & 0x7F) != 0)
                {
                    break;
                }

                start = U32(at + 8);
                uint size = U32(at + 12);
                if (_sector[at + 4] != 0 && start != 0 && start < (blocks == 0 ? None : blocks))
                {
                    most = (blocks == 0 ? None : blocks) - start;
                    most = size != 0 && size < most ? size : most;
                    kind = Kind(start);
                    if (kind == 1)
                    {
                        error = FatError.Unsupported;
                    }
                }
            }

            if (kind > 0)
            {
                _error = error;
            }
        }

        if (kind != 0)
        {
            return false;
        }

        if (most < LeastBlocks)
        {
            _error = FatError.Damaged;
            return false;
        }

        // 3.4: nothing of a boot region is used before its checksum is right; the backup's when the main one's is not
        if (Checked(start))
        {
            return Layout(start, start, most);
        }

        _error = FatError.None;
        if (Checked(start + Backup))
        {
            return Layout(start, start + Backup, most);
        }

        // a volume of larger sectors (3.1.14: up to 4096 bytes) has its checksum over larger ones: it may well be whole
        if (_error == FatError.None && Load(start))
        {
            _error = _sector[108] - 10u < 3 ? FatError.Unsupported : FatError.Damaged;
        }

        return false;
    }

    /// <summary>
    /// Opens the file at <paramref name="path"/>, at its start, to read. False with <see cref="FatError.NotFound"/>,
    /// <see cref="FatError.NotAFile"/>, <see cref="FatError.BadName"/>, <see cref="FatError.Damaged"/>, ...
    /// </summary>
    public bool Open(scoped ReadOnlySpan<char> path, out ExFatFile file)
    {
        file = default;
        return Find(path, out var entry) && Open(entry, out file);
    }

    /// <summary>
    /// Opens the file <see cref="Next"/> or <see cref="Find"/> gave, at its start, with no search for its name. False with
    /// <see cref="FatError.NotAFile"/> for a directory.
    /// </summary>
    public bool Open(in ExFatEntry entry, out ExFatFile file)
    {
        file = default;
        if (!Begin())
        {
            return false;
        }

        if (entry.IsDirectory || entry.NameLength == 0)
        {
            _error = FatError.NotAFile;
            return false;
        }

        file.Chain = new ExFatChain(entry.FirstCluster, entry.Contiguous);
        file.Size = entry.Size;
        file.ValidSize = entry.ValidSize;
        file.IsOpen = true;
        return true;
    }

    /// <summary>
    /// Reads from the file's <see cref="ExFatFile.Position"/> into <paramref name="data"/>, and moves on: the bytes read,
    /// as many as fit unless the file ends first; 0 at its end. What was never written (past
    /// <see cref="ExFatFile.ValidSize"/>) is zeros. Fewer on a failure, with <see cref="Error"/> set
    /// (<see cref="FatError.Device"/>, <see cref="FatError.Damaged"/>), and -1 when it read none.
    /// </summary>
    public int Read(ref ExFatFile file, scoped Span<byte> data)
    {
        if (!Begin(file))
        {
            return -1;
        }

        ulong left = file.Size - file.Position;
        int count = (uint)data.Length < left ? data.Length : (int)left;
        int done = 0;
        while (done < count)
        {
            int length = count - done;
            if (file.Position >= file.ValidSize)
            {
                // 7.6.5: zeros, whatever is on the card there
                data.Slice(done, length).Clear();
            }
            else
            {
                if (!Load(ref file.Chain, (uint)(file.Position >> 9)))
                {
                    if (_error == FatError.None)
                    {
                        _error = FatError.Damaged;      // the chain ends before the file does
                    }

                    return done > 0 ? done : -1;
                }

                int offset = (int)file.Position & 511;
                ulong valid = file.ValidSize - file.Position;
                length = Math.Min(length, 512 - offset);
                length = valid < (uint)length ? (int)valid : length;
                _sector.Slice(offset, length).CopyTo(data.Slice(done));
            }

            done += length;
            file.Position += (uint)length;
        }

        return done;
    }

    /// <summary>
    /// Moves the file's <see cref="ExFatFile.Position"/> to <paramref name="position"/>, 0 to its size. It reads nothing:
    /// the next <see cref="Read"/> finds the place, following a file's chain on from where it was, or from its start to
    /// go back. False with <see cref="FatError.OutOfRange"/> past its end.
    /// </summary>
    public bool Seek(ref ExFatFile file, ulong position)
    {
        if (!Begin(file))
        {
            return false;
        }

        if (position > file.Size)
        {
            _error = FatError.OutOfRange;
            return false;
        }

        file.Position = position;
        return true;
    }

    /// <summary>Closes the file: true when it was open. Nothing is left to write, so a file needs no close.</summary>
    public bool Close(ref ExFatFile file)
    {
        if (!Begin(file))
        {
            return false;
        }

        file = default;
        return true;
    }

    /// <summary>
    /// The entry of the file or directory at <paramref name="path"/>: true when it is there; false with
    /// <see cref="FatError.NotFound"/>, <see cref="FatError.NotADirectory"/>, <see cref="FatError.BadName"/>, or
    /// <see cref="FatError.Damaged"/> when it is not there but a damaged entry, which may be it, is.
    /// </summary>
    public bool Find(scoped ReadOnlySpan<char> path, out ExFatEntry entry)
    {
        entry = default;
        if (!Begin())
        {
            return false;
        }

        var directory = default(ExFatDirectory);
        int start = path.Length > 0 && Separates(path[0]) ? 1 : 0;
        while (true)
        {
            int end = start;
            bool good = true;
            while (end < path.Length && !Separates(path[end]))
            {
                good &= InName(path[end]);
                end++;
            }

            // 1 to 255 chars (7.6.3), and not "." or "..", which no entry has (7.7.3)
            var name = path.Slice(start, end - start);
            if (!good || name.Length == 0 || name.Length > 255
                || (name[0] == '.' && (name.Length == 1 || (name.Length == 2 && name[1] == '.'))))
            {
                _error = FatError.BadName;
                return false;
            }

            if (!Search(ref directory, name, out entry))
            {
                entry = default;
                return false;
            }

            if (end == path.Length)
            {
                return true;
            }

            if (!entry.IsDirectory)
            {
                entry = default;
                _error = FatError.NotADirectory;
                return false;
            }

            directory = Listing(entry);
            start = end + 1;
        }
    }

    /// <summary>
    /// The directory at <paramref name="path"/> ("" or "/" for the root), to list with <see cref="Next"/>: true when it
    /// is there; false with <see cref="FatError.NotFound"/>, <see cref="FatError.NotADirectory"/>, ...
    /// </summary>
    public bool OpenDirectory(scoped ReadOnlySpan<char> path, out ExFatDirectory directory)
    {
        directory = default;
        if (path.Length == 0 || (path.Length == 1 && Separates(path[0])))
        {
            return Begin();
        }

        return Find(path, out var entry) && OpenDirectory(entry, out directory);
    }

    /// <summary>
    /// The directory <see cref="Next"/> or <see cref="Find"/> gave, to list, with no search for its name. False with
    /// <see cref="FatError.NotADirectory"/> for a file.
    /// </summary>
    public bool OpenDirectory(in ExFatEntry entry, out ExFatDirectory directory)
    {
        directory = default;
        if (!Begin())
        {
            return false;
        }

        if (!entry.IsDirectory)
        {
            _error = FatError.NotADirectory;
            return false;
        }

        directory = Listing(entry);
        return true;
    }

    /// <summary>
    /// The directory's next file or directory, in the order of its entries: true with it in <paramref name="entry"/>;
    /// false at its end (<see cref="Error"/> <see cref="FatError.None"/>) or on a failure. After
    /// <see cref="FatError.Damaged"/> (a file whose entries are damaged) call it again for the ones after it: it ends in
    /// the end. After <see cref="FatError.Device"/> it tries the same one again. It skips deleted entries and what is no
    /// file: the volume's label, its allocation bitmap, its up-case table.
    /// </summary>
    public bool Next(ref ExFatDirectory directory, out ExFatEntry entry)
    {
        if (Begin())
        {
            return Following(ref directory, out entry);
        }

        entry = default;
        return false;
    }

    /// <summary>
    /// Writes the entry's name into <paramref name="into"/>: how many chars it wrote, all of the name when it is as long as
    /// <see cref="ExFatEntry.NameLength"/> (255 chars hold any), else as many as fit. 0 on a failure, with
    /// <see cref="Error"/> set. The name is UTF-16, as the card has it: a console that takes other bytes than ASCII's
    /// may show it wrong.
    /// </summary>
    public int Name(in ExFatEntry entry, scoped Span<char> into)
    {
        if (!Begin())
        {
            return 0;
        }

        int count = Math.Min(entry.NameLength, into.Length);
        var chain = new ExFatChain(entry.Cluster, entry.InRun);
        for (int i = 0; i < count; i++)
        {
            int letter = Letter(ref chain, entry.Number, i);
            if (letter < 0)
            {
                return 0;
            }

            into[i] = (char)letter;
        }

        return count;
    }

    // ---- what it does not do: write

    /// <summary>Refused: false with <see cref="FatError.ReadOnly"/>, and nothing on the card changes.</summary>
    public bool Create(scoped ReadOnlySpan<char> path, out ExFatFile file)
    {
        file = default;
        return Refused();
    }

    /// <summary>Refused: false with <see cref="FatError.ReadOnly"/>, and nothing on the card changes.</summary>
    public bool Append(scoped ReadOnlySpan<char> path, out ExFatFile file)
    {
        file = default;
        return Refused();
    }

    /// <summary>Refused: 0 with <see cref="FatError.ReadOnly"/>, and nothing on the card changes.</summary>
    public int Write(ref ExFatFile file, scoped ReadOnlySpan<byte> data)
    {
        Refused();
        return 0;
    }

    /// <summary>Refused: false with <see cref="FatError.ReadOnly"/>, and nothing on the card changes.</summary>
    public bool Delete(scoped ReadOnlySpan<char> path) => Refused();

    /// <summary>Refused: false with <see cref="FatError.ReadOnly"/>, and nothing on the card changes.</summary>
    public bool CreateDirectory(scoped ReadOnlySpan<char> path) => Refused();

    private bool Refused()
    {
        _error = FatError.ReadOnly;
        return false;
    }

    // ---- the volume

    /// <summary>
    /// What block <paramref name="block"/> is: 0 an exFAT boot sector (3.1.1, 3.1.2, 3.1.20: its jump, its name "EXFAT   "
    /// and 0x55AA); 1 another file system's; 2 neither; -1 when it cannot be read.
    /// </summary>
    private int Kind(uint block)
    {
        if (!Load(block))
        {
            return -1;
        }

        byte jump = _sector[0];
        if (U16(510) != 0xAA55 || (jump != 0xEB && jump != 0xE9 && jump != 0xE8))
        {
            return 2;
        }

        // EB 76 90 'E', "XFAT", "   " and the first of the bytes that must be zero (3.1.3)
        return U32(0) == 0x459076EB && U32(4) == 0x54414658 && U32(8) == 0x00202020 ? 0 : 1;
    }

    /// <summary>
    /// Whether the boot region at block <paramref name="at"/> has its checksum right (3.4): that of its first 11 blocks,
    /// without the flags and the percentage in use, is every number of its 12th.
    /// </summary>
    private bool Checked(uint at)
    {
        uint sum = 0;
        for (uint block = 0; block < 11; block++)
        {
            if (!Load(at + block))
            {
                return false;
            }

            for (int i = 0; i < 512; i++)
            {
                if (block != 0 || (i != 106 && i != 107 && i != 112))
                {
                    sum = (sum << 31 | sum >> 1) + _sector[i];
                }
            }
        }

        if (!Load(at + 11))
        {
            return false;
        }

        for (int i = 0; i < 512; i += 4)
        {
            if (U32(i) != sum)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Takes the boot sector at block <paramref name="boot"/>, its checksum right, as the volume that starts at block
    /// <paramref name="start"/> with room for <paramref name="most"/> blocks: true when its numbers are in the ranges 3.1
    /// gives, which puts the FAT and every cluster inside the volume, and the volume inside the device.
    /// </summary>
    private bool Layout(uint start, uint boot, uint most)
    {
        if (!Load(boot))
        {
            return false;
        }

        // 3.1.12: any minor revision of 1 (the high byte), no other; 3.1.14: the bytes of a sector as a power of two
        if (_sector[105] != 1 || _sector[108] != 9)
        {
            _error = FatError.Unsupported;
            return false;
        }

        uint length = U32(72);                  // VolumeLength, 64 bits
        uint fatStart = U32(80);
        uint fatLength = U32(84);
        uint heap = U32(88);
        uint clusters = U32(92);
        uint root = U32(96);
        byte shift = _sector[109];
        uint fats = _sector[110];

        // 3.1.13.1: with two FATs (TexFAT) bit 0 says which is in use; a backup boot sector's flags are stale (3.1.13)
        uint active = boot == start ? _sector[106] & 1u : fats - 1;
        if (U32(76) != 0 || length < LeastBlocks || length > most || shift > 16 || fats - 1 > 1 || active >= fats
            || (boot != start && active != 0) || fatStart < 2 * Backup || heap > length || fatStart > heap
            || fatLength > (heap - fatStart) >> (int)(fats - 1) || clusters > (length - heap) >> shift
            || (clusters + 1) >> 7 >= fatLength || root - 2 >= clusters)
        {
            _error = FatError.Damaged;
            return false;
        }

        _fat = start + fatStart + (active != 0 ? fatLength : 0);
        _data = start + heap;
        _root = root;
        _shift = shift;
        _clusters = clusters;
        return true;
    }

    /// <summary>True when a volume is mounted; else false with <see cref="FatError.NotMounted"/>. Sets <see cref="Error"/>.</summary>
    private bool Begin()
    {
        _error = _clusters != 0 ? FatError.None : FatError.NotMounted;
        return _error == FatError.None;
    }

    /// <summary>True when a volume is mounted and <paramref name="file"/> is open.</summary>
    private bool Begin(in ExFatFile file)
    {
        if (!Begin())
        {
            return false;
        }

        if (file.IsOpen)
        {
            return true;
        }

        _error = FatError.Closed;
        return false;
    }

    // ---- the buffer

    /// <summary>Reads <paramref name="block"/> into the buffer, unless it is there.</summary>
    private bool Load(uint block)
    {
        if (block == _cached)
        {
            return true;
        }

        _cached = None;
        if (!_device.ReadBlock(block, _sector))
        {
            _error = FatError.Device;
            return false;
        }

        _cached = block;
        return true;
    }

    /// <summary>
    /// Reads block <paramref name="block"/> of the chain, counted from its first, into the buffer. False at the chain's end
    /// with <see cref="Error"/> none; or with <see cref="FatError.Damaged"/> for a cluster outside the volume (a free or a
    /// bad one's mark too) or a chain that goes round, or <see cref="FatError.Device"/>.
    /// </summary>
    private bool Load(ref ExFatChain chain, uint block)
    {
        uint index = block >> _shift;
        uint cluster;
        if (chain.Contiguous)
        {
            cluster = chain.First + index;
        }
        else
        {
            if (index < chain.Index)
            {
                chain = new ExFatChain(chain.First, false);
            }

            while (true)
            {
                cluster = chain.Cluster;
                if (chain.Index == index || cluster - 2 >= _clusters)
                {
                    break;
                }

                if (!Load(_fat + (cluster >> 7)))
                {
                    return false;
                }

                uint next = U32((int)(cluster & 127) << 2);
                if (next == Last)
                {
                    return false;
                }

                // Brent's way to find a loop: the mark moves up to the cluster at each power of two, so a loop meets it
                // within a few times its own length, with one number kept
                if (next == chain.Mark)
                {
                    _error = FatError.Damaged;
                    return false;
                }

                chain.Cluster = next;
                chain.Index++;
                if ((chain.Index & (chain.Index - 1)) == 0)
                {
                    chain.Mark = next;
                }
            }
        }

        if (cluster - 2 >= _clusters)
        {
            _error = FatError.Damaged;
            return false;
        }

        return Load(_data + ((cluster - 2) << _shift) + (block & ((1u << _shift) - 1)));
    }

    private readonly uint U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_sector.Slice(at));

    private readonly uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_sector.Slice(at));

    private readonly ulong U64(int at) => BinaryPrimitives.ReadUInt64LittleEndian(_sector.Slice(at));

    // ---- directories

    /// <summary>The directory <paramref name="entry"/> is, from its first entry.</summary>
    private static ExFatDirectory Listing(in ExFatEntry entry) => new()
    {
        Chain = new ExFatChain(entry.FirstCluster, entry.Contiguous),
        Entries = (uint)(entry.Size >> 5),
        Opened = true,
    };

    /// <summary>
    /// Reads the block of the directory's entry <paramref name="number"/> into the buffer: the entry's place in it; -1 at
    /// the directory's end (<see cref="Error"/> none) or on a failure.
    /// </summary>
    private int Entry(ref ExFatDirectory directory, uint number) =>
        number < directory.Entries && Load(ref directory.Chain, number >> 4) ? (int)(number & 15) << 5 : -1;

    /// <summary>
    /// The directory's next file or directory, in <paramref name="entry"/>: true; false at its end (<see cref="Error"/>
    /// none) or on a failure. After a damaged set of entries, the directory is past its first one; after anything else
    /// that is damaged, at its end; after a device's failure, where it was.
    /// </summary>
    private bool Following(ref ExFatDirectory directory, out ExFatEntry entry)
    {
        entry = default;
        _error = FatError.None;
        if (!directory.Opened)
        {
            // 3.1.10: the root's clusters are always a chain in the FAT, and its length is the chain's
            directory.Chain = new ExFatChain(_root, false);
            directory.Entries = MostEntries;
            directory.Seen = 0;
            directory.Opened = true;
        }

        while (true)
        {
            uint number = directory.Seen;
            int at = Entry(ref directory, number);
            if (at < 0)
            {
                if (_error != FatError.Device)
                {
                    directory.Entries = 0;
                }

                return false;
            }

            byte type = _sector[at];
            if (type == File)
            {
                directory.Seen = number + 1;
                if (Set(ref directory, number, at, out entry))
                {
                    return true;
                }

                if (_error == FatError.Device)
                {
                    directory.Seen = number;
                }
                else
                {
                    _error = FatError.Damaged;
                }

                entry = default;
                return false;
            }

            // 6.2.1: none in use after a 0; 8.2: a critical primary entry (0x80 to 0x9F) of a kind nobody knows makes the
            // directory invalid, and so does any but a file's outside the root
            bool critical = (type & 0xE0) == 0x80
                && (directory.Chain.First != _root || type < Bitmap || type > VolumeLabel);
            if (type == 0 || critical)
            {
                directory.Entries = 0;
                _error = critical ? FatError.Damaged : FatError.None;
                return false;
            }

            directory.Seen = number + 1;
        }
    }

    /// <summary>
    /// Reads the set of directory entries of a file or directory, its first one number <paramref name="number"/> of the
    /// directory and at <paramref name="at"/> in the buffer: true with what it says in <paramref name="entry"/> and the
    /// directory past it; false, with <see cref="Error"/> set only for a device's failure or a damaged chain, when it is
    /// not one a file can have.
    /// </summary>
    private bool Set(ref ExFatDirectory directory, uint number, int at, out ExFatEntry entry)
    {
        entry = default;
        uint inCluster = (16u << _shift) - 1;
        entry.Cluster = directory.Chain.Contiguous
            ? directory.Chain.First + (number >> (_shift + 4))
            : directory.Chain.Cluster;
        entry.Number = number & inCluster;
        entry.InRun = directory.Chain.Contiguous;
        entry.Attributes = _sector[at + 4];
        entry.Modified = U32(at + 12);
        int count = _sector[at + 1];            // SecondaryCount (6.3.2)
        uint expected = U16(at + 2);            // SetChecksum (6.3.3)
        uint sum = 0;
        int names = 0;                          // how many FileName entries the name takes
        for (int i = 0; i <= count; i++)
        {
            at = Entry(ref directory, number + (uint)i);
            if (at < 0)
            {
                return false;
            }

            // after the file's own entry: the stream's, then the name's, then only ones it may leave unread (benign,
            // 6.4.1.2.2); a critical one nobody knows means it does not know the file (8.2)
            byte type = _sector[at];
            if (i == 1)
            {
                entry.NameLength = _sector[at + 3];
                names = (entry.NameLength + NameChars - 1) / NameChars;
                entry.Contiguous = (_sector[at + 1] & 2) != 0;
                entry.ValidSize = U64(at + 8);
                entry.FirstCluster = U32(at + 20);
                entry.Size = U64(at + 24);
                if (type != Stream || !Fits(entry, _sector[at + 1]))
                {
                    return false;
                }
            }
            else if (i > 1 && (i <= names + 1 ? type != FileName : (type & 0xE0) != 0xE0))
            {
                return false;
            }

            for (int end = at + 32, from = at; at < end; at++)
            {
                if (i != 0 || (at != from + 2 && at != from + 3))
                {
                    sum = (((sum & 1) << 15 | sum >> 1) + _sector[at]) & 0xFFFF;
                }
            }
        }

        if (names == 0 || count <= names || sum != expected)
        {
            return false;
        }

        directory.Seen = number + (uint)count + 1;
        return true;
    }

    /// <summary>
    /// Whether what a stream entry says (<paramref name="flags"/>, its GeneralSecondaryFlags) can be on this volume: no
    /// more written than there is, and as much as there is for a directory (7.6.5), which has 256 MB at most (7.6.7); its
    /// size no more than the volume's clusters (6.2.3), its first cluster one of them, and its run of clusters all of
    /// them. An empty file has no cluster to check.
    /// </summary>
    private readonly bool Fits(in ExFatEntry entry, byte flags)
    {
        ulong size = entry.Size;
        if (entry.IsDirectory ? entry.ValidSize != size || size > MostEntries * 32 : entry.ValidSize > size)
        {
            return false;
        }

        if (size == 0)
        {
            return true;
        }

        // the last cluster it needs, counted from its first: fewer than the volume has, so 32 bits are enough
        ulong last = (size - 1) >> 9 >> _shift;
        if (last >= _clusters || entry.FirstCluster - 2 >= _clusters || (flags & 1) == 0)
        {
            return false;
        }

        return !entry.Contiguous || (uint)last < _clusters - (entry.FirstCluster - 2);
    }

    // ---- names

    private static bool Separates(char character) => character == '/' || character == '\\';

    /// <summary>Whether a name can have it: no control character and none of table 35's others (7.7.3; the separators are apart).</summary>
    private static bool InName(char character) => character >= ' ' && character != '"' && character != '*'
        && character != ':' && character != '<' && character != '>' && character != '?' && character != '|';

    /// <summary>
    /// Finds <paramref name="name"/> in what is left of the directory: true with it in <paramref name="entry"/>; false with
    /// <see cref="FatError.NotFound"/>, <see cref="FatError.Damaged"/> when some of the directory could not be looked at,
    /// or <see cref="FatError.Device"/>. The names themselves are compared, which 7.6.4 asks for whatever their hash says.
    /// </summary>
    private bool Search(ref ExFatDirectory directory, scoped ReadOnlySpan<char> name, out ExFatEntry entry)
    {
        var missing = FatError.NotFound;
        while (true)
        {
            if (Following(ref directory, out entry))
            {
                if (entry.NameLength == name.Length && Named(entry, name))
                {
                    return true;
                }
            }
            else if (_error == FatError.None)
            {
                _error = missing;
                return false;
            }

            if (_error == FatError.Damaged)
            {
                missing = FatError.Damaged;             // each call goes on past what is damaged, so this ends
            }
            else if (_error != FatError.None)
            {
                return false;
            }
        }
    }

    /// <summary>Whether the entry's name is <paramref name="name"/>, as long, but for the case of its letters.</summary>
    private bool Named(in ExFatEntry entry, scoped ReadOnlySpan<char> name)
    {
        var chain = new ExFatChain(entry.Cluster, entry.InRun);
        for (int i = 0; i < name.Length; i++)
        {
            int letter = Letter(ref chain, entry.Number, i);
            if (letter < 0 || (letter != name[i] && Upper((char)letter) != Upper(name[i])) || _error != FatError.None)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Char <paramref name="index"/> of the name whose set of entries starts at entry <paramref name="number"/> of the
    /// chain; -1 on a failure, with <see cref="Error"/> set.
    /// </summary>
    private int Letter(ref ExFatChain chain, uint number, int index)
    {
        uint entry = number + 2 + (uint)(index / NameChars);
        int at = (int)(entry & 15) << 5;
        if (Load(ref chain, entry >> 4) && _sector[at] == FileName)
        {
            return (int)U16(at + 2 + index % NameChars * 2);
        }

        if (_error == FatError.None)
        {
            _error = FatError.Damaged;
        }

        return -1;
    }

    /// <summary>
    /// The upper case of <paramref name="character"/>: ASCII's by itself (7.2.5, table 24), any other's by the volume's
    /// up-case table; itself where the table cannot be used, and on a device's failure, with <see cref="Error"/> set.
    /// </summary>
    private char Upper(char character)
    {
        if (character < 128)
        {
            return character >= 'a' && character <= 'z' ? (char)(character - 32) : character;
        }

        if (_table == 0 && !Table())
        {
            return character;
        }

        // the table as it is on the volume (7.2.5): each number the upper case of the next char, but 0xFFFF, which says
        // that as many as the number after it are their own
        var chain = new ExFatChain(_table, false);
        uint next = 0;                          // the char the next number is for
        bool run = false;
        for (uint at = 0; at < _tableSize && next <= character; at += 2)
        {
            if (!Load(ref chain, at >> 9))
            {
                break;
            }

            uint value = U16((int)(at & 511));
            if (run)
            {
                next += value;
                run = false;
            }
            else if (value == 0xFFFF)
            {
                run = true;
            }
            else if (next++ == character)
            {
                return (char)value;
            }
        }

        return character;
    }

    /// <summary>
    /// Finds the volume's up-case table in its root directory and checks its checksum (7.2.2), once: true when it was
    /// looked for, whether it can be used (_tableSize) or not; false on a device's failure, with <see cref="Error"/> set.
    /// </summary>
    private bool Table()
    {
        var root = new ExFatDirectory { Chain = new ExFatChain(_root, false), Entries = MostEntries };
        uint first = 0, size = 0, expected = 0;
        int at;
        for (uint number = 0; first == 0 && (at = Entry(ref root, number)) >= 0 && _sector[at] != 0; number++)
        {
            // at most a number for each of the 65536 chars
            if (_sector[at] == UpCase && U64(at + 24) <= 131072)
            {
                expected = U32(at + 4);
                first = U32(at + 20);
                size = U32(at + 24) & ~1u;
            }
        }

        var chain = new ExFatChain(first, false);
        uint sum = 0;
        for (uint i = 0; i < size && Load(ref chain, i >> 9); i++)
        {
            sum = (sum << 31 | sum >> 1) + _sector[(int)(i & 511)];
        }

        if (_error == FatError.Device)
        {
            return false;
        }

        _tableSize = _error == FatError.None && sum == expected ? size : 0;
        _table = first == 0 ? 1 : first;
        _error = FatError.None;
        return true;
    }
}
