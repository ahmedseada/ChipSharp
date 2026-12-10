using System.Buffers.Binary;
using System.Text;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// A FAT12, FAT16 or FAT32 volume in an image, read by a parser of its own (not <see cref="ChipSharp.Components.Fat{TDevice}"/>'s
/// code), to check what the driver wrote: <see cref="Problems"/> is what fsck.fat looks for (broken, cross-linked and
/// lost chains, a file's size against its chain, FATs that differ, FSInfo's free count, "." and "..", long names whose
/// short entry is gone, 8.3 names with bytes they may not have).
/// </summary>
internal sealed class FatImageView
{
    private readonly byte[] _image;
    private readonly int _base;                 // the volume's first byte in the image
    private readonly int _reserved, _fats, _rootEntries, _fatSize, _perCluster;
    private readonly int _active;               // FAT32 with mirroring off: the FAT in use; else -1

    public FatImageView(byte[] image)
    {
        _image = image;
        // a superfloppy when block 0 has a BPB of 512-byte sectors; else the MBR's first partition with a start
        if (!(image[0] is 0xEB or 0xE9 && U16(11) == 512))
        {
            for (int at = 446; at < 510; at += 16)
            {
                uint start = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at + 8));
                if (image[at + 4] != 0 && start != 0)
                {
                    _base = (int)start * 512;
                    break;
                }
            }
        }

        _perCluster = _image[_base + 13];
        _reserved = U16(14);
        _fats = _image[_base + 16];
        _rootEntries = U16(17);
        int total = U16(19) != 0 ? U16(19) : (int)U32(32);
        _fatSize = U16(22) != 0 ? U16(22) : (int)U32(36);
        int rootSectors = (_rootEntries * 32 + 511) / 512;
        Clusters = (total - _reserved - _fats * _fatSize - rootSectors) / _perCluster;
        Fat32 = Clusters >= 65525;
        Fat12 = Clusters < 4085;
        ClusterBytes = _perCluster * 512;
        RootCluster = Fat32 ? U32(44) : 0;
        _active = Fat32 && (U16(40) & 0x80) != 0 ? U16(40) & 15 : -1;
        FsInfo = Fat32 ? U16(48) : 0;
        DataStart = _base + (_reserved + _fats * _fatSize + rootSectors) * 512;
    }

    public int Clusters { get; }

    public bool Fat32 { get; }

    /// <summary>Whether its entries are 12 bits, two in three bytes: fewer than 4085 clusters.</summary>
    public bool Fat12 { get; }

    public int ClusterBytes { get; }

    public uint RootCluster { get; }

    /// <summary>FAT32: the FSInfo sector's number in the volume; 0 for FAT16.</summary>
    public int FsInfo { get; }

    /// <summary>The image's byte where cluster 2 starts.</summary>
    public int DataStart { get; }

    /// <summary>The image's byte where FAT <paramref name="copy"/> starts.</summary>
    public int FatStart(int copy) => _base + (_reserved + copy * _fatSize) * 512;

    /// <summary>FSInfo's Free_Count and Nxt_Free.</summary>
    public (uint Free, uint Next) Info =>
        (U32(FsInfo * 512 + 488), U32(FsInfo * 512 + 492));

    /// <summary>
    /// The raw FAT entry of <paramref name="cluster"/> in FAT <paramref name="copy"/> (FAT32's 32 bits, unmasked; FAT12's
    /// 12: the low 12 bits of the two bytes at cluster * 1.5 for an even cluster, the high 12 for an odd one).
    /// </summary>
    public uint RawEntry(int copy, uint cluster)
    {
        if (Fat12)
        {
            int pair = BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(FatStart(copy) + (int)(cluster + cluster / 2)));
            return (uint)((cluster & 1) != 0 ? pair >> 4 : pair & 0xFFF);
        }

        return Fat32
            ? BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan(FatStart(copy) + (int)cluster * 4))
            : BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(FatStart(copy) + (int)cluster * 2));
    }

    /// <summary>
    /// The entry of <paramref name="cluster"/> in the FAT in use, masked, FAT16's and FAT12's widened (0xFFF8 and 0xFF8 and
    /// up as 0x0FFFFFF8 and up).
    /// </summary>
    public uint Link(uint cluster)
    {
        uint value = RawEntry(Math.Max(_active, 0), cluster);
        return Fat32 ? value & 0x0FFFFFFF : Fat12 ? (value >= 0xFF7 ? value | 0x0FFFF000 : value)
            : value >= 0xFFF7 ? value | 0x0FFF0000 : value;
    }

    /// <summary>The clusters whose FAT entry is 0.</summary>
    public int FreeClusters()
    {
        int free = 0;
        for (uint cluster = 2; cluster < Clusters + 2; cluster++)
        {
            if (Link(cluster) == 0)
            {
                free++;
            }
        }

        return free;
    }

    /// <summary>The chain from <paramref name="first"/>, to its end or to where it breaks.</summary>
    public List<uint> Chain(uint first)
    {
        var chain = new List<uint>();
        for (uint cluster = first; cluster >= 2 && cluster < Clusters + 2 && chain.Count <= Clusters; cluster = Link(cluster))
        {
            chain.Add(cluster);
        }

        return chain;
    }

    /// <summary>The image's byte where <paramref name="cluster"/> starts.</summary>
    public int ClusterStart(uint cluster) => DataStart + (int)(cluster - 2) * ClusterBytes;

    /// <summary>The entries of the directory at <paramref name="cluster"/> (0: the root), up to the first that is never used.</summary>
    public List<Entry> Directory(uint cluster)
    {
        var entries = new List<Entry>();
        IEnumerable<int> offsets;
        if (cluster == 0 && !Fat32)
        {
            int root = FatStart(_fats);
            offsets = Enumerable.Range(0, _rootEntries).Select(i => root + i * 32);
        }
        else
        {
            offsets = Chain(cluster == 0 ? RootCluster : cluster)
                .SelectMany(c => Enumerable.Range(0, ClusterBytes / 32).Select(i => ClusterStart(c) + i * 32));
        }

        foreach (int offset in offsets)
        {
            if (_image[offset] == 0)
            {
                break;
            }

            entries.Add(new Entry(_image.AsSpan(offset, 32).ToArray(), offset, Fat32));
        }

        return entries;
    }

    /// <summary>The entry at <paramref name="path"/> (8.3 names, '/' between them), or null.</summary>
    public Entry? Find(string path)
    {
        uint cluster = 0;
        Entry? found = null;
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            found = Directory(cluster).FirstOrDefault(e => e.InUse && !e.IsLongName && !e.IsLabel
                && string.Equals(e.Name, part, StringComparison.OrdinalIgnoreCase));
            if (found is null)
            {
                return null;
            }

            cluster = found.Cluster;
        }

        return found;
    }

    /// <summary>The bytes of the file at <paramref name="path"/>, through its chain.</summary>
    public byte[] Read(string path)
    {
        var entry = Find(path) ?? throw new InvalidOperationException($"{path} is not in the image.");
        var bytes = new byte[entry.Size];
        int at = 0;
        foreach (uint cluster in Chain(entry.Cluster))
        {
            int length = Math.Min(ClusterBytes, bytes.Length - at);
            if (length <= 0)
            {
                break;
            }

            _image.AsSpan(ClusterStart(cluster), length).CopyTo(bytes.AsSpan(at));
            at += length;
        }

        return bytes;
    }

    /// <summary>What is wrong with the volume, as fsck.fat would say it; empty when nothing is.</summary>
    public List<string> Problems()
    {
        var problems = new List<string>();
        int entries = Clusters + 2;

        // every copy of the FAT the same (but with mirroring off)
        if (_active < 0)
        {
            for (int copy = 1; copy < _fats; copy++)
            {
                int bytes = Fat12 ? (entries * 3 + 1) / 2 : entries * (Fat32 ? 4 : 2);
                if (!_image.AsSpan(FatStart(0), bytes).SequenceEqual(_image.AsSpan(FatStart(copy), bytes)))
                {
                    problems.Add($"FAT {copy + 1} differs from FAT 1");
                }
            }
        }

        var owner = new Dictionary<uint, string>();
        bool Claim(uint first, string path, out int count)
        {
            count = 0;
            for (uint cluster = first; ; count++)
            {
                if (cluster < 2 || cluster >= entries)
                {
                    problems.Add($"{path}: cluster {cluster} of its chain is outside the volume");
                    return false;
                }

                if (!owner.TryAdd(cluster, path))
                {
                    problems.Add($"{path}: cluster {cluster} is {owner[cluster]}'s too");
                    return false;
                }

                uint next = Link(cluster);
                if (next >= 0x0FFFFFF8)
                {
                    count++;
                    return true;
                }

                if (next == 0 || next == 0x0FFFFFF7)
                {
                    problems.Add($"{path}: cluster {cluster} of its chain is marked {(next == 0 ? "free" : "bad")}");
                    return false;
                }

                cluster = next;
            }
        }

        if (Fat32)
        {
            Claim(RootCluster, "/", out _);
        }

        var pending = new Queue<(uint Cluster, uint Parent, string Path)>();
        pending.Enqueue((0, 0, ""));
        while (pending.Count > 0)
        {
            var (directory, parent, path) = pending.Dequeue();
            var list = Directory(directory);
            var names = new HashSet<string>();
            int expected = 0;                   // the long name's parts still to come; their checksum
            byte checksum = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                if (!entry.InUse)
                {
                    if (expected != 0)
                    {
                        problems.Add($"{path}/: a long name without its short entry before entry {i}");
                    }

                    expected = 0;
                    continue;
                }

                if (entry.IsLongName)
                {
                    int order = entry.Raw[0] & 0x3F;
                    if ((entry.Raw[0] & 0x40) != 0)
                    {
                        if (expected != 0)
                        {
                            problems.Add($"{path}/: a long name without its short entry before entry {i}");
                        }

                        expected = order;
                        checksum = entry.Raw[13];
                    }
                    else if (order != expected || entry.Raw[13] != checksum)
                    {
                        problems.Add($"{path}/: entry {i} is a long name's part out of its sequence");
                        expected = 0;
                        continue;
                    }

                    expected--;
                    if (expected == 0)
                    {
                        expected = -1;          // all parts there: the short entry comes next
                    }

                    continue;
                }

                if (expected != 0 && (expected > 0 || Checksum(entry.Raw) != checksum))
                {
                    problems.Add($"{path}/{entry.Name}: the long name before it is not its own");
                }

                expected = 0;
                if (entry.IsLabel)
                {
                    if (directory != 0)
                    {
                        problems.Add($"{path}/: a volume label outside the root");
                    }

                    continue;
                }

                if (entry.Raw[0] == '.')
                {
                    // "." and ".." of a directory: its own first cluster, and its parent's (0 for the root)
                    uint want = entry.Name == "." ? directory : parent;
                    if (directory == 0 || i > 1 || entry.Cluster != want || !entry.IsDirectory)
                    {
                        problems.Add($"{path}/{entry.Name}: cluster {entry.Cluster}, not {want}");
                    }

                    continue;
                }

                string full = $"{path}/{entry.Name}";
                for (int b = 0; b < 11; b++)
                {
                    byte value = entry.Raw[b];
                    if ((value < 0x20 && !(b == 0 && value == 0x05)) || value is >= (byte)'a' and <= (byte)'z'
                        || "\"*+,./:;<=>?[\\]|".Contains((char)value, StringComparison.Ordinal))
                    {
                        problems.Add($"{full}: byte {b} of its name is 0x{value:X2}");
                    }
                }

                if (!names.Add(entry.Name))
                {
                    problems.Add($"{full}: two entries of that name");
                }

                if (entry.IsDirectory)
                {
                    if (entry.Size != 0)
                    {
                        problems.Add($"{full}: a directory of size {entry.Size}");
                    }

                    if (Claim(entry.Cluster, full, out _))
                    {
                        var inside = Directory(entry.Cluster);
                        if (inside.Count < 2 || inside[0].Name != "." || inside[1].Name != "..")
                        {
                            problems.Add($"{full}: no \".\" and \"..\" first");
                        }

                        pending.Enqueue((entry.Cluster, directory, full));
                    }
                }
                else if (entry.Cluster == 0)
                {
                    if (entry.Size != 0)
                    {
                        problems.Add($"{full}: {entry.Size} bytes and no cluster");
                    }
                }
                else if (Claim(entry.Cluster, full, out int count))
                {
                    long needed = ((long)entry.Size + ClusterBytes - 1) / ClusterBytes;
                    if (count != needed)
                    {
                        problems.Add($"{full}: {entry.Size} bytes in a chain of {count} clusters ({needed} needed)");
                    }
                }
            }

            if (expected != 0)
            {
                problems.Add($"{path}/: a long name without its short entry at the end");
            }
        }

        // every cluster in use is some chain's
        int lost = 0, free = 0;
        for (uint cluster = 2; cluster < entries; cluster++)
        {
            uint value = Link(cluster);
            if (value == 0)
            {
                free++;
            }
            else if (value != 0x0FFFFFF7 && !owner.ContainsKey(cluster))
            {
                lost++;
            }
        }

        if (lost > 0)
        {
            problems.Add($"{lost} lost clusters (in use, in no chain)");
        }

        if (Fat32)
        {
            int info = _base + FsInfo * 512;
            if (U32At(info) != 0x41615252 || U32At(info + 484) != 0x61417272 || U32At(info + 508) != 0xAA550000)
            {
                problems.Add("FSInfo's signatures are wrong");
            }

            var (freeCount, next) = Info;
            if (freeCount != 0xFFFFFFFF && freeCount != free)
            {
                problems.Add($"FSInfo's free count {freeCount}, counted {free}");
            }

            if (next != 0xFFFFFFFF && (next < 2 || next >= entries))
            {
                problems.Add($"FSInfo's next free {next} is outside the volume");
            }
        }

        return problems;
    }

    /// <summary>The checksum of an 8.3 name that its long name's entries carry (fatgen103).</summary>
    public static byte Checksum(ReadOnlySpan<byte> name)
    {
        byte sum = 0;
        for (int i = 0; i < 11; i++)
        {
            sum = (byte)(((sum & 1) << 7) + (sum >> 1) + name[i]);
        }

        return sum;
    }

    private int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(_base + at));

    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan(_base + at));

    private uint U32At(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan(offset));

    /// <summary>A directory entry: its 32 bytes and where they are in the image.</summary>
    internal sealed record Entry(byte[] Raw, int Offset, bool Fat32)
    {
        public bool InUse => Raw[0] != 0xE5;

        public bool IsLongName => (Raw[11] & 0x3F) == 0x0F;

        public bool IsLabel => !IsLongName && (Raw[11] & 0x08) != 0;

        public bool IsDirectory => (Raw[11] & 0x10) != 0;

        public byte Attributes => Raw[11];

        public uint Cluster => BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(26))
            | (Fat32 ? (uint)BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(20)) << 16 : 0);

        public uint Size => BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(28));

        /// <summary>The 8.3 name with a dot, as stored (upper case).</summary>
        public string Name
        {
            get
            {
                string stem = Encoding.Latin1.GetString(Raw, 0, 8).TrimEnd();
                string extension = Encoding.Latin1.GetString(Raw, 8, 3).TrimEnd();
                return extension.Length == 0 ? stem : stem + "." + extension;
            }
        }
    }
}
