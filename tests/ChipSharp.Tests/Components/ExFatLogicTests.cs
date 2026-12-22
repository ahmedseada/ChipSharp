using System.Buffers.Binary;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' ExFat on .NET (R1), over volumes this test writes by Microsoft's exFAT specification 1.00 (the
/// boot region and its checksum, its backup, the FAT, the allocation bitmap, the up-case table, the directory entry sets
/// and their checksums): a file in one run (NoFatChain) and one chained in the FAT, read across their clusters; a path
/// into a directory, compared without case; a file's size past what was written read as zeros; the listing; the backup
/// boot region taken when the main one is damaged, and Damaged when both are; a damaged entry set looked past; a chain
/// that comes back on itself found; another file system and none told apart; and every write refused, read-only.
/// </summary>
public sealed class ExFatLogicTests
{
    private const int Sectors = 2048;          // 1 MB, the smallest volume (3.1.5)
    private const int FatOffset = 24;
    private const int FatLength = 16;
    private const int HeapOffset = 40;
    private const int ClusterCount = Sectors - HeapOffset;   // clusters of 512 bytes (SectorsPerClusterShift 0)
    private const uint RootCluster = 4;

    private static readonly byte[] Hello = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("Hello from exFAT. ", 40)));
    private static readonly byte[] Chained = [.. Enumerable.Range(0, 1300).Select(i => (byte)(i * 7))];

    [Fact]
    public void A_volume_mounts_and_a_file_in_one_run_reads_whole_across_its_clusters()
    {
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(Volume()), sector);

        Assert.True(disk.Mount(), disk.Error.ToString());
        Assert.Equal((512u, (uint)ClusterCount), (disk.ClusterBytes, disk.Clusters));
        Assert.True(disk.Open("Hello.txt", out var file), disk.Error.ToString());
        Assert.Equal((ulong)Hello.Length, file.Size);
        var read = new byte[Hello.Length + 10];
        Assert.Equal(Hello.Length, disk.Read(ref file, read));
        Assert.Equal(Hello, read[..Hello.Length]);
        Assert.Equal(0, disk.Read(ref file, read));            // at its end
        Assert.True(disk.Close(ref file));
    }

    [Fact]
    public void A_file_chained_in_the_FAT_reads_in_its_chains_order_and_seeks()
    {
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(Volume()), sector);
        Assert.True(disk.Mount());

        Assert.True(disk.Open("CHAIN.BIN", out var file), disk.Error.ToString());   // without case
        var read = new byte[Chained.Length];
        Assert.Equal(Chained.Length, disk.Read(ref file, read));
        Assert.Equal(Chained, read);
        Assert.True(disk.Seek(ref file, 1000));
        Assert.Equal(1000ul, file.Position);
        Assert.Equal(300, disk.Read(ref file, read));
        Assert.Equal(Chained[1000..], read[..300]);
    }

    [Fact]
    public void A_path_into_a_directory_finds_a_long_name_and_its_unwritten_end_reads_as_zeros()
    {
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(Volume()), sector);
        Assert.True(disk.Mount());

        Assert.True(disk.Open("data\\Settings 2026.TXT", out var file), disk.Error.ToString());
        Assert.Equal((20ul, 10ul), (file.Size, file.ValidSize));
        var read = new byte[20];
        Assert.Equal(20, disk.Read(ref file, read));
        Assert.Equal("volume=7\r\n", Encoding.ASCII.GetString(read, 0, 10));
        Assert.All(read[10..], value => Assert.Equal(0, value));
        Assert.False(disk.Open("Data/Missing.txt", out _));
        Assert.Equal(FatError.NotFound, disk.Error);
        Assert.False(disk.Open("Data", out _));
        Assert.Equal(FatError.NotAFile, disk.Error);
    }

    [Fact]
    public void The_root_lists_its_files_and_directory_by_name()
    {
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(Volume()), sector);
        Assert.True(disk.Mount());
        Span<char> name = stackalloc char[255];
        var names = new List<string>();

        Assert.True(disk.OpenDirectory("/", out var root), disk.Error.ToString());
        while (disk.Next(ref root, out var entry))
        {
            names.Add((entry.IsDirectory ? "dir " : "") + name[..disk.Name(entry, name)].ToString());
        }

        Assert.Equal(["Hello.txt", "Chain.bin", "dir Data"], names);
    }

    [Fact]
    public void A_damaged_main_boot_region_mounts_from_the_backup_and_both_damaged_is_Damaged()
    {
        var image = Volume();
        image[100] ^= 1;                                       // the serial number: the main region's checksum is wrong
        Span<byte> sector = stackalloc byte[512];
        var backup = new ExFat<FatImageDevice>(new FatImageDevice(image), sector);
        Assert.True(backup.Mount(), backup.Error.ToString());
        Assert.True(backup.Open("Hello.txt", out _));

        image[12 * 512 + 100] ^= 1;                            // and the backup's
        var damaged = new ExFat<FatImageDevice>(new FatImageDevice(image), sector);
        Assert.False(damaged.Mount());
        Assert.Equal(FatError.Damaged, damaged.Error);
    }

    [Fact]
    public void An_entry_set_with_a_wrong_checksum_is_looked_past_and_a_chain_back_on_itself_is_Damaged()
    {
        var image = Volume();
        var rootEntries = (HeapOffset + (int)RootCluster - 2) * 512;
        image[rootEntries + 3 * 32 + 8] ^= 1;                  // Hello.txt's file entry (after label, bitmap, up-case)
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(image), sector);
        Assert.True(disk.Mount());
        Assert.False(disk.Open("Hello.txt", out _));
        Assert.True(disk.Open("Chain.bin", out _), $"Chain.bin: {disk.Error}");   // the others are there still

        // a file of 8 clusters whose chain goes 7 -> 9 -> 7 -> ...: Brent's mark meets the loop within a few times its length
        var loop = Volume(chainSize: 8 * 512);
        BinaryPrimitives.WriteUInt32LittleEndian(loop.AsSpan(FatOffset * 512 + 9 * 4), 7);
        var looped = new ExFat<FatImageDevice>(new FatImageDevice(loop), sector);
        Assert.True(looped.Mount());
        Assert.True(looped.Open("Chain.bin", out var file), $"looped: {looped.Error}");
        var read = looped.Read(ref file, new byte[8 * 512]);
        Assert.True(read < 8 * 512, $"read {read}, {looped.Error}");
        Assert.Equal(FatError.Damaged, looped.Error);
    }

    [Fact]
    public void Another_file_system_is_Unsupported_and_a_blank_card_has_none()
    {
        var fat = Volume();
        Encoding.ASCII.GetBytes("MSDOS5.0").CopyTo(fat, 3);   // a FAT boot sector's OEM name where exFAT's is
        Span<byte> sector = stackalloc byte[512];
        var other = new ExFat<FatImageDevice>(new FatImageDevice(fat), sector);
        Assert.False(other.Mount());
        Assert.Equal(FatError.Unsupported, other.Error);

        var blank = new ExFat<FatImageDevice>(new FatImageDevice(new byte[Sectors * 512]), sector);
        Assert.False(blank.Mount());
        Assert.Equal(FatError.NoFileSystem, blank.Error);
    }

    [Fact]
    public void Every_write_is_refused_and_the_device_is_never_written()
    {
        var image = Volume();
        var copy = (byte[])image.Clone();
        Span<byte> sector = stackalloc byte[512];
        var disk = new ExFat<FatImageDevice>(new FatImageDevice(image), sector);
        Assert.True(disk.Mount());

        Assert.False(disk.Create("New.txt", out _));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.Append("Hello.txt", out var file));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.Equal(0, disk.Write(ref file, [1, 2, 3]));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.Delete("Hello.txt"));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.CreateDirectory("Logs"));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.Equal(copy, image);
    }

    /// <summary>
    /// A 1 MB exFAT volume: the boot region and its backup, one FAT, the bitmap (cluster 2), the up-case table (3), the root
    /// directory (4) with the label, Hello.txt in one run (5-6), Chain.bin chained 7, 9, 8 and the directory Data (10), which
    /// has "Settings 2026.txt" (11), 20 bytes of which 10 were written.
    /// </summary>
    private static byte[] Volume(int chainSize = 1300)
    {
        var image = new byte[Sectors * 512];
        var boot = image.AsSpan(0, 512);
        boot[0] = 0xEB;
        boot[1] = 0x76;
        boot[2] = 0x90;
        Encoding.ASCII.GetBytes("EXFAT   ").CopyTo(boot[3..]);
        BinaryPrimitives.WriteUInt64LittleEndian(boot[72..], Sectors);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[80..], FatOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[84..], FatLength);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[88..], HeapOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[92..], ClusterCount);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[96..], RootCluster);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[100..], 0x12345678);
        BinaryPrimitives.WriteUInt16LittleEndian(boot[104..], 0x0100);     // revision 1.00
        boot[108] = 9;                                         // 512-byte sectors
        boot[109] = 0;                                         // one sector a cluster
        boot[110] = 1;                                         // one FAT
        boot[111] = 0x80;
        boot[510] = 0x55;
        boot[511] = 0xAA;
        for (var i = 1; i <= 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(i * 512 + 508), 0xAA550000);   // extended boot sectors
        }

        uint sum = 0;
        for (var i = 0; i < 11 * 512; i++)
        {
            if (i is not (106 or 107 or 112))
            {
                sum = (sum << 31 | sum >> 1) + image[i];
            }
        }

        for (var i = 0; i < 512; i += 4)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(11 * 512 + i), sum);
        }

        image.AsSpan(0, 12 * 512).CopyTo(image.AsSpan(12 * 512));   // the backup boot region

        // the FAT: the media and the two reserved entries, the system's clusters each their own chain's end, Chain.bin's 7,
        // 9, 8 (the runs of Hello.txt and Data mean nothing in it: NoFatChain)
        var fat = image.AsSpan(FatOffset * 512, FatLength * 512);
        static void Link(Span<byte> fat, uint cluster, uint next) =>
            BinaryPrimitives.WriteUInt32LittleEndian(fat[(int)(cluster * 4)..], next);
        Link(fat, 0, 0xFFFFFFF8);
        Link(fat, 1, 0xFFFFFFFF);
        foreach (var cluster in new uint[] { 2, 3, 4, 10, 11 })
        {
            Link(fat, cluster, 0xFFFFFFFF);
        }

        Link(fat, 7, 9);
        Link(fat, 9, 8);
        Link(fat, 8, 0xFFFFFFFF);

        // the bitmap: clusters 2 to 11 in use
        var bitmap = Cluster(image, 2);
        bitmap[0] = 0xFF;
        bitmap[1] = 0x03;

        // the up-case table: a to z as A to Z, every other code unit to 127 itself
        var table = Cluster(image, 3);
        for (var c = 0; c < 128; c++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(table[(c * 2)..], (ushort)(c is >= 'a' and <= 'z' ? c - 32 : c));
        }

        uint tableSum = 0;
        for (var i = 0; i < 256; i++)
        {
            tableSum = (tableSum << 31 | tableSum >> 1) + table[i];
        }

        // the root directory
        var root = Cluster(image, RootCluster);
        root[0] = 0x83;                                        // the volume label (7.3)
        root[1] = 9;
        for (var i = 0; i < 9; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(root[(2 + i * 2)..], "CHIPSHARP"[i]);
        }

        root[32] = 0x81;                                       // the allocation bitmap (7.1)
        BinaryPrimitives.WriteUInt32LittleEndian(root[(32 + 20)..], 2);
        BinaryPrimitives.WriteUInt64LittleEndian(root[(32 + 24)..], (ClusterCount + 7) / 8);
        root[64] = 0x82;                                       // the up-case table (7.2)
        BinaryPrimitives.WriteUInt32LittleEndian(root[(64 + 4)..], tableSum);
        BinaryPrimitives.WriteUInt32LittleEndian(root[(64 + 20)..], 3);
        BinaryPrimitives.WriteUInt64LittleEndian(root[(64 + 24)..], 256);
        var at = 96;
        at = FileSet(root, at, "Hello.txt", 0x20, 5, (ulong)Hello.Length, (ulong)Hello.Length, contiguous: true);
        at = FileSet(root, at, "Chain.bin", 0x20, 7, (ulong)chainSize, (ulong)chainSize, contiguous: false);
        FileSet(root, at, "Data", 0x10, 10, 512, 512, contiguous: true);

        Hello.AsSpan(0, 512).CopyTo(Cluster(image, 5));
        Hello.AsSpan(512).CopyTo(Cluster(image, 6));
        Chained.AsSpan(0, 512).CopyTo(Cluster(image, 7));
        Chained.AsSpan(512, 512).CopyTo(Cluster(image, 9));
        Chained.AsSpan(1024).CopyTo(Cluster(image, 8));

        FileSet(Cluster(image, 10), 0, "Settings 2026.txt", 0x20, 11, 20, 10, contiguous: true);
        Encoding.ASCII.GetBytes("volume=7\r\n").CopyTo(Cluster(image, 11));
        return image;
    }

    private static Span<byte> Cluster(byte[] image, uint cluster) => image.AsSpan((HeapOffset + (int)cluster - 2) * 512, 512);

    /// <summary>
    /// A file's or directory's entries at <paramref name="at"/> (7.4, 7.6, 7.7): the file entry, its stream extension and
    /// its name in entries of 15 chars, with the set's checksum (6.3.3). The entry after them.
    /// </summary>
    private static int FileSet(Span<byte> directory, int at, string name, ushort attributes, uint first, ulong size,
        ulong valid, bool contiguous)
    {
        var names = (name.Length + 14) / 15;
        var set = directory.Slice(at, 32 * (2 + names));
        set.Clear();
        set[0] = 0x85;
        set[1] = (byte)(1 + names);
        BinaryPrimitives.WriteUInt16LittleEndian(set[4..], attributes);
        set[32] = 0xC0;
        set[33] = (byte)(1 | (contiguous ? 2 : 0));            // AllocationPossible, NoFatChain
        set[35] = (byte)name.Length;
        BinaryPrimitives.WriteUInt64LittleEndian(set[(32 + 8)..], valid);
        BinaryPrimitives.WriteUInt32LittleEndian(set[(32 + 20)..], first);
        BinaryPrimitives.WriteUInt64LittleEndian(set[(32 + 24)..], size);
        ushort hash = 0;
        foreach (var c in name.ToUpperInvariant())
        {
            hash = (ushort)(((hash & 1) << 15 | hash >> 1) + (c & 0xFF));
            hash = (ushort)(((hash & 1) << 15 | hash >> 1) + (c >> 8));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(set[(32 + 4)..], hash);
        for (var i = 0; i < name.Length; i++)
        {
            var entry = 64 + i / 15 * 32;
            set[entry] = 0xC1;
            BinaryPrimitives.WriteUInt16LittleEndian(set[(entry + 2 + i % 15 * 2)..], name[i]);
        }

        for (var n = 0; n < names; n++)
        {
            set[64 + n * 32] = 0xC1;
        }

        uint sum = 0;
        for (var i = 0; i < set.Length; i++)
        {
            if (i is not (2 or 3))
            {
                sum = (((sum & 1) << 15 | sum >> 1) + set[i]) & 0xFFFF;
            }
        }

        BinaryPrimitives.WriteUInt16LittleEndian(set[2..], (ushort)sum);
        return at + set.Length;
    }
}
