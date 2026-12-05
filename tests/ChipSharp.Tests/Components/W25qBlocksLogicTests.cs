using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' W25qBlocks on .NET: its logic, W25qBlocksCore, over W25qCore and a model of a W25Q
/// (<see cref="W25qModel"/>). Fat mounts an mkfs.fat FAT16 volume put on the flash and reads each file of it to the
/// byte with no erase; files written, appended, deleted and a directory made read back after a remount, the flash's bytes
/// whole by <see cref="FatImageView"/>'s own reading. Eight blocks of a sector cost one erase, a read between them none, a
/// block written as it is none, a page all FFh no program; a block reads back from the buffer before the flush; copies
/// share what is held, two flashes share the buffer; a protected chip makes the flush say false (also when it clears WEL
/// for the refused erase: the read-back sees it) and keeps the changes for a later flush. And the part: its size and
/// members, made with default or over a flash not open it has no blocks.
/// </summary>
public sealed class W25qBlocksLogicTests
{
    private const BindingFlags Statics = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly JsonElement[] Images = [.. JsonDocument.Parse(
        File.ReadAllText(Path.Combine(FatImageDevice.Folder, "manifest.json"))).RootElement.GetProperty("images").EnumerateArray()];

    public W25qBlocksLogicTests()
    {
        // the buffer and what it holds are static, one set for FakeSpi: each test starts with nothing held
        typeof(W25qBlocksCore<FakeSpi>).GetField("_owner", Statics)!.SetValue(null, 0);
        typeof(W25qBlocksCore<FakeSpi>).GetField("_dirty", Statics)!.SetValue(null, false);
    }

    [Fact]
    public void Fat_mounts_an_mkfs_fat_volume_on_the_flash_and_reads_each_file_to_the_byte_with_no_erase()
    {
        var (chip, blocks) = Formatted("fat16-frag.img");
        var disk = new Fat<W25qBlocksCore<FakeSpi>>(blocks, new byte[512]);

        Assert.True(disk.Mount(), disk.Error.ToString());
        Assert.Equal(FatType.Fat16, disk.Type);
        Assert.Equal(512u, disk.ClusterBytes);
        var info = Images.Single(i => i.GetProperty("file").GetString() == "fat16-frag.img");
        Assert.Equal(info.GetProperty("cluster_count").GetUInt32(), disk.Clusters);
        foreach (var file in info.GetProperty("files").EnumerateArray().Where(f => !f.GetProperty("is_dir").GetBoolean()))
        {
            var path = FatImageTests.ShortPath(file);
            Assert.Equal(file.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(ReadAll(ref disk, path))));
        }

