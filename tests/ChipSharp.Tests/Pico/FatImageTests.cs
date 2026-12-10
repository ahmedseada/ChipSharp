using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChipSharp.Components;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' Fat on .NET over the disk images in FatImages, which mkfs.fat 4.2, mformat 4.0.50 and mtools
/// made (FAT12, FAT16 and FAT32, superfloppy and MBR, fragmented, nearly full, with a wrong or unknown FSInfo, and four that
/// hold no volume): it mounts each with the layout fsck.fat, 7-Zip and pyfatfs read in it (manifest.json), reads each
/// file to the byte, lists each directory, refuses what it does not read with the reason; then writes (new files,
/// appends, cuts, deletes, directories, a full volume, a full root) and each image it wrote is whole by
/// <see cref="FatImageView"/>'s own reading of it. <see cref="FatToolTests"/> has the same images checked by the tools.
/// </summary>
public sealed class FatImageTests
{
    private static readonly JsonElement[] Images = [.. JsonDocument.Parse(
        File.ReadAllText(Path.Combine(FatImageDevice.Folder, "manifest.json"))).RootElement.GetProperty("images").EnumerateArray()];

    public static TheoryData<string> Formatted => [.. Images.Where(i => i.GetProperty("kind").GetString() == "formatted")
        .Select(i => i.GetProperty("file").GetString()!)];

    [Theory]
    [MemberData(nameof(Formatted))]
    public void Each_image_mounts_with_the_layout_its_formatter_gave_it_and_each_file_reads_back_to_the_byte(string image)
    {
        var info = Images.Single(i => i.GetProperty("file").GetString() == image);
        var device = FatImageDevice.Of(image);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);

        Assert.True(disk.Mount(), $"{image}: {disk.Error}");
        Assert.Equal(info.GetProperty("fat_type").GetString(), disk.Type.ToString().ToUpperInvariant());
        Assert.Equal(info.GetProperty("cluster_count").GetUInt32(), disk.Clusters);
        Assert.Equal(info.GetProperty("cluster_size").GetUInt32(), disk.ClusterBytes);
        Assert.Equal(info.GetProperty("free_clusters").GetUInt32(), disk.FreeClusters());

        var files = info.GetProperty("files").EnumerateArray().ToList();
        foreach (var file in files)
        {
            string path = ShortPath(file);
            Assert.True(disk.Find(path, out var entry), $"{image} {path}: {disk.Error}");
            Assert.Equal(file.GetProperty("is_dir").GetBoolean(), entry.IsDirectory);
            Assert.Equal(file.GetProperty("size").GetUInt32(), entry.Size);
            Assert.Equal(file.GetProperty("first_cluster").GetUInt32(), entry.FirstCluster);
            Assert.Equal(Convert.ToByte(file.GetProperty("attr").GetString(), 16), entry.Attributes);
            Assert.Equal(Shown(file), Name(entry));
            if (!entry.IsDirectory)
            {
                // in pieces that cross sectors and clusters, and at once
                Assert.Equal(file.GetProperty("sha256").GetString(), Sha256(ReadAll(ref disk, path, 333)));
                Assert.Equal(file.GetProperty("sha256").GetString(), Sha256(ReadAll(ref disk, path, 1 << 20)));
            }
        }

        // each directory lists what is in it: the root, DATA, DATA/LOGS, in the order of their entries
        foreach (string directory in files.Where(f => f.GetProperty("is_dir").GetBoolean()).Select(ShortPath).Prepend("/"))
        {
            string prefix = directory == "/" ? "/" : directory + "/";
            var expected = files.Where(f => ShortPath(f).StartsWith(prefix, StringComparison.Ordinal)
                    && !ShortPath(f)[prefix.Length..].Contains('/', StringComparison.Ordinal))
                .Select(Shown).Order(StringComparer.Ordinal);
            Assert.Equal(expected, List(ref disk, directory).Select(e => e.Name).Order(StringComparer.Ordinal));
        }

