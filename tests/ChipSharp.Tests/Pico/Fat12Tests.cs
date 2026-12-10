using System.Buffers.Binary;
using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' Fat on FAT12 volumes and its Format, on .NET over memory of the test's own: the shape Format
/// gives each size of device (FAT12 up to 2 MB, FAT16 above, the 4085/4087 clusters between them avoided), its boot
/// sector and FAT as fatgen103 has them; files across many clusters, two files' chains interleaved so that every byte
/// two 12-bit entries share is written for both (an even cluster's entry and an odd one's, the ones across a block of
/// the FAT), one deleted and the other whole; a full volume, a full root, a subdirectory that grows; every volume it
/// wrote whole by <see cref="FatImageView"/>'s own reading. <see cref="Fat12ToolTests"/> has the tools read them.
/// </summary>
public sealed class Fat12Tests
{
    /// <summary>
    /// The shape Format gives a device of each size, as Fat's documentation lists it: the kind, the clusters, a cluster's
    /// bytes, the root directory's entries and the FAT's blocks.
    /// </summary>
    public static TheoryData<int, FatType, uint, uint, int, int> Shapes => new()
    {
        { 4, FatType.Fat12, 1, 512, 16, 1 },                // 2 KB: an MB85RS16, a 24C16
        { 8, FatType.Fat12, 5, 512, 16, 1 },                // 4 KB: an AT24C32
        { 16, FatType.Fat12, 13, 512, 16, 1 },              // 8 KB: an MB85RS64
        { 32, FatType.Fat12, 29, 512, 16, 1 },
        { 64, FatType.Fat12, 61, 512, 16, 1 },              // 32 KB: a 25LC256, an MB85RS256, an MB85RC256V
        { 128, FatType.Fat12, 125, 512, 16, 1 },            // 64 KB
        { 256, FatType.Fat12, 252, 512, 32, 1 },            // 128 KB: a 25LC1024, an MB85RS1MT
        { 512, FatType.Fat12, 505, 512, 64, 2 },            // 256 KB: an MB85RS2MT
        { 1024, FatType.Fat12, 1012, 512, 128, 3 },         // 512 KB: an MB85RS4MT, a 25LC512's twice
        { 2048, FatType.Fat12, 2025, 512, 256, 6 },         // 1 MB: a CY15B108QN
        { 4096, FatType.Fat12, 4051, 512, 512, 12 },        // 2 MB: a CY15B116QN, a W25Q16
        { 4129, FatType.Fat12, 4084, 512, 512, 12 },        // the most FAT12 clusters of a block: 1 + 12 + 32 + 4084 blocks
        { 4131, FatType.Fat12, 2046, 1024, 512, 6 },        // 4086 clusters of a block, too many: two blocks a cluster
        { 8192, FatType.Fat16, 8127, 512, 512, 32 },        // 4 MB: a W25Q32
        { 65536, FatType.Fat16, 65248, 512, 512, 255 },     // 32 MB
        { 131072, FatType.Fat16, 65391, 1024, 512, 256 },   // 64 MB: two blocks a cluster
        { 4_000_000, FatType.Fat16, 62495, 32768, 512, 245 }, // 2 GB or so: the largest cluster, 64 blocks
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Format_gives_each_size_the_smallest_shape_that_fits_and_the_volume_mounts_empty(int blocks, FatType type,
        uint clusters, uint clusterBytes, int rootEntries, int fatBlocks)
    {
        var device = new SparseDevice((uint)blocks);
        var disk = new Fat<SparseDevice>(device, new byte[512]);

        Assert.True(disk.Format(), disk.Error.ToString());

        Assert.Equal((type, clusters, clusterBytes), (disk.Type, disk.Clusters, disk.ClusterBytes));
        Assert.Equal(clusters, disk.FreeClusters());
        var boot = device.Block(0);
        Assert.Equal((rootEntries, fatBlocks), (BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(17)),
            (int)BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(22))));
        Assert.True(disk.OpenDirectory("/", out var root));
        Assert.False(disk.Next(ref root, out _));
        Assert.Equal(FatError.None, disk.Error);

        // the numbers keep away from the boundaries: FAT12 up to 4084 clusters, FAT16 from 4087 (fatgen103, mkfs.fat)
        Assert.True(type == FatType.Fat12 ? clusters is >= 1 and <= 4084 : clusters is >= 4087 and <= 65524);

        // and a new mount of it finds the same
        var again = new Fat<SparseDevice>(device, new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal((type, clusters, clusterBytes), (again.Type, again.Clusters, again.ClusterBytes));
    }