        Assert.Equal(0, chip.Erases.Sum());
        Assert.Equal(0, chip.Programs);
    }

    [Fact]
    public void Files_written_appended_deleted_and_a_directory_made_read_back_after_the_flush_and_a_remount()
    {
        var (chip, blocks) = Formatted("fat16-frag.img");
        var disk = new Fat<W25qBlocksCore<FakeSpi>>(blocks, new byte[512]);
        Assert.True(disk.Mount());
        var hello = ReadAll(ref disk, "HELLO.TXT");

        var data = Pattern(10_000, 3);
        Assert.True(disk.Create("NEW.BIN", out var file));
        Assert.Equal(data.Length, disk.Write(ref file, data));
        Assert.True(disk.Close(ref file));
        Assert.True(disk.Append("HELLO.TXT", out var log));
        Assert.Equal(9, disk.Write(ref log, " and more"u8));
        Assert.True(disk.Close(ref log));
        Assert.True(disk.Delete("A.BIN"));
        Assert.True(disk.CreateDirectory("SAVED"));

        // the last sector written is still in RAM: the program's own copy of the blocks flushes what the volume's wrote
        var erases = chip.Erases.Sum();
        Assert.True(blocks.Flush());
        Assert.Equal(erases + 1, chip.Erases.Sum());
        Assert.True(blocks.Flush());
        Assert.Equal(erases + 1, chip.Erases.Sum());

        // the flash's bytes, read by FatImageView's own parser: no problem, the files as written
        var view = new FatImageView(chip.Memory.ToArray());
        Assert.Empty(view.Problems());
        Assert.Equal(data, view.Read("NEW.BIN"));
        Assert.Equal([.. hello, .. " and more"u8.ToArray()], view.Read("HELLO.TXT"));
        Assert.Null(view.Find("A.BIN"));
        Assert.True(view.Find("SAVED")!.IsDirectory);

        // and through new blocks over the flash opened again, a new volume
        var again = new Fat<W25qBlocksCore<FakeSpi>>(new W25qBlocksCore<FakeSpi>(Opened(chip)), new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal(data, ReadAll(ref again, "NEW.BIN"));
        Assert.False(again.Find("A.BIN", out _));

        // the wear of it: the 20 new clusters of a 10,000-byte file, its data and the FAT written by turns, so the
        // sector of each FAT's entries (blocks 1 and 33: sectors 0 and 4) erased once a cluster, and a few more
        Assert.Equal(chip.Erases[0], chip.Erases[4]);
        Assert.InRange(chip.Erases[0], 20, 24);
        Assert.Equal(chip.Erases[0], chip.Erases.Max());
    }

    [Fact]
    public void Eight_blocks_of_a_sector_cost_one_erase_a_read_between_them_none_and_they_read_back_before_the_flush()
    {
        var chip = new W25qModel();
        var blocks = new W25qBlocksCore<FakeSpi>(Opened(chip));
        var other = new byte[512];
        for (uint block = 16; block < 24; block++)
        {
            Assert.True(blocks.WriteBlock(block, Pattern(512, (int)block)));
            Assert.True(blocks.ReadBlock(3, other));                      // another sector: from the flash
            Assert.All(other, b => Assert.Equal(0xFF, b));
        }

        Assert.Equal(0, chip.Erases.Sum());
        Assert.Equal(0, chip.Programs);
        var back = new byte[512];
        Assert.True(blocks.ReadBlock(17, back));                         // from the buffer, with the change
        Assert.Equal(Pattern(512, 17), back);
        Assert.Equal(0xFF, chip.Memory[17 * 512]);

        Assert.True(blocks.Flush());
        Assert.Equal(1, chip.Erases[2]);
        Assert.Equal(1, chip.Erases.Sum());
        Assert.Equal(16, chip.Programs);
        for (var block = 16; block < 24; block++)
        {
            Assert.Equal(Pattern(512, block), chip.Memory.AsSpan(block * 512, 512).ToArray());
        }

        // a block written as it is changes nothing: no erase
        Assert.True(blocks.WriteBlock(17, Pattern(512, 17)));
        Assert.True(blocks.Flush());
        Assert.Equal(1, chip.Erases.Sum());
    }

    [Fact]
    public void A_page_all_FF_is_left_as_the_erase_left_it_and_a_write_to_another_sector_flushes_the_one_held()
    {
        var chip = new W25qModel();
        var blocks = new W25qBlocksCore<FakeSpi>(Opened(chip));
        var half = new byte[512];
        Array.Fill(half, (byte)0xFF);
        Pattern(256, 1).CopyTo(half, 0);

        Assert.True(blocks.WriteBlock(24, half));                        // sector 3: one page of 16 not all 0xFF
        Assert.True(blocks.WriteBlock(0, Pattern(512, 0)));              // sector 0: sector 3 goes to the flash first
        Assert.Equal(1, chip.Erases[3]);
        Assert.Equal(1, chip.Programs);
        Assert.Equal(half, chip.Memory.AsSpan(24 * 512, 512).ToArray());
        Assert.Equal(0, chip.Erases[0]);
    }

    [Fact]
    public void Copies_share_what_is_held_and_two_flashes_share_the_one_buffer()
    {
        var chip = new W25qModel();
        var blocks = new W25qBlocksCore<FakeSpi>(Opened(chip));
        var copy = blocks;
        Assert.True(copy.WriteBlock(40, Pattern(512, 40)));
        var back = new byte[512];
        Assert.True(blocks.ReadBlock(40, back));
        Assert.Equal(Pattern(512, 40), back);
        Assert.True(blocks.Flush());
        Assert.Equal(Pattern(512, 40), chip.Memory.AsSpan(40 * 512, 512).ToArray());

        // a second flash: its write flushes the first's sector, to the first flash; each reads its own
        var first = new W25qModel();
        var second = new W25qModel(0x15);
        var a = new W25qBlocksCore<FakeSpi>(Opened(first));
        var b = new W25qBlocksCore<FakeSpi>(Opened(second));
        Assert.True(a.WriteBlock(1, Pattern(512, 1)));
        Assert.True(b.WriteBlock(1, Pattern(512, 2)));
        Assert.Equal(1, first.Erases[0]);
        Assert.Equal(Pattern(512, 1), first.Memory.AsSpan(512, 512).ToArray());
        Assert.True(a.ReadBlock(1, back));
        Assert.Equal(Pattern(512, 1), back);
        Assert.True(b.ReadBlock(1, back));
        Assert.Equal(Pattern(512, 2), back);
        Assert.True(a.Flush());                                          // any copy flushes what is held: b's
        Assert.Equal(Pattern(512, 2), second.Memory.AsSpan(512, 512).ToArray());
        Assert.Equal(0xFF, first.Memory[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_protected_chip_makes_the_flush_say_false_and_keeps_the_changes_for_a_later_one(bool clearsWel)
    {
        var chip = new W25qModel { ClearsWelWhenRefused = clearsWel };
        var flash = Opened(chip);
        Assert.True(flash.Protect(true));
        var blocks = new W25qBlocksCore<FakeSpi>(flash);

        Assert.True(blocks.WriteBlock(5, Pattern(512, 5)));              // in the buffer
        Assert.False(blocks.Flush());                                    // refused (WEL left set, or the read-back)
        Assert.False(blocks.WriteBlock(9, Pattern(512, 9)));             // another sector: the held one cannot go
        Assert.All(chip.Memory.AsSpan(0, 8192).ToArray(), b => Assert.Equal(0xFF, b));
        var back = new byte[512];
        Assert.True(blocks.ReadBlock(5, back));
        Assert.Equal(Pattern(512, 5), back);

        Assert.True(flash.Protect(false));
        Assert.True(blocks.Flush());
        Assert.Equal(Pattern(512, 5), chip.Memory.AsSpan(5 * 512, 512).ToArray());
    }

    [Theory]
    [InlineData(0x15, 4096u)]
    [InlineData(0x16, 8192u)]
    [InlineData(0x17, 16384u)]
    [InlineData(0x18, 32768u)]
    public void BlockCount_is_the_size_over_512_and_a_block_past_it_or_a_span_not_512_bytes_says_false(int capacity, uint count)
    {
        var chip = new W25qModel(capacity);
        var blocks = new W25qBlocksCore<FakeSpi>(Opened(chip));
        Assert.Equal(count, blocks.BlockCount);
        Assert.True(blocks.ReadBlock(count - 1, new byte[512]));
        Assert.False(blocks.ReadBlock(count, new byte[512]));
        Assert.False(blocks.WriteBlock(count, new byte[512]));
        Assert.False(blocks.ReadBlock(0, new byte[511]));
        Assert.False(blocks.WriteBlock(0, new byte[513]));
    }

    [Fact]
    public void Made_with_default_or_over_a_flash_not_open_it_has_no_blocks()
    {
        var none = default(W25qBlocksCore<FakeSpi>);
        Assert.Equal(0u, none.BlockCount);
        Assert.False(none.ReadBlock(0, new byte[512]));
        Assert.False(none.WriteBlock(0, new byte[512]));

        var chip = new W25qModel();
        var closed = new W25qBlocksCore<FakeSpi>(new W25qCore<FakeSpi>(new FakeSpi(chip)));
        Assert.Equal(0u, closed.BlockCount);
        Assert.False(closed.WriteBlock(0, new byte[512]));
        Assert.Empty(chip.Log);

        var part = default(W25qBlocks);
        Assert.Equal(0u, part.BlockCount);
        Assert.False(part.ReadBlock(0, new byte[512]));
    }

    [Fact]
    public void The_part_is_an_IBlockDevice_of_12_bytes_with_these_members_and_its_buffer_a_static_4_KB()
    {
        Assert.Equal(12, Unsafe.SizeOf<W25qBlocks>());
        Assert.Contains(typeof(IBlockDevice), typeof(W25qBlocks).GetInterfaces());
        Assert.Contains(typeof(IBlockDevice), typeof(W25qBlocksCore<>).GetInterfaces());
        Assert.Equal(
            [
                ".ctor(W25q flash)", "Flush()", "ReadBlock(UInt32 block, Span`1 data)",
                "WriteBlock(UInt32 block, ReadOnlySpan`1 data)", "get_BlockCount()",
            ],
            RadioMembers.Of(typeof(W25qBlocks)));
        Assert.Equal(4096, ((byte[])typeof(W25qBlocksCore<FakeSpi>).GetField("_buffer", Statics)!.GetValue(null)!).Length);
        Assert.Empty(typeof(W25qBlocks).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
    }

    /// <summary>A W25Q32 (4 MB) model holding the image <paramref name="image"/>, and blocks over it.</summary>
    private static (W25qModel Chip, W25qBlocksCore<FakeSpi> Blocks) Formatted(string image)
    {
        var chip = new W25qModel(0x16);
        var bytes = FatImageDevice.Load(image);
        Assert.Equal(chip.Memory.Length, bytes.Length);
        bytes.CopyTo(chip.Memory, 0);
        return (chip, new W25qBlocksCore<FakeSpi>(Opened(chip)));
    }

    private static W25qCore<FakeSpi> Opened(W25qModel chip)
    {
        var flash = new W25qCore<FakeSpi>(new FakeSpi(chip));
        Assert.True(flash.Open());
        return flash;
    }

    private static byte[] ReadAll<TDevice>(ref Fat<TDevice> disk, string path) where TDevice : struct, IBlockDevice
    {
        Assert.True(disk.Open(path, out var file), $"{path}: {disk.Error}");
        var bytes = new byte[file.Size];
        Assert.Equal(bytes.Length, disk.Read(ref file, bytes));
        return bytes;
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i + seed) % 251))];
}
