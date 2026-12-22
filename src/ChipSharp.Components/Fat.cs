using System.Buffers.Binary;

namespace ChipSharp.Components;

/// <summary>
/// A FAT12, FAT16 or FAT32 file system on a block device: an SD card's, as a PC, a camera or a phone formats it, so a
/// log the chip writes opens on the PC, and a file the PC puts there the chip reads; or a small memory's (an FRAM, an
/// EEPROM, a piece of flash), which <see cref="Format"/> makes. Make one over the device and a buffer of 512 bytes,
/// <see cref="Mount"/> it, then open, read, write, list and delete files and directories by their path:
/// <code>
/// Span&lt;byte&gt; sector = stackalloc byte[512];           // the volume's one sector buffer
/// var disk = new Fat&lt;SdCard&gt;(card, sector);
/// if (disk.Mount() &amp;&amp; disk.Append("LOG.TXT", out var log))
/// {
///     disk.Write(ref log, "hello\r\n"u8);
///     disk.Close(ref log);                               // the data, its size and the FAT on the card
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The volume is found as FatFs (ChaN, R0.16) finds it: block 0 is a FAT boot sector (a card formatted with no
/// partition table, a "superfloppy"), or an MBR whose four partitions it tries in order, whatever their type byte says;
/// the first that holds a FAT boot sector is the volume. Its boot sector is checked as FatFs checks it (512-byte
/// sectors, a power-of-two cluster of at most 128 sectors, one or two FATs, each big enough for every cluster, the
/// numbers adding up within the partition and the device), and its kind comes from its number of clusters alone, as
/// Microsoft's FAT specification (fatgen103, version 1.03, "FAT Type Determination") says: below 4085 clusters FAT12,
/// below 65525 FAT16, else FAT32. A FAT12 entry is 12 bits, two entries in three bytes (an even cluster's the low 12
/// bits of its two bytes, an odd one's the high 12), so one entry in three of a FAT's block boundaries has a byte in
/// each block: it reads and writes those as two blocks. exFAT (what SDXC cards of 64 GB and more come formatted with)
/// it does not read: <see cref="FatError.Unsupported"/>; format such a card FAT32, or read it with <see cref="ExFat{TDevice}"/>.
/// </para>
/// <para>
/// Paths are 8.3 names separated by '/' or '\' ("DATA/LOGS/LOG1.TXT", a '/' in front or none), compared without case
/// (<see cref="Fat.ShortName"/> says which names are 8.3 names). It writes short names only, never a long name; it
/// reads directories with long names, whose files it finds by their 8.3 alias ("LONGFI~1.TXT"), and deletes a file's
/// long name with it. A file is created with the ARCHIVE attribute and <see cref="Time"/> as its time; a READ_ONLY one
/// is read but not written, cut or deleted.
/// </para>
/// <para>
/// <see cref="Format"/> makes a volume on a device nobody can format on a PC (a memory chip soldered to the board, a
/// piece of the chip's own flash): FAT12 up to 2 MB, FAT16 above, up to 2 GB, with no partition table, one FAT and the
/// smallest cluster that fits, so the most of a small device holds files (<see cref="Format"/> lists the shapes).
/// </para>
/// <para>
/// Allocation is FatFs's: a growing file takes the cluster after its last one when that is free, else the search goes
/// on from the last cluster taken (FAT32's FSInfo keeps it, Nxt_Free); FAT32's count of free clusters, FSInfo's
/// Free_Count, is used when it is in range and kept right as clusters are taken and freed, so fsck.fat finds the volume
/// clean. Each change of the FAT goes to both FATs (FAT32 with mirroring off: the active one); a new directory's cluster
/// is zeroed, with "." and ".." in it (".." 0 for a child of the root). FAT32's backup boot sector is never written.
/// </para>
/// <para>
/// The buffer the program passes is the volume's only one, so every read and write goes through it, a block at a time:
/// it holds one block of the device, which it writes back (when it changed) before it reads another and in
/// <see cref="Flush()"/>. A <see cref="FatFile"/> is a few numbers and no buffer, so a program has as many files open as
/// it likes at no cost in RAM; reading or writing two files by turns makes the buffer go back and forth between their
/// blocks. A file's size and first cluster reach its directory entry in <see cref="Flush(ref FatFile)"/> and
/// <see cref="Close"/>, so close a file (or flush it) before the power goes, or its new clusters are lost. Each write
/// of a whole block, or one past the file's end, writes without reading first. Two volumes need two buffers.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program: each method returns false (or -1, or fewer bytes than asked) and
/// sets <see cref="Error"/>, which a call that succeeds sets to <see cref="FatError.None"/>. Nothing waits but the
/// device, and the device is the program's to call; the volume is a <c>ref struct</c> over the buffer, so it lives in a
/// method (<c>Main</c>), not in a field, and an interrupt handler cannot use it. Over the device's interface as a type
/// argument (<c>where TDevice : struct, IBlockDevice</c>), ChipSharp calls the device's methods directly.
/// </para>
/// <para>
/// Plain C# over <see cref="IBlockDevice"/>, with no call of ChipSharp.Hardware: ChipSharp compiles what a program calls
/// of it with the program (a program that only reads has none of the code that writes), and on .NET it runs as it is,
/// over any struct that implements the interface (the tests' disk images).
/// </para>
/// </remarks>
/// <typeparam name="TDevice">The device's type: <see cref="SdCard"/>, or a test's own.</typeparam>
public ref struct Fat<TDevice> where TDevice : struct, IBlockDevice
{
    // a FAT entry as Link gives it, FAT12's and FAT16's widened to FAT32's: 0 is free, 2 to Clusters + 1 the next cluster
    private const uint End = 0x0FFFFFF8;        // and up: the chain's end (0x0FFFFFF7 marks a bad cluster)
    private const uint Last = 0x0FFFFFFF;       // the end a chain is given (FAT16's 0xFFFF, FAT12's 0xFFF)
    private const uint Fault = 1;               // what Link gives when the FAT cannot be read
    private const uint None = uint.MaxValue;    // no block in the buffer; FSInfo's "not known"

    // the attribute bits of a directory entry (fatgen103 "FAT Directory Structure")
    private const byte ReadOnly = 0x01;
    private const byte Label = 0x08;            // the volume's label (0x0F with the bits below it: a long name's part)
    private const byte Directory = 0x10;
    private const byte Archive = 0x20;

    private TDevice _device;
    private readonly Span<byte> _sector;
    private uint _cached;                       // the block in _sector; None for none
    private uint _fat;                          // the first block of the FAT it reads (the first, or FAT32's active one)
    private uint _fatSize;                      // the blocks of one FAT
    private uint _data;                         // the first block of cluster 2
    private uint _root;                         // FAT12, FAT16: the root directory's first block; FAT32: its first cluster
    private uint _clusters;                     // CountofClusters: the clusters are 2 to _clusters + 1
    private uint _info;                         // FAT32: the FSInfo block; 0 for none
    private uint _free;                         // the free clusters; None while not known
    private uint _next;                         // the last cluster taken: where the search for a free one goes on
    private ushort _entries;                    // FAT12 and FAT16: the root directory's entries
    private byte _shift;                        // the blocks of a cluster are 1 << _shift
    private byte _copies;                       // the FATs written: NumFATs, or FAT32's active one alone
    private bool _dirty;                        // _sector differs from its block on the device
    private bool _infoChanged;                  // _free or _next differ from FSInfo's
    private FatType _type;
    private FatError _error;

    /// <summary>
    /// A volume on <paramref name="device"/>, which the program has opened, with <paramref name="sector"/> as its
    /// buffer: 512 bytes (a longer span's first 512), <c>stackalloc byte[512]</c> or a <c>static byte[]</c> of the
    /// program's. It reads nothing yet: <see cref="Mount"/>.
    /// </summary>
    public Fat(TDevice device, Span<byte> sector)
    {
        _device = device;
        _sector = sector.Length > 512 ? sector.Slice(0, 512) : sector;
        _cached = None;
        Time = 0x28210000;                      // Fat.Stamp(2000, 1, 1, 0, 0, 0)
    }

    /// <summary>The volume's kind: <see cref="FatType.None"/> until <see cref="Mount"/> succeeds.</summary>
    public readonly FatType Type => _type;

    /// <summary>Why the last call failed; <see cref="FatError.None"/> when it did not.</summary>
    public readonly FatError Error => _error;

    /// <summary>The device, as the volume has it (a copy): e.g. its own error, after <see cref="FatError.Device"/>.</summary>
    public readonly TDevice Device => _device;

    /// <summary>The bytes of a cluster, 512 to 65536; 0 before <see cref="Mount"/>.</summary>
    public readonly uint ClusterBytes => _clusters == 0 ? 0 : 512u << _shift;

    /// <summary>The clusters of the volume (its data area, CountofClusters): 2 to <see cref="Clusters"/> + 1 are its numbers.</summary>
    public readonly uint Clusters => _clusters;

    /// <summary>
    /// The time a file or directory created or written gets, as <see cref="Fat.Stamp"/> makes it: e.g.
    /// <c>disk.Time = Fat.Stamp(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);</c>. A chip without a
    /// clock has the same time for every file: 1 January 2000, unless the program sets one.
    /// </summary>
    public uint Time { readonly get; set; }

    /// <summary>
    /// Finds the volume (block 0, or the first of the MBR's partitions that holds a FAT boot sector), checks its boot
    /// sector and reads FAT32's FSInfo. True when it is FAT12, FAT16 or FAT32; false with
    /// <see cref="FatError.NoFileSystem"/>, <see cref="FatError.Unsupported"/> (exFAT, a damaged boot sector) or
    /// <see cref="FatError.Device"/>. It forgets what it had in its buffer: flush first when remounting.
    /// </summary>
    public bool Mount()
    {
        _type = FatType.None;
        _clusters = 0;
        _cached = None;
        _dirty = false;
        _infoChanged = false;
        _error = FatError.None;
        uint start = 0, size = 0;
        int kind = Kind(0);
        if (kind < 0)
        {
            return false;
        }

        if (kind != 0)
        {
            // an MBR (0x55AA, each entry's boot flag 0x00 or 0x80): the first partition with a FAT boot sector, its type
            // byte unread (FatFs's find_volume); one that starts past the device's end is none
            var error = kind == 1 ? FatError.Unsupported : FatError.NoFileSystem;
            uint blocks = _device.BlockCount;
            for (int at = 446; kind != 0 && at < 510; at += 16)
            {
                if (!Load(0))
                {
                    return false;
                }

                if (_sector[510] != 0x55 || _sector[511] != 0xAA || (_sector[at] & 0x7F) != 0)
                {
                    break;
                }

                start = U32(at + 8);
                size = U32(at + 12);
                if (_sector[at + 4] != 0 && start != 0 && (blocks == 0 || start < blocks))
                {
                    kind = Kind(start);
                    if (kind < 0)
                    {
                        return false;
                    }

                    if (kind == 1)
                    {
                        error = FatError.Unsupported;
                    }
                }
            }

            if (kind != 0)
            {
                _error = error;
                return false;
            }
        }

        return Layout(start, size);
    }

    /// <summary>
    /// Writes a new, empty volume over the whole device (its <see cref="IBlockDevice.BlockCount"/> blocks from block 0,
    /// with no partition table), then mounts it: true when it is mounted. What the device held is gone. The shape is the
    /// smallest that fits: one reserved block (the boot sector), one FAT, a root directory of 16 entries for each 64 KB of
    /// the device (one block; 16 to 512 entries), and clusters of one block: FAT12 when that makes at most 4084 clusters
    /// (a device of up to 2 MB), else FAT16 from 4087 clusters (some drivers count 4085 and 4086 as FAT12, so mkfs.fat
    /// makes neither), a larger cluster only where those do not fit (above 32 MB, up to 2 GB). Of the memory chips: 2 KB
    /// leaves 1 cluster of 512 bytes, 4 KB 5, 8 KB 13, 32 KB 61, 64 KB 125, 128 KB 252, 512 KB 1012, 1 MB 2025, 2 MB 4051
    /// (FAT12); 4 MB 8127 (FAT16). The boot sector is written last, and its volume ID is <see cref="Time"/>. False with
    /// <see cref="FatError.Unsupported"/> for a device of fewer than 4 blocks (or none, as one not open says), or more
    /// than about 2 GB (FAT32: format such a card on a PC); <see cref="FatError.Device"/> when a write failed (or the
    /// volume, made with <c>default</c>, has no buffer).
    /// </summary>
    public bool Format()
    {
        _type = FatType.None;
        _clusters = 0;
        _fatSize = 0;                           // no block is a FAT's yet: each is written once
        _cached = None;
        _dirty = false;
        _infoChanged = false;
        _error = FatError.None;
        if (_sector.Length != 512)
        {
            _error = FatError.Device;           // no buffer (a volume made with default): the device would refuse it
            return false;
        }

        // the shape: clusters of 1, 2, 4 ... 64 blocks, FAT12 (1 to 4084 clusters) then FAT16 (4087 to 65524) with each,
        // the first that fits; its FAT the fewest blocks that hold an entry for each cluster the rest leaves
        uint total = _device.BlockCount;
        uint root = total >> 7;
        root = root == 0 ? 1 : root > 32 ? 32 : root;
        uint fat = 0;
        byte shift = 0;
        bool fat12 = false, found = false;
        for (uint shape = 0; shape < 14 && !found; shape++)
        {
            shift = (byte)(shape >> 1);
            fat12 = (shape & 1) == 0;
            uint clusters;
            fat = 1;
            while (true)
            {
                uint system = 1 + root + fat;
                clusters = system < total ? (total - system) >> shift : 0;
                if (clusters > 70000)
                {
                    break;                      // more than either takes, whatever its FAT (257 blocks at most)
                }

                // the bytes of the entries, the two reserved ones too: 1.5 each (FAT12) or 2 (FAT16)
                uint bytes = clusters + 2;
                bytes = fat12 ? bytes + ((bytes + 1) >> 1) : bytes << 1;
                if ((bytes + 511) >> 9 <= fat)
                {
                    break;
                }

                fat++;
            }

            found = fat12 ? clusters - 1 < 4084 : clusters - 4087 < 65525 - 4087;
        }

        if (!found)
        {
            _error = FatError.Unsupported;
            return false;
        }

        // the FAT, its first two entries the media byte (0xF8) and an end of chain, and the root directory, zeroed
        uint first = 1 + fat + root;
        for (uint block = 1; block < first; block++)
        {
            if (!Fresh(block))
            {
                return false;
            }

            if (block == 1)
            {
                Put32(0, fat12 ? 0x00FFFFF8u : 0xFFFFFFF8u);
            }
        }

        // the boot sector (fatgen103 "Boot Sector and BPB"), last
        if (!Fresh(0))
        {
            return false;
        }

        _sector[0] = 0xEB;                      // a jump, as every boot sector starts
        _sector[1] = 0x3C;
        _sector[2] = 0x90;
        "CHIPSHRP"u8.CopyTo(_sector.Slice(3));
        Put16(11, 512);
        _sector[13] = (byte)(1 << shift);
        Put16(14, 1);
        _sector[16] = 1;
        Put16(17, root << 4);
        if (total < 65536)
        {
            Put16(19, total);
        }
        else
        {
            Put32(32, total);
        }

        _sector[21] = 0xF8;                     // a fixed disk
        Put16(22, fat);
        Put16(24, 16);                          // sectors a track and heads, as mkfs.fat gives a small device: unused
        Put16(26, 2);
        _sector[36] = 0x80;                     // a hard disk's drive number
        _sector[38] = 0x29;                     // the serial number, label and kind follow
        Put32(39, Time);
        "NO NAME    FAT12   "u8.CopyTo(_sector.Slice(43));
        if (!fat12)
        {
            _sector[58] = (byte)'6';
        }

        _sector[510] = 0x55;
        _sector[511] = 0xAA;
        return Store() && Mount();
    }

    /// <summary>
    /// Opens the file at <paramref name="path"/>, at its start, to read and write (a READ_ONLY one to read).
    /// False with <see cref="FatError.NotFound"/>, <see cref="FatError.NotAFile"/>, <see cref="FatError.BadName"/>, ...
    /// </summary>
    public bool Open(scoped ReadOnlySpan<char> path, out FatFile file)
    {
        file = default;
        if (!Begin())
        {
            return false;
        }

        int at = Locate(path, out _, out _);
        if (at < 0)
        {
            return false;
        }

        if ((_sector[at + 11] & Directory) != 0)
        {
            _error = FatError.NotAFile;
            return false;
        }

        file = Opened(at);
        return true;
    }

    /// <summary>
    /// Creates the file at <paramref name="path"/>, empty, in a directory that is there; a file that is there is cut to
    /// nothing (its clusters freed). False with <see cref="FatError.ReadOnly"/>, <see cref="FatError.NotAFile"/>,
    /// <see cref="FatError.DirectoryFull"/>, <see cref="FatError.Full"/>, ...
    /// </summary>
    public bool Create(scoped ReadOnlySpan<char> path, out FatFile file) => Make(path, out file, false);

    /// <summary>
    /// Opens the file at <paramref name="path"/> at its end, to add to it, or creates it, empty, as
    /// <see cref="Create"/> does: a log's way.
    /// </summary>
    public bool Append(scoped ReadOnlySpan<char> path, out FatFile file) => Make(path, out file, true);

    /// <summary>
    /// Reads from the file's <see cref="FatFile.Position"/> into <paramref name="data"/>, and moves on: the bytes read,
    /// as many as fit unless the file ends first; 0 at its end. Fewer on a failure, with <see cref="Error"/> set
    /// (<see cref="FatError.Device"/>, <see cref="FatError.Damaged"/>), and -1 when it read none.
    /// </summary>
    public int Read(ref FatFile file, scoped Span<byte> data)
    {
        if (!Begin(file))
        {
            return -1;
        }

        uint left = file.Size - file.Position;
        int count = (uint)data.Length < left ? data.Length : (int)left;
        int done = 0;
        while (done < count)
        {
            uint block = Place(file, out uint cluster);
            if (block == 0)
            {
                if (_error == FatError.None)
                {
                    _error = FatError.Damaged;          // the chain ends before the file does
                }

                return done > 0 ? done : -1;
            }

            if (!Load(block))
            {
                return done > 0 ? done : -1;
            }

            int offset = (int)(file.Position & 511);
            int length = Math.Min(512 - offset, count - done);
            _sector.Slice(offset, length).CopyTo(data.Slice(done));
            done += length;
            file.Position += (uint)length;
            file.Cluster = cluster;
        }

        return done;
    }

    /// <summary>
    /// Writes <paramref name="data"/> at the file's <see cref="FatFile.Position"/> (over what is there, and on past its
    /// end, taking clusters as it grows), and moves on: the bytes written, fewer than asked on a failure, with
    /// <see cref="Error"/> set (<see cref="FatError.Full"/>, <see cref="FatError.Device"/>, ...). They are in the buffer
    /// and on the device's blocks it left; <see cref="Flush(ref FatFile)"/> or <see cref="Close"/> puts the rest there.
    /// </summary>
    public int Write(ref FatFile file, scoped ReadOnlySpan<byte> data)
    {
        if (!Begin(file))
        {
            return 0;
        }

        if ((file.Flags & FatFile.ReadOnly) != 0)
        {
            _error = FatError.ReadOnly;
            return 0;
        }

        // fatgen103: a file has at most 0xFFFFFFFF bytes
        uint room = uint.MaxValue - file.Position;
        int count = (uint)data.Length > room ? (int)room : data.Length;
        int done = 0;
        while (done < count)
        {
            uint block = Place(file, out uint cluster);
            if (block == 0)
            {
                // the chain ends where the file does: a cluster more, after its last (or its first)
                if (_error != FatError.None)
                {
                    break;
                }

                cluster = Allocate(file.Position == 0 ? 0 : file.Cluster);
                if (cluster == 0)
                {
                    break;
                }

                if (file.Position == 0)
                {
                    file.First = cluster;
                }

                block = Block(cluster);
            }

            int offset = (int)(file.Position & 511);
            int length = Math.Min(512 - offset, count - done);
            if (offset == 0 && (length == 512 || file.Position >= file.Size) ? !Fresh(block) : !Load(block))
            {
                break;
            }

            data.Slice(done, length).CopyTo(_sector.Slice(offset));
            _dirty = true;
            done += length;
            file.Position += (uint)length;
            file.Cluster = cluster;
            if (file.Position > file.Size)
            {
                file.Size = file.Position;
            }

            file.Flags |= FatFile.Changed;
        }

        if (done < data.Length && _error == FatError.None)
        {
            _error = FatError.Full;
        }

        return done;
    }

    /// <summary>
    /// Moves the file's <see cref="FatFile.Position"/> to <paramref name="position"/>, 0 to its size (following its
    /// chain from the start). False with <see cref="FatError.OutOfRange"/> past its end.
    /// </summary>
    public bool Seek(ref FatFile file, uint position)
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

        uint cluster = 0;
        if (position != 0)
        {
            // the cluster of the byte before the position
            cluster = file.First;
            for (uint hops = (position - 1) >> (_shift + 9); hops > 0 && cluster - 2 < _clusters; hops--)
            {
                cluster = Follow(cluster);
            }

            if (cluster - 2 >= _clusters)
            {
                if (_error == FatError.None)
                {
                    _error = FatError.Damaged;
                }

                return false;
            }
        }

        file.Position = position;
        file.Cluster = cluster;
        return true;
    }

    /// <summary>
    /// Puts what the file wrote on the device: the buffer's block, the file's directory entry (its size, first cluster
    /// and <see cref="Time"/>, when it wrote) and FAT32's FSInfo. True when the device has them all.
    /// </summary>
    public bool Flush(ref FatFile file)
    {
        if (!Begin(file))
        {
            return false;
        }

        if ((file.Flags & FatFile.Changed) != 0)
        {
            if (!Load(file.Entry))
            {
                return false;
            }

            Update(file.Index << 5, file.First, file.Size);
        }

        if (!Flush())
        {
            return false;
        }

        file.Flags = (byte)(file.Flags & ~FatFile.Changed);
        return true;
    }

    /// <summary>
    /// Flushes the file (<see cref="Flush(ref FatFile)"/>), then closes it: true when it is on the device; false, and
    /// still open, when the flush failed (call it again). A file only read needs no close.
    /// </summary>
    public bool Close(ref FatFile file)
    {
        if (!Flush(ref file))
        {
            return false;
        }

        file = default;
        return true;
    }

    /// <summary>
    /// The entry of the file or directory at <paramref name="path"/>: true when it is there; false with
    /// <see cref="FatError.NotFound"/>, ...
    /// </summary>
    public bool Find(scoped ReadOnlySpan<char> path, out FatEntry entry)
    {
        entry = default;
        if (!Begin())
        {
            return false;
        }

        int at = Locate(path, out _, out _);
        if (at < 0)
        {
            return false;
        }

        entry = new FatEntry(_sector.Slice(at, 32), Cluster(at));
        return true;
    }

    /// <summary>
    /// Deletes the file, or the empty directory, at <paramref name="path"/>: its entry and its long name's entries
    /// marked deleted, its clusters freed, all on the device. False with <see cref="FatError.NotFound"/>,
    /// <see cref="FatError.NotEmpty"/>, <see cref="FatError.ReadOnly"/>, ... A file open is not to be used after.
    /// </summary>
    public bool Delete(scoped ReadOnlySpan<char> path)
    {
        if (!Begin())
        {
            return false;
        }

        int at = Locate(path, out var directory, out var name);
        if (at < 0)
        {
            return false;
        }

        byte attributes = _sector[at + 11];
        if ((attributes & ReadOnly) != 0)
        {
            _error = FatError.ReadOnly;
            return false;
        }

        uint cluster = Cluster(at);
        if ((attributes & Directory) != 0)
        {
            var inside = new FatDirectory { Start = cluster };
            while ((at = Following(ref inside)) >= 0)
            {
                if (_sector[at] != '.')
                {
                    _error = FatError.NotEmpty;
                    return false;
                }
            }

            if (_error != FatError.None)
            {
                return false;
            }
        }

        // 0xE5 in each entry from the long name's first to the short one (FatFs's dir_remove)
        var run = directory;
        run.Cluster = directory.RunCluster;
        run.Seen = directory.RunSeen;
        while (true)
        {
            at = At(run);
            if (at < 0)
            {
                return false;
            }

            _sector[at] = 0xE5;
            _dirty = true;
            if (run.Seen == directory.Seen)
            {
                break;
            }

            if (!Step(ref run))
            {
                return false;
            }
        }

        return Release(cluster) && Flush();
    }

    /// <summary>
    /// Creates a directory at <paramref name="path"/>, in a directory that is there: a zeroed cluster with its "." and
    /// ".." entries, all on the device. False with <see cref="FatError.Exists"/>, <see cref="FatError.Full"/>, ...
    /// </summary>
    public bool CreateDirectory(scoped ReadOnlySpan<char> path)
    {
        if (!Begin())
        {
            return false;
        }

        int at = Locate(path, out var directory, out var name);
        if (at >= 0)
        {
            _error = FatError.Exists;
            return false;
        }

        if (at < -1)
        {
            return false;
        }

        _error = FatError.None;
        if (Vacant(ref directory) < 0)
        {
            return false;
        }

        uint cluster = Allocate(0);
        if (cluster == 0 || !Zero(cluster))
        {
            return false;
        }

        // Zero left the cluster's first block in the buffer; ".." is the parent's first cluster, 0 for the root
        Fill(0, FatName.Dot, Directory, cluster);
        Fill(32, FatName.DotDot, Directory, directory.Start);
        at = At(directory);
        if (at < 0)
        {
            return false;
        }

        Fill(at, name, Directory, cluster);
        return Flush();
    }

    /// <summary>
    /// The directory at <paramref name="path"/> ("" or "/" for the root), to list with <see cref="Next"/>: true when it
    /// is there; false with <see cref="FatError.NotFound"/>, <see cref="FatError.NotADirectory"/>, ...
    /// </summary>
    public bool OpenDirectory(scoped ReadOnlySpan<char> path, out FatDirectory directory)
    {
        directory = default;
        if (!Begin())
        {
            return false;
        }

        if (path.Length == 0 || (path.Length == 1 && (path[0] == '/' || path[0] == '\\')))
        {
            return true;
        }

        int at = Locate(path, out _, out _);
        if (at < 0)
        {
            return false;
        }

        if ((_sector[at + 11] & Directory) == 0)
        {
            _error = FatError.NotADirectory;
            return false;
        }

        directory = new FatDirectory { Start = Cluster(at) };
        return true;
    }

    /// <summary>
    /// The directory's next file or directory, in the order of its entries: true with it in <paramref name="entry"/>;
    /// false at its end (<see cref="Error"/> <see cref="FatError.None"/>) or on a failure. It skips free and deleted
    /// entries, long names' parts, the volume's label, "." and "..".
    /// </summary>
    public bool Next(ref FatDirectory directory, out FatEntry entry)
    {
        entry = default;
        if (!Begin())
        {
            return false;
        }

        int at;
        while ((at = Following(ref directory)) >= 0)
        {
            if ((_sector[at + 11] & Label) == 0 && _sector[at] != '.')
            {
                entry = new FatEntry(_sector.Slice(at, 32), Cluster(at));
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The free clusters (times <see cref="ClusterBytes"/>: the free bytes): FAT32's FSInfo count when it is in range,
    /// else counted in the FAT once (which reads the whole FAT: seconds on a big card) and kept. 0 also on a failure,
    /// with <see cref="Error"/> set.
    /// </summary>
    public uint FreeClusters()
    {
        if (!Begin())
        {
            return 0;
        }

        if (_free == None)
        {
            uint count = 0;
            for (uint cluster = 2; cluster - 2 < _clusters; cluster++)
            {
                if (Link(cluster) == 0)
                {
                    count++;
                }

                if (_error != FatError.None)
                {
                    return 0;
                }
            }

            _free = count;
            _infoChanged = true;
        }

        return _free;
    }

    /// <summary>
    /// Puts what the volume has in its buffer on the device, and FAT32's FSInfo (the free count and the last cluster
    /// taken) when they changed: true when the device has it. <see cref="Flush(ref FatFile)"/> does this too.
    /// </summary>
    public bool Flush()
    {
        if (!Begin())
        {
            return false;
        }

        if (_infoChanged && _info != 0)
        {
            // FSInfo (fatgen103 "FAT32 FSInfo Sector Structure"), its signatures written too
            if (!Fresh(_info))
            {
                return false;
            }

            Put32(0, 0x41615252);
            Put32(484, 0x61417272);
            Put32(488, _free);
            Put32(492, _next);
            Put32(508, 0xAA550000);
            _infoChanged = false;
        }

        return Store();
    }

    // ---- the volume

    /// <summary>
    /// What block <paramref name="block"/> is: 0 a FAT boot sector (a jump, 0x55AA, 512-byte sectors, a power-of-two
    /// cluster, reserved sectors, one or two FATs: FatFs's check_fs); 1 a boot sector whose numbers it does not take
    /// (exFAT's, other sector sizes, a damaged one); 2 neither; -1 when it cannot be read.
    /// </summary>
    private int Kind(uint block)
    {
        if (!Load(block))
        {
            return -1;
        }

        byte jump = _sector[0];
        if (_sector[510] != 0x55 || _sector[511] != 0xAA || (jump != 0xEB && jump != 0xE9 && jump != 0xE8))
        {
            return 2;
        }

        uint perCluster = _sector[13];
        return U16(11) == 512 && perCluster != 0 && (perCluster & (perCluster - 1)) == 0 && U16(14) != 0
            && _sector[16] - 1u < 2 ? 0 : 1;
    }

    /// <summary>
    /// Takes the boot sector in the buffer, at block <paramref name="start"/> of a partition of
    /// <paramref name="size"/> blocks (0: the whole device), as the volume: true when its numbers add up (FatFs's
    /// mount_volume).
    /// </summary>
    private bool Layout(uint start, uint size)
    {
        byte shift = 0;
        while (1u << shift < _sector[13])
        {
            shift++;
        }

        uint reserved = U16(14);
        uint fats = _sector[16];
        uint entries = U16(17);
        uint total = U16(19);
        if (total == 0)
        {
            total = U32(32);
        }

        uint fatSize = U16(22);
        if (fatSize == 0)
        {
            fatSize = U32(36);
        }

        // the blocks before the data: reserved, the FATs, FAT12's and FAT16's root directory (32 bytes an entry)
        uint system = reserved + (entries >> 4);
        uint clusters = 0;
        if ((entries & 15) == 0 && fatSize <= total >> 1 && system <= total && fats * fatSize <= total - system)
        {
            clusters = (total - system - fats * fatSize) >> shift;
        }

        _shift = shift;
        _type = clusters < 4085 ? FatType.Fat12 : clusters < 65525 ? FatType.Fat16 : FatType.Fat32;
        bool fat32 = _type == FatType.Fat32;
        uint fatFirst = start + reserved;
        // FAT32's ExtFlags: bit 7 set, only the FAT that bits 0 to 3 say is used (and written)
        bool single = fat32 && (U16(40) & 0x80) != 0;
        uint active = single ? U16(40) & 15u : 0;
        uint device = _device.BlockCount;
        // the bytes of a FAT entry for each cluster and the two reserved ones: 1.5 each (FAT12), 2 (FAT16) or 4 (FAT32)
        uint needed = clusters + 2;
        needed = _type == FatType.Fat12 ? needed + ((needed + 1) >> 1) : needed << (fat32 ? 2 : 1);
        if (clusters != 0
            && (fat32 ? entries == 0 && U16(42) == 0 && clusters <= 0x0FFFFFF5 && U32(44) - 2 < clusters : entries != 0)
            && fatSize >= (needed + 511) >> 9
            && (size == 0 || total <= size) && (device == 0 || start + total <= device) && active < fats)
        {
            _clusters = clusters;
            _fatSize = fatSize;
            _fat = fatFirst + active * fatSize;
            _copies = (byte)(single ? 1 : fats);
            _data = fatFirst + fats * fatSize + (entries >> 4);
            _root = fat32 ? U32(44) : fatFirst + fats * fatSize;
            _entries = (ushort)entries;
            _next = clusters + 1;
            _free = None;
            _info = 0;
            uint info = U16(48);
            if (fat32 && info - 1 < reserved - 1)
            {
                // FSInfo in the reserved blocks: its numbers when its three signatures are there and they are in range
                _info = start + info;
                if (!Load(_info))
                {
                    _type = FatType.None;
                    return false;
                }

                if (U32(0) == 0x41615252 && U32(484) == 0x61417272 && U32(508) == 0xAA550000)
                {
                    uint free = U32(488);
                    uint next = U32(492);
                    if (free <= clusters)
                    {
                        _free = free;
                    }

                    if (next - 2 < clusters)
                    {
                        _next = next;
                    }
                }
            }

            return true;
        }

        _type = FatType.None;
        _error = FatError.Unsupported;
        return false;
    }

    /// <summary>True when a volume is mounted; else false with <see cref="FatError.NotMounted"/>. Sets <see cref="Error"/>.</summary>
    private bool Begin()
    {
        _error = _type != FatType.None ? FatError.None : FatError.NotMounted;
        return _error == FatError.None;
    }

    /// <summary>True when a volume is mounted and <paramref name="file"/> is open.</summary>
    private bool Begin(in FatFile file)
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

    /// <summary>Reads <paramref name="block"/> into the buffer, unless it is there, writing back the one it held when it changed.</summary>
    private bool Load(uint block)
    {
        if (block == _cached)
        {
            return true;
        }

        if (!Store())
        {
            return false;
        }

        if (!_device.ReadBlock(block, _sector))
        {
            _cached = None;
            _error = FatError.Device;
            return false;
        }

        _cached = block;
        return true;
    }

    /// <summary>
    /// Makes the buffer <paramref name="block"/>, zeroed and to be written, without reading it (its bytes are new);
    /// the block it held written back first.
    /// </summary>
    private bool Fresh(uint block)
    {
        if (block != _cached && !Store())
        {
            return false;
        }

        _cached = block;
        _sector.Clear();
        _dirty = true;
        return true;
    }

    /// <summary>Writes the buffer to its block when it changed: a block of the FAT to each FAT.</summary>
    private bool Store()
    {
        if (!_dirty)
        {
            return true;
        }

        uint block = _cached;
        uint copies = _cached - _fat < _fatSize ? _copies : 1u;
        for (uint copy = 0; copy < copies; copy++, block += _fatSize)
        {
            if (!_device.WriteBlock(block, _sector))
            {
                _error = FatError.Device;
                return false;
            }
        }

        _dirty = false;
        return true;
    }

    private readonly uint U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_sector.Slice(at));

    private readonly uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_sector.Slice(at));

    private void Put16(int at, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(_sector.Slice(at), (ushort)value);
        _dirty = true;
    }

    private void Put32(int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_sector.Slice(at), value);
        _dirty = true;
    }

    // ---- the FAT

    /// <summary>The first block of <paramref name="cluster"/>.</summary>
    private readonly uint Block(uint cluster) => _data + ((cluster - 2) << _shift);

    /// <summary>
    /// The FAT's entry for <paramref name="cluster"/>, FAT32's 28 bits, FAT16's 0xFFF7 and up and FAT12's 0xFF7 and up
    /// widened to 0x0FFFFFF7 and up; <see cref="Fault"/> when the FAT cannot be read.
    /// </summary>
    private uint Link(uint cluster)
    {
        if (_type == FatType.Fat12)
        {
            // fatgen103: the entry's two bytes at cluster * 1.5, the second maybe in the next block; an odd cluster's
            // the high 12 bits of them, an even one's the low 12
            uint place = cluster + (cluster >> 1);
            if (!Load(_fat + (place >> 9)))
            {
                return Fault;
            }

            uint pair = _sector[(int)(place & 511)];
            place++;
            if (!Load(_fat + (place >> 9)))
            {
                return Fault;
            }

            pair |= (uint)_sector[(int)(place & 511)] << 8;
            pair = (cluster & 1) != 0 ? pair >> 4 : pair & 0xFFF;
            return pair >= 0xFF7 ? pair | 0x0FFFF000 : pair;
        }

        bool fat32 = _type == FatType.Fat32;
        uint offset = cluster << (fat32 ? 2 : 1);
        if (!Load(_fat + (offset >> 9)))
        {
            return Fault;
        }

        int at = (int)(offset & 511);
        if (fat32)
        {
            return U32(at) & 0x0FFFFFFF;
        }

        uint value = U16(at);
        return value >= 0xFFF7 ? value | 0x0FFF0000 : value;
    }

    /// <summary>
    /// Sets the FAT's entry for <paramref name="cluster"/>, FAT32's top 4 bits kept, and the 4 bits of the FAT12 entry
    /// that shares a byte with it (fatgen103).
    /// </summary>
    private bool SetLink(uint cluster, uint value)
    {
        if (_type == FatType.Fat12)
        {
            // the entry's two bytes, as Link reads them; across two blocks, the first is written back when the second
            // is read
            uint place = cluster + (cluster >> 1);
            bool odd = (cluster & 1) != 0;
            if (!Load(_fat + (place >> 9)))
            {
                return false;
            }

            int low = (int)(place & 511);
            _sector[low] = (byte)(odd ? (_sector[low] & 0x0Fu) | (value << 4) : value);
            _dirty = true;
            place++;
            if (!Load(_fat + (place >> 9)))
            {
                return false;
            }

            int high = (int)(place & 511);
            _sector[high] = (byte)(odd ? value >> 4 : (_sector[high] & 0xF0u) | ((value >> 8) & 0x0F));
            _dirty = true;
            return true;
        }

        bool fat32 = _type == FatType.Fat32;
        uint offset = cluster << (fat32 ? 2 : 1);
        if (!Load(_fat + (offset >> 9)))
        {
            return false;
        }

        int at = (int)(offset & 511);
        if (fat32)
        {
            Put32(at, (U32(at) & 0xF0000000) | value);
        }
        else
        {
            Put16(at, value);
        }

        return true;
    }

    /// <summary>
    /// The cluster after <paramref name="cluster"/> in its chain; 0 at the chain's end; <see cref="Fault"/> when the
    /// FAT cannot be read or the chain is broken (a free or bad cluster in it, or a number outside the volume:
    /// <see cref="FatError.Damaged"/>).
    /// </summary>
    private uint Follow(uint cluster)
    {
        uint next = Link(cluster);
        if (next >= End)
        {
            return 0;
        }

        if (next - 2 < _clusters)
        {
            return next;
        }

        if (_error == FatError.None)
        {
            _error = FatError.Damaged;
        }

        return Fault;
    }

    /// <summary>
    /// Takes a free cluster as the end of the chain that ends at <paramref name="previous"/> (0: a new chain), FatFs's
    /// create_chain's way: the one after <paramref name="previous"/> when it is free, else the first free one after
    /// the last taken, around to 2. The cluster; 0 when none is free (<see cref="FatError.Full"/>) or on a failure.
    /// </summary>
    private uint Allocate(uint previous)
    {
        uint last = _clusters + 1;
        uint found = 0;
        if (_free == 0)
        {
            _error = FatError.Full;
            return 0;
        }

        if (previous - 2 < last - 2 && Link(previous + 1) == 0)
        {
            found = previous + 1;
        }
        else
        {
            uint cluster = _next;
            do
            {
                cluster = cluster >= last ? 2 : cluster + 1;
                if (Link(cluster) == 0)
                {
                    found = cluster;
                    break;
                }
            }
            while (cluster != _next && _error == FatError.None);
        }

        if (_error != FatError.None)
        {
            return 0;
        }

        if (found == 0)
        {
            _error = FatError.Full;
            return 0;
        }

        if (!SetLink(found, Last) || (previous != 0 && !SetLink(previous, found)))
        {
            return 0;
        }

        _next = found;
        if (_free != None)
        {
            _free--;
        }

        _infoChanged = true;
        return found;
    }

    /// <summary>Frees the chain from <paramref name="cluster"/> on (nothing for 0): false on a failure.</summary>
    private bool Release(uint cluster)
    {
        while (cluster - 2 < _clusters)
        {
            uint next = Link(cluster);
            if (_error != FatError.None || !SetLink(cluster, 0))
            {
                return false;
            }

            if (_free != None)
            {
                _free++;
            }

            _infoChanged = true;
            cluster = next;                     // the end, or anything outside the volume, ends it
        }

        return true;
    }

    /// <summary>Zeroes <paramref name="cluster"/>, from its last block to its first, which it leaves in the buffer.</summary>
    private bool Zero(uint cluster)
    {
        uint block = Block(cluster);
        for (uint count = 1u << _shift; count > 0; count--)
        {
            if (!Fresh(block + count - 1))
            {
                return false;
            }
        }

        return true;
    }

    // ---- files

    /// <summary>
    /// The block of the file's byte at its position, with its cluster in <paramref name="cluster"/> (the next one in
    /// the chain when the position starts a cluster); 0 when the chain ends there (<see cref="Error"/> none) or on a
    /// failure.
    /// </summary>
    private uint Place(in FatFile file, out uint cluster)
    {
        cluster = file.Cluster;
        uint position = file.Position;
        if ((position & ((512u << _shift) - 1)) == 0)
        {
            cluster = position == 0 ? file.First : Follow(cluster);
            if (cluster == 0)
            {
                return 0;
            }
        }

        if (cluster - 2 >= _clusters)
        {
            if (_error == FatError.None)
            {
                _error = FatError.Damaged;
            }

            return 0;
        }

        return Block(cluster) + ((position >> 9) & ((1u << _shift) - 1));
    }

    /// <summary>The file whose entry is at <paramref name="at"/> in the buffer, open at its start.</summary>
    private readonly FatFile Opened(int at) => new()
    {
        First = Cluster(at),
        Size = U32(at + 28),
        Entry = _cached,
        Index = (byte)(at >> 5),
        Flags = (byte)(FatFile.Open | (_sector[at + 11] & ReadOnly)),
    };

    /// <summary>Create (<paramref name="append"/> false) and Append.</summary>
    private bool Make(scoped ReadOnlySpan<char> path, out FatFile file, bool append)
    {
        file = default;
        if (!Begin())
        {
            return false;
        }

        int at = Locate(path, out var directory, out var name);
        uint cut = 0;
        if (at >= 0)
        {
            byte attributes = _sector[at + 11];
            _error = (attributes & Directory) != 0 ? FatError.NotAFile
                : (attributes & ReadOnly) != 0 ? FatError.ReadOnly : FatError.None;
            if (_error != FatError.None)
            {
                return false;
            }

            if (!append)
            {
                cut = Cluster(at);
                Update(at, 0, 0);
            }
        }
        else
        {
            if (at < -1)
            {
                return false;
            }

            _error = FatError.None;
            at = Vacant(ref directory);
            if (at < 0)
            {
                return false;
            }

            Fill(at, name, Archive, 0);
        }

        var opened = Opened(at);
        if (!Release(cut) || (append && !Seek(ref opened, opened.Size)))
        {
            return false;
        }

        file = opened;
        return true;
    }

    // ---- directories

    /// <summary>The first cluster of the entry at <paramref name="at"/> in the buffer (FAT32's high half too).</summary>
    private readonly uint Cluster(int at) => U16(at + 26) | (_type == FatType.Fat32 ? U16(at + 20) << 16 : 0);

    /// <summary>
    /// Writes the entry at <paramref name="at"/>'s first cluster, size and <see cref="Time"/> (as the last write and
    /// the last access), and sets its ARCHIVE bit.
    /// </summary>
    private void Update(int at, uint cluster, uint size)
    {
        _sector[at + 11] |= Archive;
        Put16(at + 18, Time >> 16);
        Put16(at + 20, cluster >> 16);
        Put32(at + 22, Time);
        Put16(at + 26, cluster);
        Put32(at + 28, size);
    }

    /// <summary>Writes a new entry at <paramref name="at"/>: the name, the attributes, the cluster, size 0 and <see cref="Time"/> for each time.</summary>
    private void Fill(int at, FatName name, byte attributes, uint cluster)
    {
        _sector.Slice(at, 32).Clear();
        name.CopyTo(_sector.Slice(at));
        Put32(at + 14, Time);
        Update(at, cluster, 0);
        _sector[at + 11] = attributes;
    }

    /// <summary>
    /// Moves <paramref name="directory"/> on to its next entry: true; false at its end (<see cref="Error"/> none: its
    /// last entry, FAT12's or FAT16's root's last, or the 65536th) or on a failure.
    /// </summary>
    private bool Step(ref FatDirectory directory)
    {
        uint index = directory.Seen;
        if (index >= 65536)
        {
            return false;
        }

        if (directory.Start == 0 && _type != FatType.Fat32)
        {
            if (index >= _entries)
            {
                return false;
            }
        }
        else if (index == 0)
        {
            uint first = directory.Start == 0 ? _root : directory.Start;
            if (first - 2 >= _clusters)
            {
                _error = FatError.Damaged;
                return false;
            }

            directory.Cluster = first;
        }
        else if ((index & ((16u << _shift) - 1)) == 0)
        {
            uint next = Follow(directory.Cluster);
            if (next < 2)
            {
                return false;
            }

            directory.Cluster = next;
        }

        directory.Seen = index + 1;
        return true;
    }

    /// <summary>Reads the block of the directory's entry into the buffer: the entry's place in it; -1 on a failure.</summary>
    private int At(in FatDirectory directory)
    {
        uint index = directory.Seen - 1;
        uint block = directory.Start == 0 && _type != FatType.Fat32
            ? _root + (index >> 4)
            : Block(directory.Cluster) + ((index >> 4) & ((1u << _shift) - 1));
        return Load(block) ? (int)(index & 15) << 5 : -1;
    }

    /// <summary>
    /// Moves <paramref name="directory"/> on to its next short entry in use (a file, a directory, the label, "." or
    /// ".."), noting where the long name's entries before it start: that entry's place in the buffer; -1 at the
    /// directory's end (<see cref="Error"/> none, and the directory stays at its end) or on a failure.
    /// </summary>
    private int Following(ref FatDirectory directory)
    {
        bool run = false;
        while (Step(ref directory))
        {
            int at = At(directory);
            if (at < 0)
            {
                return -1;
            }

            byte first = _sector[at];
            if (first == 0)
            {
                // fatgen103: no entry in use after one whose name starts with 0
                directory.Seen = None;
                return -1;
            }

            if (first == 0xE5)
            {
                run = false;
            }
            else if ((_sector[at + 11] & 0x3F) == 0x0F)
            {
                // a long name's part (READ_ONLY, HIDDEN, SYSTEM and VOLUME_ID: tested before the label); 0x40 starts one
                if (!run || (first & 0x40) != 0)
                {
                    run = true;
                    directory.RunCluster = directory.Cluster;
                    directory.RunSeen = directory.Seen;
                }
            }
            else
            {
                if (!run)
                {
                    directory.RunCluster = directory.Cluster;
                    directory.RunSeen = directory.Seen;
                }

                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// Finds the path's last name: its entry's place in the buffer, <paramref name="directory"/> at it; -1 when that
    /// name is not there (<see cref="FatError.NotFound"/>), <paramref name="directory"/> its directory and
    /// <paramref name="name"/> its 11 bytes; -2 on a failure (<see cref="FatError.BadName"/>,
    /// <see cref="FatError.NotFound"/> for a directory before it, <see cref="FatError.NotADirectory"/>, ...).
    /// </summary>
    private int Locate(scoped ReadOnlySpan<char> path, out FatDirectory directory, out FatName name)
    {
        directory = default;
        int start = path.Length > 0 && (path[0] == '/' || path[0] == '\\') ? 1 : 0;
        while (true)
        {
            int end = start;
            while (end < path.Length && path[end] != '/' && path[end] != '\\')
            {
                end++;
            }

            if (!FatName.Parse(path.Slice(start, end - start), out name))
            {
                _error = FatError.BadName;
                return -2;
            }

            int at;
            while ((at = Following(ref directory)) >= 0
                && ((_sector[at + 11] & Label) != 0 || !name.Is(_sector.Slice(at, 11))))
            {
            }

            if (_error != FatError.None)
            {
                return -2;
            }

            if (at < 0)
            {
                _error = FatError.NotFound;
                return end == path.Length ? -1 : -2;
            }

            if (end == path.Length)
            {
                return at;
            }

            if ((_sector[at + 11] & Directory) == 0)
            {
                _error = FatError.NotADirectory;
                return -2;
            }

            directory = new FatDirectory { Start = Cluster(at) };
            start = end + 1;
        }
    }

    /// <summary>
    /// A free entry in <paramref name="directory"/> (the first deleted or never used one; the directory grown by a
    /// zeroed cluster when it has none), in the buffer: its place, <paramref name="directory"/> at it; -1 when there is
    /// none (<see cref="FatError.DirectoryFull"/>, <see cref="FatError.Full"/>) or on a failure.
    /// </summary>
    private int Vacant(ref FatDirectory directory)
    {
        directory = new FatDirectory { Start = directory.Start };
        while (Step(ref directory))
        {
            int at = At(directory);
            if (at < 0)
            {
                return -1;
            }

            if (_sector[at] == 0 || _sector[at] == 0xE5)
            {
                return at;
            }
        }

        if (_error != FatError.None)
        {
            return -1;
        }

        if ((directory.Start == 0 && _type != FatType.Fat32) || directory.Seen >= 65536)
        {
            _error = FatError.DirectoryFull;
            return -1;
        }

        uint cluster = Allocate(directory.Cluster);
        if (cluster == 0 || !Zero(cluster))
        {
            return -1;
        }

        directory.Cluster = cluster;
        directory.Seen++;
        return At(directory);
    }
}

/// <summary>What <see cref="Fat{TDevice}"/> computes without a device: times and 8.3 names.</summary>
public static class Fat
{
    /// <summary>
    /// A FAT time stamp, as <see cref="Fat{TDevice}.Time"/> and <see cref="FatEntry.Modified"/> have it: the date in the
    /// top 16 bits (the year - 1980 in 7 bits, the month in 4, the day in 5), the time in the low 16 (the hour in 5,
    /// the minute in 6, the second / 2 in 5), fatgen103's "Date and Time Formats". Each part is kept in its range
    /// (years 1980 to 2107, an odd second as the even one before it): 2026-11-29 12:34:56 is 0x5D7D645C.
    /// </summary>
    public static uint Stamp(int year, int month, int day, int hour, int minute, int second)
    {
        uint date = (uint)(Within(year, 1980, 2107) - 1980) << 9 | (uint)Within(month, 1, 12) << 5 | (uint)Within(day, 1, 31);
        uint time = (uint)Within(hour, 0, 23) << 11 | (uint)Within(minute, 0, 59) << 5 | (uint)Within(second, 0, 59) >> 1;
        return date << 16 | time;
    }

    /// <summary>
    /// Writes <paramref name="name"/> as the 11 bytes of a directory entry's name into <paramref name="into"/> (at least
    /// 11 bytes): "hello.txt" as "HELLO   TXT", upper case, padded with spaces. True when it is an 8.3 name: 1 to 8
    /// chars, then a dot and up to 3 more when it has an extension; each an ASCII letter (either case), a digit or one
    /// of <c>$ % ' - _ @ ~ ` ! ( ) { } ^ # &amp;</c> (fatgen103's rules, without spaces and without the bytes above 127,
    /// whose letters depend on the code page). False for "", ".", "..", "LONGNAME.TXT", "A.TEXT", "A B", "A+B", ...
    /// </summary>
    public static bool ShortName(ReadOnlySpan<char> name, Span<byte> into)
    {
        if (into.Length < 11)
        {
            return false;
        }

        into.Slice(0, 11).Fill((byte)' ');
        int dot = name.IndexOf('.');
        int stem = dot < 0 ? name.Length : dot;
        if (stem == 0 || stem > 8 || (dot >= 0 && name.Length - dot > 4))
        {
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            if (i == dot)
            {
                continue;
            }

            uint c = name[i];
            if (c - 'a' < 26)
            {
                c -= 32;
            }

            if (c <= ' ' || c >= 0x7F || Illegal.IndexOf((byte)c) >= 0)
            {
                return false;
            }

            into[i < stem ? i : i - stem + 7] = (byte)c;
        }

        return true;
    }

    // the printable ASCII an 8.3 name may not have (fatgen103 "FAT Directory Structure"): a second dot among them
    private static ReadOnlySpan<byte> Illegal => "\"*+,./:;<=>?[\\]|"u8;

    private static int Within(int value, int low, int high) => value < low ? low : value > high ? high : value;
}

/// <summary>
/// The 11 bytes of an 8.3 name, as a directory entry has them, kept as three numbers: a volume's method passes it to
/// another of its methods, which a span made in a method of a ref struct cannot be (ChipSharp keeps such a span in its
/// method), and an array in a struct needs a heap.
/// </summary>
internal readonly struct FatName
{
    // bytes 0 to 3, 4 to 7, and 8 to 10
    private readonly uint _a, _b, _c;

    private FatName(uint a, uint b, uint c)
    {
        _a = a;
        _b = b;
        _c = c;
    }

    /// <summary>".", the name of a directory's first entry (itself).</summary>
    public static FatName Dot => new(0x2020202E, 0x20202020, 0x202020);

    /// <summary>"..", the name of its second (its parent).</summary>
    public static FatName DotDot => new(0x20202E2E, 0x20202020, 0x202020);

    /// <summary><paramref name="text"/> as an 8.3 name (<see cref="Fat.ShortName"/>): true when it is one.</summary>
    public static bool Parse(ReadOnlySpan<char> text, out FatName name)
    {
        Span<byte> bytes = stackalloc byte[12];
        bytes[11] = 0;
        bool valid = Fat.ShortName(text, bytes);
        name = new FatName(BinaryPrimitives.ReadUInt32LittleEndian(bytes), BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8)));
        return valid;
    }

    /// <summary>Whether the first 11 of <paramref name="entry"/>'s bytes are this name.</summary>
    public bool Is(ReadOnlySpan<byte> entry) => BinaryPrimitives.ReadUInt32LittleEndian(entry) == _a
        && BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4)) == _b
        && (BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(8)) | (uint)entry[10] << 16) == _c;

    /// <summary>Writes the name into the first 11 bytes of <paramref name="entry"/>.</summary>
    public void CopyTo(Span<byte> entry)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(entry, _a);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), _b);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(8), (ushort)_c);
        entry[10] = (byte)(_c >> 16);
    }
}