    [Fact]
    public void Between_FAT12_and_FAT16_every_size_gets_a_count_no_driver_takes_for_the_other_kind()
    {
        for (uint blocks = 4100; blocks < 4200; blocks++)
        {
            var disk = new Fat<SparseDevice>(new SparseDevice(blocks), new byte[512]);
            Assert.True(disk.Format(), $"{blocks}: {disk.Error}");
            Assert.True(disk.Type == FatType.Fat12 ? disk.Clusters <= 4084 : disk.Clusters >= 4087, $"{blocks}: {disk.Clusters}");
        }
    }

    [Fact]
    public void Format_writes_the_boot_sector_last_and_its_FAT_and_root_as_fatgen103_has_them()
    {
        var device = new FatImageDevice(Filled(64 * 1024, 0xA5));
        var disk = new Fat<FatImageDevice>(device, new byte[512]) { Time = Fat.Stamp(2026, 12, 10, 12, 0, 0) };

        Assert.True(disk.Format());

        // the FAT (block 1) and the root (block 2), then the boot sector; the data left as it was
        Assert.Equal([1u, 2u, 0u], device.Counts.Written);
        var image = device.Image;
        Assert.Equal([0xEB, 0x3C, 0x90], image[..3]);
        Assert.Equal("CHIPSHRP", Encoding.ASCII.GetString(image, 3, 8));
        Assert.Equal(512, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(11)));
        Assert.Equal(1, image[13]);                                           // a block a cluster
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(14)));    // reserved: the boot sector
        Assert.Equal(1, image[16]);                                           // one FAT
        Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(17)));
        Assert.Equal(128, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(19)));
        Assert.Equal(0xF8, image[21]);
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(22)));
        Assert.Equal(0x29, image[38]);
        Assert.Equal(Fat.Stamp(2026, 12, 10, 12, 0, 0), BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(39)));
        Assert.Equal("NO NAME    FAT12   ", Encoding.ASCII.GetString(image, 43, 19));
        Assert.Equal([0x55, 0xAA], image[510..512]);
        Assert.Equal([0xF8, 0xFF, 0xFF], image[512..515]);                    // entries 0 and 1: the media byte, an end
        Assert.All(image[515..1536], b => Assert.Equal(0, b));                // the rest of the FAT, the root: nothing
        Assert.All(image[1536..], b => Assert.Equal(0xA5, b));
        Assert.Empty(FatImageTests.Whole(device).Problems());

        // FAT16's: its kind's text, two bytes an entry
        var big = new SparseDevice(8192);
        Assert.True(new Fat<SparseDevice>(big, new byte[512]).Format());
        Assert.Equal("FAT16   ", Encoding.ASCII.GetString(big.Block(0), 54, 8));
        Assert.Equal([0xF8, 0xFF, 0xFF, 0xFF, 0x00], big.Block(1)[..5]);
    }

    [Fact]
    public void Format_wipes_what_was_there_a_partition_table_and_a_FAT16_volume_and_forgets_the_buffer()
    {
        var device = FatImageDevice.Of("fat16-mbr.img");                     // 16 MB, an MBR, a partition from block 2048
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        Assert.True(disk.Create("GONE.TXT", out var file));
        Assert.Equal(3, disk.Write(ref file, "abc"u8));                       // in the buffer, never flushed

        Assert.True(disk.Format());

        Assert.Equal(FatType.Fat16, disk.Type);
        Assert.False(disk.Find("HELLO.TXT", out _));
        Assert.False(disk.Find("GONE.TXT", out _));
        var view = FatImageTests.Whole(device);
        Assert.Equal(32607, view.Clusters);                                   // the whole device, no partition
        Assert.Equal(view.Clusters, view.FreeClusters());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(3u)]
    [InlineData(4_194_304u + 32768u)]
    public void Format_refuses_a_device_too_small_or_too_large_and_writes_nothing(uint blocks)
    {
        var device = new SparseDevice(blocks);
        var disk = new Fat<SparseDevice>(device, new byte[512]);

        Assert.False(disk.Format());

        Assert.Equal((FatError.Unsupported, FatType.None), (disk.Error, disk.Type));
        Assert.Equal(0, device.Writes);
        Assert.False(disk.Open("A.TXT", out _));
        Assert.Equal(FatError.NotMounted, disk.Error);
    }

    [Fact]
    public void A_device_that_fails_a_write_makes_Format_say_Device()
    {
        var device = new FatImageDevice(new byte[64 * 1024]);
        device.Counts.FailWrite = 2;
        var disk = new Fat<FatImageDevice>(device, new byte[512]);

        Assert.False(disk.Format());
        Assert.Equal((FatError.Device, FatType.None), (disk.Error, disk.Type));

        // a volume made with default has no buffer: nothing to format with
        var none = default(Fat<FatImageDevice>);
        Assert.False(none.Format());
        Assert.Equal(FatError.Device, none.Error);
    }

    [Fact]
    public void Files_across_hundreds_of_clusters_and_the_FATs_block_boundaries_read_back_after_a_remount()
    {
        // 512 KB: 1012 clusters, the FAT 3 blocks; entry 341 has a byte in each of the first two, 682 in the last two
        var device = new FatImageDevice(new byte[512 * 1024]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Format());
        var big = FatImageTests.Pattern(700 * 512 + 100, 5);
        var small = FatImageTests.Pattern(3000, 9);

        Assert.True(disk.Create("BIG.BIN", out var file));
        for (int at = 0; at < big.Length; at += 1000)
        {
            int piece = Math.Min(1000, big.Length - at);
            Assert.Equal(piece, disk.Write(ref file, big.AsSpan(at, piece)));
        }

        Assert.True(disk.Close(ref file));
        Assert.True(disk.CreateDirectory("LOGS"));
        Assert.True(disk.Create("LOGS/SMALL.BIN", out var other));
        Assert.Equal(small.Length, disk.Write(ref other, small));
        Assert.True(disk.Close(ref other));

        var view = FatImageTests.Whole(device);
        Assert.True(view.Fat12);
        var chain = view.Chain(view.Find("BIG.BIN")!.Cluster);
        Assert.Equal(Enumerable.Range(2, 701).Select(c => (uint)c), chain);
        Assert.Equal(342u, view.RawEntry(0, 341));                            // its two bytes: the FAT's 511th and 512th
        Assert.Equal(683u, view.RawEntry(0, 682));                            // its 1023rd and 1024th: blocks 2 and 3
        Assert.Equal(0xFFFu, view.RawEntry(0, 702));
        Assert.Equal(big, view.Read("BIG.BIN"));
        Assert.Equal(small, view.Read("LOGS/SMALL.BIN"));

        var again = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal(FatType.Fat12, again.Type);
        Assert.Equal(big, FatImageTests.ReadAll(ref again, "BIG.BIN", 777));
        Assert.Equal(small, FatImageTests.ReadAll(ref again, "LOGS/SMALL.BIN", 512));
        Assert.Equal(1012u - 701 - 1 - 6, again.FreeClusters());
        Assert.True(again.Open("BIG.BIN", out var seek));
        Assert.True(again.Seek(ref seek, 341 * 512 + 3));                    // through the entry across the blocks
        var three = new byte[3];
        Assert.Equal(3, again.Read(ref seek, three));
        Assert.Equal(big.AsSpan(341 * 512 + 3, 3).ToArray(), three);
    }

    [Fact]
    public void Two_chains_interleaved_share_each_FAT_byte_and_deleting_one_leaves_every_entry_of_the_other_whole()
    {
        // two files written a cluster at a time by turns: one takes the even clusters, the other the odd ones, so the
        // byte between each pair of 12-bit entries holds half of each file's (and the pairs across the FAT's blocks too)
        var device = new FatImageDevice(new byte[512 * 1024]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Format());
        Assert.True(disk.Create("EVEN.BIN", out var even));
        Assert.True(disk.Create("ODD.BIN", out var odd));
        var evenData = FatImageTests.Pattern(400 * 512, 1);
        var oddData = FatImageTests.Pattern(400 * 512, 2);
        for (int i = 0; i < 400; i++)
        {
            Assert.Equal(512, disk.Write(ref even, evenData.AsSpan(i * 512, 512)));
            Assert.Equal(512, disk.Write(ref odd, oddData.AsSpan(i * 512, 512)));
        }

        Assert.True(disk.Close(ref even));
        Assert.True(disk.Close(ref odd));
        var view = FatImageTests.Whole(device);
        Assert.Equal(Enumerable.Range(0, 400).Select(i => (uint)(2 + 2 * i)), view.Chain(view.Find("EVEN.BIN")!.Cluster));
        Assert.Equal(Enumerable.Range(0, 400).Select(i => (uint)(3 + 2 * i)), view.Chain(view.Find("ODD.BIN")!.Cluster));

        Assert.True(disk.Delete("EVEN.BIN"));

        view = FatImageTests.Whole(device);
        Assert.Equal(Enumerable.Range(0, 400).Select(i => (uint)(3 + 2 * i)), view.Chain(view.Find("ODD.BIN")!.Cluster));
        Assert.All(Enumerable.Range(0, 400), i => Assert.Equal(0u, view.RawEntry(0, (uint)(2 + 2 * i))));
        Assert.Equal(oddData, view.Read("ODD.BIN"));
        Assert.Equal(1012u - 400, disk.FreeClusters());

        // a file that takes the free clusters after the last taken, then the freed even ones
        Assert.True(disk.Create("AGAIN.BIN", out var again));
        Assert.Equal(400 * 512, disk.Write(ref again, evenData));
        Assert.True(disk.Close(ref again));
        view = FatImageTests.Whole(device);
        Assert.Equal(oddData, view.Read("ODD.BIN"));
        Assert.Equal(evenData, view.Read("AGAIN.BIN"));
    }

    [Fact]
    public void A_write_that_fills_a_small_volume_writes_what_fits_says_Full_and_a_delete_makes_room()
    {
        // 8 KB: 13 clusters of 512 bytes
        var device = new FatImageDevice(new byte[8192]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Format());
        var data = FatImageTests.Pattern(14 * 512, 3);

        Assert.True(disk.Create("ALL.BIN", out var file));
        Assert.Equal(13 * 512, disk.Write(ref file, data));
        Assert.Equal(FatError.Full, disk.Error);
        Assert.True(disk.Close(ref file));
        Assert.Equal(0u, disk.FreeClusters());
        Assert.False(disk.CreateDirectory("DIR"));
        Assert.Equal(FatError.Full, disk.Error);
        Assert.Equal(data[..(13 * 512)], FatImageTests.Whole(device).Read("ALL.BIN"));

        Assert.True(disk.Delete("ALL.BIN"));
        Assert.Equal(13u, disk.FreeClusters());
        Assert.Equal(13, FatImageTests.Whole(device).FreeClusters());
    }

    [Fact]
    public void The_root_of_16_entries_fills_up_and_a_subdirectory_grows_by_clusters()
    {
        // 4 KB: 16 root entries, 5 clusters
        var device = new FatImageDevice(new byte[4096]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Format());
        Assert.True(disk.CreateDirectory("D"));
        for (int i = 1; i < 16; i++)
        {
            Assert.True(disk.Create($"F{i}.TXT", out var file), $"{i}: {disk.Error}");
            Assert.True(disk.Close(ref file));
        }

        Assert.False(disk.Create("F16.TXT", out _));
        Assert.Equal(FatError.DirectoryFull, disk.Error);

        // D's first cluster has room for 14 entries more after "." and ".."; the 15th takes a second cluster
        for (int i = 0; i < 20; i++)
        {
            Assert.True(disk.Create($"D/G{i}.TXT", out var file), $"{i}: {disk.Error}");
            Assert.True(disk.Close(ref file));
        }

        var view = FatImageTests.Whole(device);
        Assert.Equal(2, view.Chain(view.Find("D")!.Cluster).Count);
        Assert.Equal(20, view.Directory(view.Find("D")!.Cluster).Count(e => e.Name.StartsWith('G')));
        Assert.Equal(3u, disk.FreeClusters());

        // the three clusters left, then Full
        Assert.True(disk.Create("D/G0.TXT", out var last));
        Assert.Equal(3 * 512, disk.Write(ref last, new byte[4 * 512]));
        Assert.Equal(FatError.Full, disk.Error);
        Assert.True(disk.Close(ref last));
        FatImageTests.Whole(device);
    }

    [Fact]
    public void A_FAT16_volume_Format_made_takes_files_as_an_mkfs_fat_one_does()
    {
        // 4 MB: FAT16, 8127 clusters, one FAT
        var device = new FatImageDevice(new byte[4 << 20]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Format());
        var data = FatImageTests.Pattern(5000, 4);
        Assert.True(disk.CreateDirectory("A"));
        Assert.True(disk.Create("A/B.BIN", out var file));
        Assert.Equal(data.Length, disk.Write(ref file, data));
        Assert.True(disk.Close(ref file));

        var view = FatImageTests.Whole(device);
        Assert.False(view.Fat12);
        Assert.Equal(data, view.Read("A/B.BIN"));
        Assert.Equal(8127 - 1 - 10, view.FreeClusters());
    }

    private static byte[] Filled(int length, byte value)
    {
        var bytes = new byte[length];
        bytes.AsSpan().Fill(value);
        return bytes;
    }
}

/// <summary>
/// A device of any number of blocks that keeps only the ones written (the rest read as zeros), for shapes of up to
/// 2 GB: a struct over a class, so that every copy sees the same blocks.
/// </summary>
internal readonly struct SparseDevice(uint blocks) : IBlockDevice
{
    private readonly Dictionary<uint, byte[]> _blocks = [];
    private readonly int[] _writes = [0];

    public uint BlockCount => blocks;

    public int Writes => _writes[0];

    public bool ReadBlock(uint block, Span<byte> data)
    {
        if (data.Length != 512 || block >= blocks)
        {
            return false;
        }

        if (_blocks.TryGetValue(block, out var bytes))
        {
            bytes.CopyTo(data);
        }
        else
        {
            data.Clear();
        }

        return true;
    }

    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        _writes[0]++;
        if (data.Length != 512 || block >= blocks)
        {
            return false;
        }

        _blocks[block] = data.ToArray();
        return true;
    }

    /// <summary>The bytes of <paramref name="block"/>: zeros when it was never written.</summary>
    public byte[] Block(uint block) => _blocks.TryGetValue(block, out var bytes) ? bytes : new byte[512];
}