        Assert.Equal(0, device.Counts.Writes);
    }

    [Theory]
    [InlineData("blank.img", FatError.NoFileSystem)]
    [InlineData("mbr-nofs.img", FatError.NoFileSystem)]
    [InlineData("mbr-badbpb.img", FatError.Unsupported)]
    [InlineData("super-badbpb.img", FatError.Unsupported)]
    public void An_image_with_no_volume_it_reads_is_refused_with_the_reason(string image, FatError error)
    {
        var device = FatImageDevice.Of(image);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);

        Assert.False(disk.Mount());
        Assert.Equal(error, disk.Error);
        Assert.Equal(FatType.None, disk.Type);
        Assert.False(disk.Open("HELLO.TXT", out _));
        Assert.Equal(FatError.NotMounted, disk.Error);
        Assert.Equal(0, device.Counts.Writes);
    }

    [Fact]
    public void The_kind_comes_from_the_count_of_clusters_alone_and_exFAT_and_other_sector_sizes_are_refused()
    {
        // fat16-super: 4 reserved sectors, 2 FATs of 20, 32 of root directory (76 before the data), 4 sectors a cluster
        static FatType Kind(uint clusters, out FatError error, out uint counted)
        {
            var image = FatImageDevice.Load("fat16-super.img");
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(19), (ushort)(76 + clusters * 4));
            var disk = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
            disk.Mount();
            error = disk.Error;
            counted = disk.Clusters;
            return disk.Type;
        }

        // 4084 clusters: FAT12, which the FAT of 20 blocks holds (6129 bytes of 12-bit entries)
        Assert.Equal(FatType.Fat12, Kind(4084, out var error, out uint counted));
        Assert.Equal((FatError.None, 4084u), (error, counted));
        Assert.Equal(FatType.Fat16, Kind(4085, out error, out counted));
        Assert.Equal((FatError.None, 4085u), (error, counted));

        // FAT32's first: 65525 clusters (32 reserved and 2 FATs of 520 sectors before the data, a sector a cluster);
        // 65524 is FAT16 by the count, which a FAT32 boot sector (no root entries) is not
        foreach (var (clusters, type) in new[] { (65525u, FatType.Fat32), (65524u, FatType.None) })
        {
            var image = FatImageDevice.Load("fat32-super.img");
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(32), 1072 + clusters);
            var disk = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
            Assert.Equal(type == FatType.Fat32, disk.Mount());
            Assert.Equal(type, disk.Type);
        }

        // what the boot sector's text says, and an MBR's type byte, count for nothing
        var labelled = FatImageDevice.Load("fat16-super.img");
        "FAT32   "u8.CopyTo(labelled.AsSpan(54));
        var fat16 = new Fat<FatImageDevice>(new FatImageDevice(labelled), new byte[512]);
        Assert.True(fat16.Mount());
        Assert.Equal(FatType.Fat16, fat16.Type);
        var linux = FatImageDevice.Load("fat32-mbr.img");
        linux[446 + 4] = 0x83;
        var typed = new Fat<FatImageDevice>(new FatImageDevice(linux), new byte[512]);
        Assert.True(typed.Mount());
        Assert.Equal(FatType.Fat32, typed.Type);

        // the partition in the MBR's fourth entry
        var fourth = FatImageDevice.Load("fat16-mbr.img");
        fourth.AsSpan(446, 16).CopyTo(fourth.AsSpan(446 + 48));
        fourth.AsSpan(446, 16).Clear();
        var last = new Fat<FatImageDevice>(new FatImageDevice(fourth), new byte[512]);
        Assert.True(last.Mount());
        Assert.True(last.Find("DATA/LOGS/LOG1.TXT", out _));

        Assert.Equal(FatError.Unsupported, Refused("fat16-super.img", image =>
        {
            // exFAT's boot sector: a jump, "EXFAT   ", zeros where a BPB would be, 0x55AA
            image.AsSpan(0, 510).Clear();
            new byte[] { 0xEB, 0x76, 0x90 }.CopyTo(image, 0);
            "EXFAT   "u8.CopyTo(image.AsSpan(3));
        }));
        Assert.Equal(FatError.Unsupported, Refused("fat16-super.img", image => image[12] = 0x10));   // 4096-byte sectors
        Assert.Equal(FatError.Unsupported, Refused("fat16-super.img", image => image[16] = 3));     // three FATs
        Assert.Equal(FatError.Unsupported, Refused("fat16-super.img", image => image[17] = 7));     // root entries not a sector's
        Assert.Equal(FatError.Unsupported, Refused("fat16-super.img", image => image[22] = 1));     // a FAT too small
        Assert.Equal(FatError.Unsupported, Refused("fat32-super.img", image => image[42] = 1));     // FAT32 version 0.1
        Assert.Equal(FatError.Unsupported, Refused("fat32-super.img", image => image[44] = 0));     // root cluster 0
        Assert.Equal(FatError.Unsupported, Refused("fat16-mbr.img", image => image[446 + 13] = 0x10)); // bigger than its partition
        Assert.Equal(FatError.NoFileSystem, Refused("fat16-super.img", image => image[510] = 0));   // no 0x55AA

        // bigger than the device
        var cut = FatImageDevice.Load("fat16-super.img")[..(4 * 1048576)];
        var small = new Fat<FatImageDevice>(new FatImageDevice(cut), new byte[512]);
        Assert.False(small.Mount());
        Assert.Equal(FatError.Unsupported, small.Error);
    }

    [Fact]
    public void Paths_take_either_separator_and_any_case_and_a_name_that_is_no_8_3_name_is_refused()
    {
        var disk = Mounted("fat16-mbr.img", out _);

        foreach (string path in (string[])["DATA/README.TXT", "/DATA/README.TXT", "\\data\\readme.txt", "Data/ReadMe.Txt"])
        {
            Assert.True(disk.Open(path, out var file), path);
            Assert.Equal(25u, file.Size);
        }

        Assert.True(disk.Find("LONGFI~1.TXT", out var alias));
        Assert.Equal(33u, alias.Size);
        Assert.True(disk.Find("lower.txt", out _));

        foreach (var (path, error) in new (string, FatError)[]
        {
            ("NOPE.TXT", FatError.NotFound), ("NOPE/HELLO.TXT", FatError.NotFound), ("DATA/NOPE.TXT", FatError.NotFound),
            ("HELLO.TXT/X.TXT", FatError.NotADirectory), ("DATA", FatError.NotAFile), ("DATA/LOGS", FatError.NotAFile),
            ("", FatError.BadName), ("/", FatError.BadName), ("DATA//README.TXT", FatError.BadName), ("DATA/", FatError.BadName),
            ("Long file name.txt", FatError.BadName), ("TOOLONGNAME.TXT", FatError.BadName), ("A.TEXT", FatError.BadName),
            ("A+B.TXT", FatError.BadName), ("A.B.C", FatError.BadName), (".", FatError.BadName), ("..", FatError.BadName),
        })
        {
            Assert.False(disk.Open(path, out var file), path);
            Assert.Equal((path, error), (path, disk.Error));
            Assert.False(file.IsOpen);
        }

        Assert.False(disk.OpenDirectory("HELLO.TXT", out _));
        Assert.Equal(FatError.NotADirectory, disk.Error);
        Assert.True(disk.OpenDirectory("\\", out _));
        Assert.True(disk.OpenDirectory("/data/logs", out var logs));
        Assert.True(disk.Next(ref logs, out var log));
        Assert.Equal("LOG1.TXT", Name(log));
        Assert.False(disk.Next(ref logs, out _));
        Assert.Equal(FatError.None, disk.Error);
        Assert.False(disk.Next(ref logs, out _));   // and stays at its end
    }

    [Fact]
    public void Seek_goes_to_any_byte_of_a_fragmented_file_and_not_past_its_end()
    {
        // FRAG.BIN: 20 clusters and 100 bytes in two runs, 51-58 and 67-79; byte i is (i + 8) % 251
        var disk = Mounted("fat16-frag.img", out _);
        Assert.True(disk.Open("FRAG.BIN", out var file));
        Assert.Equal(20u * 512 + 100, file.Size);
        Span<byte> data = stackalloc byte[700];
        foreach (uint position in (uint[])[0, 1, 511, 512, 4095, 4096, 4097, 7000, 10239, 10240, 10339, 10340])
        {
            Assert.True(disk.Seek(ref file, position), $"{position}: {disk.Error}");
            Assert.Equal(position, file.Position);
            int read = disk.Read(ref file, data);
            Assert.Equal((int)Math.Min(700, file.Size - position), read);
            for (int i = 0; i < read; i++)
            {
                Assert.Equal((byte)((position + i + 8) % 251), data[i]);
            }
        }

        Assert.Equal(0, disk.Read(ref file, data));
        Assert.Equal(FatError.None, disk.Error);
        Assert.False(disk.Seek(ref file, file.Size + 1));
        Assert.Equal(FatError.OutOfRange, disk.Error);
    }

    [Fact]
    public void A_broken_chain_reads_as_far_as_it_goes_then_says_Damaged()
    {
        // PATTERN.BIN on fat16-super: 10000 bytes in 5 clusters of 2 KB; its second cluster's entry made free
        var image = FatImageDevice.Load("fat16-super.img");
        var view = new FatImageView(image);
        var chain = view.Chain(view.Find("PATTERN.BIN")!.Cluster);
        Assert.Equal(5, chain.Count);
        foreach (int copy in (int[])[0, 1])
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(view.FatStart(copy) + (int)chain[1] * 2), 0);
        }

        var disk = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
        Assert.True(disk.Mount());
        Assert.True(disk.Open("PATTERN.BIN", out var file));
        var data = new byte[10000];
        Assert.Equal(4096, disk.Read(ref file, data));
        Assert.Equal(FatError.Damaged, disk.Error);
        Assert.Equal(-1, disk.Read(ref file, data));
        Assert.False(disk.Seek(ref file, 9000));
        Assert.Equal(FatError.Damaged, disk.Error);
    }

    [Fact]
    public void Names_show_in_the_case_their_entry_says_and_a_first_byte_of_0x05_as_0xE5()
    {
        var image = FatImageDevice.Load("fat16-super.img");
        var view = new FatImageView(image);
        var hello = view.Find("HELLO.TXT")!;
        var disk = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
        Assert.True(disk.Mount());

        foreach (var (cases, shown) in new[] { (0x00, "HELLO.TXT"), (0x08, "hello.TXT"), (0x10, "HELLO.txt"), (0x18, "hello.txt") })
        {
            image[hello.Offset + 12] = (byte)cases;
            disk.Mount();
            Assert.True(disk.Find("HELLO.TXT", out var entry));
            Assert.Equal(shown, Name(entry));
        }

        image[hello.Offset] = 0x05;
        disk.Mount();
        Assert.Contains("åello.txt", List(ref disk, "/").Select(e => e.Name));
        Assert.True(disk.Find("SECTOR.BIN", out var sector));
        Assert.Equal(0, sector.Name(new char[9]));
        Assert.Equal(10, sector.Name(new char[10]));
    }

    [Fact]
    public void Before_Mount_and_with_a_file_that_is_not_open_each_call_says_why_and_touches_nothing()
    {
        var device = FatImageDevice.Of("fat16-super.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.Equal((FatType.None, FatError.None, 0u, 0u), (disk.Type, disk.Error, disk.Clusters, disk.ClusterBytes));
        Assert.Equal(Fat.Stamp(2000, 1, 1, 0, 0, 0), disk.Time);
        Assert.False(disk.Open("HELLO.TXT", out _));
        Assert.Equal(FatError.NotMounted, disk.Error);
        Assert.False(disk.Create("NEW.TXT", out _));
        Assert.False(disk.OpenDirectory("", out _));
        Assert.Equal(0u, disk.FreeClusters());
        Assert.False(disk.Flush());
        Assert.Equal(FatError.NotMounted, disk.Error);
        Assert.Equal((0, 0), (device.Counts.Reads, device.Counts.Writes));

        Assert.True(disk.Mount());
        var closed = default(FatFile);
        Assert.Equal(-1, disk.Read(ref closed, new byte[10]));
        Assert.Equal(FatError.Closed, disk.Error);
        Assert.Equal(0, disk.Write(ref closed, "x"u8));
        Assert.Equal(FatError.Closed, disk.Error);
        Assert.False(disk.Seek(ref closed, 0));
        Assert.False(disk.Close(ref closed));
        Assert.Equal(FatError.Closed, disk.Error);
        Assert.Equal(0, device.Counts.Writes);

        // a volume made with default has no buffer: its device's reads fail
        var none = default(Fat<FatImageDevice>);
        Assert.False(none.Open("HELLO.TXT", out _));
        Assert.Equal(FatError.NotMounted, none.Error);
    }

    [Theory]
    [InlineData("fat16-super.img")]
    [InlineData("fat16-mbr.img")]
    [InlineData("fat16-mformat.img")]
    [InlineData("fat16-frag.img")]
    [InlineData("fat32-super.img")]
    [InlineData("fat32-mbr.img")]
    [InlineData("fat32-mbr-mkfs.img")]
    [InlineData("fat32-frag.img")]
    [InlineData("fat12-floppy.img")]
    [InlineData("fat12-mkfs.img")]
    [InlineData("fat12-frag.img")]
    public void A_new_file_written_in_pieces_reads_back_and_takes_the_clusters_it_needs_and_no_more(string name)
    {
        var device = FatImageDevice.Of(name);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        uint free = disk.FreeClusters();
        uint cluster = disk.ClusterBytes;
        var data = Pattern((int)(3 * cluster + 1234), 17);

        Assert.True(disk.Create("NEW.BIN", out var file));
        Assert.Equal(0u, file.Size);
        int at = 0;
        foreach (int piece in Pieces(data.Length))
        {
            Assert.Equal(piece, disk.Write(ref file, data.AsSpan(at, piece)));
            at += piece;
            Assert.Equal((uint)at, file.Position);
            Assert.Equal((uint)at, file.Size);
        }

        Assert.True(disk.Close(ref file), disk.Error.ToString());
        Assert.False(file.IsOpen);

        var view = Whole(device);
        var entry = view.Find("NEW.BIN")!;
        Assert.Equal((uint)data.Length, entry.Size);
        Assert.Equal(0x20, entry.Attributes);
        uint clusters = ((uint)data.Length + cluster - 1) / cluster;
        Assert.Equal((int)clusters, view.Chain(entry.Cluster).Count);
        Assert.Equal(data, view.Read("NEW.BIN"));

        // read back by a fresh mount, through the same and through other pieces
        var again = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal(data, ReadAll(ref again, "NEW.BIN", 1000));
        Assert.Equal(free - clusters, again.FreeClusters());
        if (view.Fat32)
        {
            Assert.Equal(free - clusters, view.Info.Free);
        }
    }

    [Fact]
    public void Append_adds_to_the_end_of_a_file_in_a_subdirectory_and_of_one_that_fills_its_last_cluster()
    {
        var device = FatImageDevice.Of("fat32-mbr.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        var before = ReadAll(ref disk, "DATA/LOGS/LOG1.TXT", 512);
        var lines = new StringBuilder();
        Assert.True(disk.Append("DATA/LOGS/LOG1.TXT", out var log));
        Assert.Equal(log.Size, log.Position);
        for (int line = 21; line <= 120; line++)
        {
            byte[] text = Encoding.ASCII.GetBytes($"log line {line}\r\n");
            lines.Append($"log line {line}\r\n");
            Assert.Equal(text.Length, disk.Write(ref log, text));
            if (line % 25 == 0)
            {
                Assert.True(disk.Flush(ref log));
            }
        }

        Assert.True(disk.Close(ref log));

        // CLUSTER.BIN is one cluster exactly: its next byte takes a new one
        Assert.True(disk.Append("CLUSTER.BIN", out var full));
        Assert.Equal(512u, full.Position);
        Assert.Equal(3, disk.Write(ref full, "abc"u8));
        Assert.True(disk.Close(ref full));
        // a new file through Append
        Assert.True(disk.Append("DATA/NEW.LOG", out var fresh));
        Assert.Equal(0u, fresh.Size);
        Assert.Equal(5, disk.Write(ref fresh, "first"u8));
        Assert.True(disk.Close(ref fresh));

        var view = Whole(device);
        Assert.Equal([.. before, .. Encoding.ASCII.GetBytes(lines.ToString())], view.Read("DATA/LOGS/LOG1.TXT"));
        Assert.Equal([.. Pattern(512, 2), .. "abc"u8.ToArray()], view.Read("CLUSTER.BIN"));
        Assert.Equal("first"u8.ToArray(), view.Read("DATA/NEW.LOG"));
    }

    [Fact]
    public void Create_over_a_file_cuts_it_to_nothing_and_frees_its_clusters_and_an_empty_file_has_no_cluster()
    {
        var device = FatImageDevice.Of("fat16-mformat.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        uint free = disk.FreeClusters();

        Assert.True(disk.Create("PATTERN.BIN", out var file));         // 10000 bytes in 10 clusters of 1 KB
        Assert.Equal(0u, file.Size);
        Assert.Equal(100, disk.Write(ref file, Pattern(100, 9)));
        Assert.True(disk.Close(ref file));
        Assert.Equal(free + 9, disk.FreeClusters());

        Assert.True(disk.Create("NOTHING.TXT", out var nothing));
        Assert.True(disk.Close(ref nothing));
        Assert.True(disk.Create("EMPTY.TXT", out var empty));          // empty already
        Assert.True(disk.Close(ref empty));

        var view = Whole(device);
        Assert.Equal(Pattern(100, 9), view.Read("PATTERN.BIN"));
        Assert.Equal((0u, 0u), (view.Find("NOTHING.TXT")!.Size, view.Find("NOTHING.TXT")!.Cluster));
        Assert.Equal(free + 9, (uint)view.FreeClusters());
    }

    [Theory]
    [InlineData("fat16-super.img")]
    [InlineData("fat32-mbr-mkfs.img")]
    [InlineData("fat12-floppy.img")]
    public void Delete_frees_a_files_clusters_and_deletes_its_long_name_and_takes_only_an_empty_directory(string name)
    {
        var device = FatImageDevice.Of(name);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        uint free = disk.FreeClusters();
        var view = new FatImageView(device.Image);
        var root = view.Directory(0);
        int alias = root.FindIndex(e => e.Name == "LONGFI~1.TXT");
        Assert.True(root[alias - 1].IsLongName && root[alias - 2].IsLongName, "the long name's two entries before it");

        Assert.True(disk.Delete("LONGFI~1.TXT"), disk.Error.ToString());
        Assert.True(disk.Delete("EMPTY.TXT"));                         // no cluster to free
        Assert.False(disk.Find("LONGFI~1.TXT", out _));
        Assert.Equal(FatError.NotFound, disk.Error);
        Assert.False(disk.Delete("LONGFI~1.TXT"));
        Assert.Equal(FatError.NotFound, disk.Error);

        Assert.False(disk.Delete("DATA"));
        Assert.Equal(FatError.NotEmpty, disk.Error);
        Assert.False(disk.Delete("DATA/LOGS"));
        Assert.Equal(FatError.NotEmpty, disk.Error);
        Assert.True(disk.Delete("DATA/LOGS/LOG1.TXT"));
        Assert.True(disk.Delete("/DATA/LOGS"));
        Assert.False(disk.OpenDirectory("DATA/LOGS", out _));

        view = Whole(device);
        root = view.Directory(0);
        Assert.All(root.GetRange(alias - 2, 3), e => Assert.Equal(0xE5, e.Raw[0]));
        Assert.DoesNotContain(view.Directory(view.Find("DATA")!.Cluster), e => e.InUse && e.Name == "LOGS");
        // the long name's file 1 cluster, LOG1.TXT 1, LOGS 1
        Assert.Equal(free + 3, (uint)view.FreeClusters());
        var again = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal(free + 3, again.FreeClusters());
    }

    [Theory]
    [InlineData("fat16-mbr.img")]
    [InlineData("fat32-super.img")]
    [InlineData("fat12-mkfs.img")]
    public void CreateDirectory_makes_a_zeroed_cluster_with_dot_and_dot_dot_and_files_go_in_it(string name)
    {
        var device = FatImageDevice.Of(name);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        disk.Time = Fat.Stamp(2026, 11, 29, 12, 34, 56);

        Assert.True(disk.CreateDirectory("NEW"), disk.Error.ToString());
        Assert.True(disk.CreateDirectory("NEW/SUB"));
        Assert.False(disk.CreateDirectory("new"));
        Assert.Equal(FatError.Exists, disk.Error);
        Assert.False(disk.CreateDirectory("NOPE/SUB"));
        Assert.Equal(FatError.NotFound, disk.Error);
        Assert.True(disk.Create("NEW/SUB/A.TXT", out var file));
        Assert.Equal(6, disk.Write(ref file, "inside"u8));
        Assert.True(disk.Close(ref file));
        Assert.True(disk.OpenDirectory("NEW", out var listing));
        Assert.True(disk.Next(ref listing, out var sub));
        Assert.Equal(("SUB", true, 0x10), (Name(sub), sub.IsDirectory, (int)sub.Attributes));
        Assert.Equal(0x5D7D645Cu, sub.Modified);
        Assert.False(disk.Next(ref listing, out _));

        var view = Whole(device);
        var made = view.Find("NEW")!;
        var inside = view.Directory(made.Cluster);
        Assert.Equal([".", "..", "SUB"], inside.Select(e => e.Name));
        Assert.Equal((made.Cluster, 0u), (inside[0].Cluster, inside[1].Cluster));    // ".." of a child of the root: 0
        Assert.Equal(made.Cluster, view.Directory(inside[2].Cluster)[1].Cluster);
        Assert.Equal("inside"u8.ToArray(), view.Read("NEW/SUB/A.TXT"));
        // the rest of the cluster is zeros
        Assert.All(device.Image.AsSpan(view.ClusterStart(made.Cluster) + 96, view.ClusterBytes - 96).ToArray(),
            b => Assert.Equal(0, b));
        Assert.Equal(0x5D7D645Cu, BinaryPrimitives.ReadUInt32LittleEndian(made.Raw.AsSpan(22)));
        Assert.Equal(0x5D7D645Cu, BinaryPrimitives.ReadUInt32LittleEndian(made.Raw.AsSpan(14)));
    }

    [Fact]
    public void FAT32s_root_grows_by_zeroed_clusters_and_FAT16s_fixed_root_fills_up()
    {
        // fat32-super's root is one cluster of 512 bytes: 16 entries
        var device = FatImageDevice.Of("fat32-super.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        for (int i = 0; i < 40; i++)
        {
            Assert.True(disk.Create($"F{i:D2}.TXT", out var file), $"{i}: {disk.Error}");
            Assert.Equal(2, disk.Write(ref file, Encoding.ASCII.GetBytes($"{i:D2}")));
            Assert.True(disk.Close(ref file));
        }

        var view = Whole(device);
        Assert.True(view.Chain(view.RootCluster).Count >= 4);
        Assert.Equal("39"u8.ToArray(), view.Read("F39.TXT"));
        Assert.Equal(40 + 9, List(ref disk, "/").Count);              // and the 9 it had

        // fat16-super's root has 512 entries: a file a entry, until none is left
        var fixedRoot = FatImageDevice.Of("fat16-super.img");
        var small = new Fat<FatImageDevice>(fixedRoot, new byte[512]);
        Assert.True(small.Mount());
        int used = new FatImageView(fixedRoot.Image).Directory(0).Count;
        int made = 0;
        while (small.Create($"N{made}.TXT", out var file))
        {
            Assert.True(small.Close(ref file));
            made++;
        }

        Assert.Equal(FatError.DirectoryFull, small.Error);
        Assert.Equal(512 - used, made);
        Assert.True(small.Delete("N7.TXT"));
        Assert.True(small.Create("AGAIN.TXT", out var again));        // the deleted entry, taken again
        Assert.True(small.Close(ref again));
        Whole(fixedRoot);
    }

    [Theory]
    [InlineData("fat16-full.img")]
    [InlineData("fat32-full.img")]
    public void A_write_that_fills_the_volume_writes_what_fits_and_says_Full(string name)
    {
        // 5 clusters of 512 bytes free
        var device = FatImageDevice.Of(name);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        Assert.Equal(5u, disk.FreeClusters());
        var data = Pattern(6 * 512, 3);

        Assert.True(disk.Create("MORE.BIN", out var file));
        Assert.Equal(5 * 512, disk.Write(ref file, data));
        Assert.Equal(FatError.Full, disk.Error);
        Assert.Equal(0, disk.Write(ref file, data));
        Assert.Equal(FatError.Full, disk.Error);
        Assert.True(disk.Close(ref file));
        Assert.Equal(0u, disk.FreeClusters());
        Assert.False(disk.CreateDirectory("DIR"));
        Assert.Equal(FatError.Full, disk.Error);

        var view = Whole(device);
        Assert.Equal(data[..(5 * 512)], view.Read("MORE.BIN"));
        Assert.Equal(0, view.FreeClusters());
        if (view.Fat32)
        {
            Assert.Equal(0u, view.Info.Free);
        }

        // freeing makes room again
        Assert.True(disk.Delete("MORE.BIN"));
        Assert.Equal(5u, disk.FreeClusters());
        Whole(device);
    }

    [Fact]
    public void Each_FAT_change_goes_to_both_FATs_and_with_FAT32s_mirroring_off_to_the_active_one_alone()
    {
        var image = FatImageDevice.Load("fat32-super.img");
        image[40] = 0x81;                                              // ExtFlags: mirroring off, FAT 1 (the second) active
        var device = new FatImageDevice(image);
        var view = new FatImageView(image);
        var first = image.AsSpan(view.FatStart(0), 520 * 512).ToArray();
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());

        Assert.True(disk.Create("ONE.BIN", out var file));
        Assert.Equal(2000, disk.Write(ref file, Pattern(2000, 1)));
        Assert.True(disk.Close(ref file));

        Assert.Equal(first, image.AsSpan(view.FatStart(0), 520 * 512).ToArray());
        Assert.NotEqual(first, image.AsSpan(view.FatStart(1), 520 * 512).ToArray());
        Assert.Empty(view.Problems());
        Assert.Equal(Pattern(2000, 1), view.Read("ONE.BIN"));

        // with mirroring on (every other image), the two stay the same: Whole checks it
        var mirrored = FatImageDevice.Of("fat16-mformat.img");
        var both = new Fat<FatImageDevice>(mirrored, new byte[512]);
        Assert.True(both.Mount());
        Assert.True(both.Create("TWO.BIN", out var two));
        Assert.Equal(3000, both.Write(ref two, Pattern(3000, 2)));
        Assert.True(both.Close(ref two));
        Whole(mirrored);
    }

    [Fact]
    public void Clusters_are_taken_as_FatFs_takes_them_and_FAT32s_top_four_bits_are_kept()
    {
        // fat16-frag: B.BIN's 8 clusters were freed, FRAG.BIN took them and 13 more; the first free after the
        // allocation hint (none on FAT16: from 2) is the first a new file takes, then the one after it
        var device = FatImageDevice.Of("fat16-frag.img");
        var view = new FatImageView(device.Image);
        uint firstFree = 2;
        while (view.Link(firstFree) != 0)
        {
            firstFree++;
        }

        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        Assert.True(disk.Create("NEXT.BIN", out var file));
        Assert.Equal(1536, disk.Write(ref file, Pattern(1536, 0)));
        Assert.True(disk.Close(ref file));
        Assert.Equal([firstFree, firstFree + 1, firstFree + 2], Whole(device).Chain(view.Find("NEXT.BIN")!.Cluster));

        // fat32-super: FSInfo's Nxt_Free is 43, so a new file starts at 44; that entry's top 4 bits set (still free)
        var image = FatImageDevice.Load("fat32-super.img");
        var fat32 = new FatImageView(image);
        Assert.Equal(43u, fat32.Info.Next);
        foreach (int copy in (int[])[0, 1])
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(fat32.FatStart(copy) + 44 * 4), 0xF0000000);
        }

        var thirtyTwo = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
        Assert.True(thirtyTwo.Mount());
        Assert.True(thirtyTwo.Create("TOP.BIN", out var top));
        Assert.Equal(700, thirtyTwo.Write(ref top, Pattern(700, 0)));
        Assert.True(thirtyTwo.Close(ref top));
        Assert.Equal([44u, 45u], fat32.Chain(fat32.Find("TOP.BIN")!.Cluster));
        Assert.Equal(0xF0000000u | 45, fat32.RawEntry(0, 44));
        Assert.Equal(0x0FFFFFFFu, fat32.RawEntry(1, 45));
        Assert.Equal(45u, fat32.Info.Next);
    }

    [Theory]
    [InlineData("fat32-fsinfo-unknown.img", 0xFFFFFFFFu)]
    [InlineData("fat32-fsinfo-bad.img", 0xFFFFFFFFu)]
    [InlineData("fat32-super.img", 66470u - 2)]
    public void FSInfo_is_used_when_it_is_in_range_and_written_right_after_a_change(string name, uint after)
    {
        var device = FatImageDevice.Of(name);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        int readsAtMount = device.Counts.Reads;
        Assert.True(disk.Create("INFO.BIN", out var file));
        Assert.Equal(1000, disk.Write(ref file, Pattern(1000, 5)));
        Assert.True(disk.Close(ref file));

        var view = Whole(device);
        Assert.Equal(after, view.Info.Free);
        Assert.Equal(view.Chain(view.Find("INFO.BIN")!.Cluster)[^1], view.Info.Next);

        // counted when FSInfo's is not known or out of range, then kept right
        Assert.Equal(66470u - 2, disk.FreeClusters());
        Assert.True(disk.Flush());
        Assert.Equal(66470u - 2, Whole(device).Info.Free);
        Assert.True(readsAtMount <= 3);
    }

    [Fact]
    public void Several_files_open_at_once_share_the_one_buffer_and_each_reads_back_right()
    {
        var device = FatImageDevice.Of("fat16-super.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        Assert.True(disk.Create("A.BIN", out var a));
        Assert.True(disk.Create("B.BIN", out var b));
        Assert.True(disk.Open("PATTERN.BIN", out var pattern));
        var dataA = Pattern(9000, 1);
        var dataB = Pattern(7000, 2);
        var read = new byte[10000];
        int readAt = 0;
        for (int i = 0; i < 30; i++)
        {
            Assert.Equal(300, disk.Write(ref a, dataA.AsSpan(i * 300, 300)));
            readAt += disk.Read(ref pattern, read.AsSpan(readAt, 333));
            if (i * 233 + 233 <= dataB.Length)
            {
                Assert.Equal(233, disk.Write(ref b, dataB.AsSpan(i * 233, 233)));
            }
        }

        Assert.Equal(30u * 233, b.Size);
        Assert.Equal(10, disk.Write(ref b, dataB.AsSpan(6990, 10)));
        Assert.True(disk.Close(ref a));
        Assert.True(disk.Close(ref b));
        Assert.Equal(Pattern(readAt, 0), read[..readAt]);

        var view = Whole(device);
        Assert.Equal(dataA, view.Read("A.BIN"));
        Assert.Equal(dataB, view.Read("B.BIN"));
    }

    [Fact]
    public void A_READ_ONLY_file_is_read_and_not_written_cut_appended_or_deleted()
    {
        var image = FatImageDevice.Load("fat16-mbr.img");
        var view = new FatImageView(image);
        image[view.Find("HELLO.TXT")!.Offset + 11] |= 0x01;
        var device = new FatImageDevice(image);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());

        Assert.True(disk.Open("HELLO.TXT", out var file));
        Assert.Equal("Hello, ChipSharp!\r\n"u8.ToArray(), ReadAll(ref disk, "HELLO.TXT", 100));
        Assert.Equal(0, disk.Write(ref file, "x"u8));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.Create("HELLO.TXT", out _));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.Append("HELLO.TXT", out _));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.False(disk.Delete("HELLO.TXT"));
        Assert.Equal(FatError.ReadOnly, disk.Error);
        Assert.True(disk.Close(ref file));
        Assert.Equal(0, device.Counts.Writes);
    }

    [Fact]
    public void A_device_that_fails_says_Device_and_once_it_answers_again_the_volume_is_whole()
    {
        // the card stops taking writes in the middle of one: the block it could not write stays in the buffer
        var device = FatImageDevice.Of("fat16-mbr.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        Assert.True(disk.Create("FAIL.BIN", out var file));
        device.Counts.FailWrite = device.Counts.Writes + 4;
        int written = disk.Write(ref file, Pattern(5000, 0));
        Assert.True(written is > 0 and < 5000, $"{written}");
        Assert.Equal(FatError.Device, disk.Error);
        Assert.False(disk.Close(ref file));
        Assert.Equal(FatError.Device, disk.Error);
        Assert.True(file.IsOpen);

        // it answers again: the close goes through, and the file has what Write said it wrote
        device.Counts.FailWrite = 0;
        Assert.True(disk.Close(ref file));
        Assert.Equal(Pattern(written, 0), Whole(device).Read("FAIL.BIN"));

        // a read that fails
        var reading = FatImageDevice.Of("fat16-super.img");
        var other = new Fat<FatImageDevice>(reading, new byte[512]);
        Assert.True(other.Mount());
        Assert.True(other.Open("PATTERN.BIN", out var pattern));
        reading.Counts.FailRead = reading.Counts.Reads + 2;
        var data = new byte[10000];
        int read = other.Read(ref pattern, data);
        Assert.Equal(FatError.Device, other.Error);
        Assert.True(read is > 0 and < 10000, $"{read}");
        Assert.Equal(Pattern(read, 0), data[..read]);

        // and one that fails at once: no volume
        var dead = FatImageDevice.Of("fat16-super.img");
        dead.Counts.FailRead = 1;
        var none = new Fat<FatImageDevice>(dead, new byte[512]);
        Assert.False(none.Mount());
        Assert.Equal(FatError.Device, none.Error);
    }

    [Fact]
    public void Time_stamps_what_is_created_and_written_and_reading_writes_nothing()
    {
        var device = FatImageDevice.Of("fat32-mbr-mkfs.img");
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        disk.Time = Fat.Stamp(2026, 11, 29, 12, 34, 56);
        Assert.True(disk.Create("STAMP.TXT", out var file));
        disk.Time = Fat.Stamp(2027, 1, 2, 3, 4, 6);
        Assert.Equal(2, disk.Write(ref file, "hi"u8));
        Assert.True(disk.Close(ref file));

        var entry = Whole(device).Find("STAMP.TXT")!;
        Assert.Equal(0x5D7D645Cu, BinaryPrimitives.ReadUInt32LittleEndian(entry.Raw.AsSpan(14)));     // created
        Assert.Equal(Fat.Stamp(2027, 1, 2, 3, 4, 6), BinaryPrimitives.ReadUInt32LittleEndian(entry.Raw.AsSpan(22)));
        Assert.Equal(Fat.Stamp(2027, 1, 2, 0, 0, 0) >> 16, BinaryPrimitives.ReadUInt16LittleEndian(entry.Raw.AsSpan(18)));
        Assert.True(disk.Find("STAMP.TXT", out var found));
        Assert.Equal(Fat.Stamp(2027, 1, 2, 3, 4, 6), found.Modified);

        int writes = device.Counts.Writes;
        Assert.True(disk.Open("STAMP.TXT", out var again));
        Assert.Equal(2, disk.Read(ref again, new byte[10]));
        Assert.True(disk.Close(ref again));
        Assert.Equal(writes, device.Counts.Writes);
    }

    /// <summary>The 8.3 path of a manifest file: its directories, then its short name.</summary>
    internal static string ShortPath(JsonElement file)
    {
        string path = file.GetProperty("path").GetString()!;
        return path[..(path.LastIndexOf('/') + 1)] + file.GetProperty("short_name").GetString();
    }

    /// <summary>The name Fat shows a manifest file by: its long name's 8.3 alias, else its name as the readers show it.</summary>
    private static string Shown(JsonElement file) => file.GetProperty("long_name").ValueKind == JsonValueKind.Null
        ? file.GetProperty("path").GetString()!.Split('/')[^1]
        : file.GetProperty("short_name").GetString()!;

    internal static string Name(FatEntry entry)
    {
        var name = new char[12];
        return new string(name, 0, entry.Name(name));
    }

    /// <summary>The file at <paramref name="path"/>, read <paramref name="piece"/> bytes a call.</summary>
    internal static byte[] ReadAll(ref Fat<FatImageDevice> disk, string path, int piece)
    {
        Assert.True(disk.Open(path, out var file), $"{path}: {disk.Error}");
        var bytes = new byte[file.Size];
        var buffer = new byte[piece];
        int at = 0;
        int read;
        while ((read = disk.Read(ref file, buffer)) > 0)
        {
            buffer.AsSpan(0, read).CopyTo(bytes.AsSpan(at));
            at += read;
        }

        Assert.Equal(0, read);
        Assert.Equal(bytes.Length, at);
        return bytes;
    }

    /// <summary>The entries <see cref="Fat{TDevice}.Next"/> gives in a directory, with their names.</summary>
    internal static List<(string Name, FatEntry Entry)> List(ref Fat<FatImageDevice> disk, string path)
    {
        Assert.True(disk.OpenDirectory(path, out var directory), $"{path}: {disk.Error}");
        var entries = new List<(string, FatEntry)>();
        while (disk.Next(ref directory, out var entry))
        {
            entries.Add((Name(entry), entry));
        }

        Assert.Equal(FatError.None, disk.Error);
        return entries;
    }

    /// <summary>Byte i is (i + seed) % 251, as the images' files have it.</summary>
    internal static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i + seed) % 251))];

    /// <summary>Pieces of 1 to 4096 bytes that make up <paramref name="length"/>.</summary>
    private static IEnumerable<int> Pieces(int length)
    {
        int[] sizes = [1, 100, 411, 512, 1, 1000, 4096, 7, 512, 3000];
        for (int i = 0, left = length; left > 0; i++)
        {
            int piece = Math.Min(sizes[i % sizes.Length], left);
            yield return piece;
            left -= piece;
        }
    }

    /// <summary>The image the device holds, with no problem <see cref="FatImageView"/> finds in it.</summary>
    internal static FatImageView Whole(FatImageDevice device)
    {
        var view = new FatImageView(device.Image);
        Assert.Empty(view.Problems());
        return view;
    }

    private static Fat<FatImageDevice> Mounted(string image, out FatImageDevice device)
    {
        device = FatImageDevice.Of(image);
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount(), $"{image}: {disk.Error}");
        return disk;
    }

    private static FatError Refused(string name, Action<byte[]> change)
    {
        var image = FatImageDevice.Load(name);
        change(image);
        var disk = new Fat<FatImageDevice>(new FatImageDevice(image), new byte[512]);
        Assert.False(disk.Mount());
        Assert.Equal(FatType.None, disk.Type);
        return disk.Error;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
