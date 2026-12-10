using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' StorageBlocks on .NET: its logic, StorageBlocksCore, over a model of a storage area
/// (<see cref="StorageAreaModel"/>). The volume is the area's last blocks before Settings' two units, so both work
/// together; Fat mounts an mkfs.fat volume put there and reads each file to the byte, or formats one there (FAT12 on the
/// Blue Pill's 55 KB, a Pico's 2 MB, the nRF52840's words); files written read back after the flush and a remount; the blocks of one 4 KB unit cost one erase; an area of 128 KB erase units or an EEPROM has no
/// blocks.
/// </summary>
public sealed class StorageBlocksLogicTests
{
    private const BindingFlags Statics = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly JsonElement[] Images = [.. JsonDocument.Parse(
        File.ReadAllText(Path.Combine(FatImageDevice.Folder, "manifest.json"))).RootElement.GetProperty("images").EnumerateArray()];

    public StorageBlocksLogicTests()
    {
        // the buffer and what it holds are static, one set for FakeArea: each test starts with nothing held
        typeof(StorageBlocksCore<FakeArea>).GetField("_unit", Statics)!.SetValue(null, -1);
        typeof(StorageBlocksCore<FakeArea>).GetField("_dirty", Statics)!.SetValue(null, false);
    }

    [Fact]
    public void The_volume_is_the_areas_last_blocks_before_Settings_units_and_both_work_together()
    {
        var model = new StorageAreaModel(64 * 1024, 4096, 1);
        var area = new FakeArea(model);
        var blocks = new StorageBlocksCore<FakeArea>(area, 16);
        var settings = new SettingsCore<FakeArea>(area);

        Assert.Equal(16u, blocks.BlockCount);
        var block = Enumerable.Range(0, 512).Select(i => (byte)i).ToArray();
        for (var i = 0u; i < 16; i++)
        {
            Assert.True(blocks.WriteBlock(i, block));
        }

        Assert.True(blocks.Flush());
        Assert.True(settings.SetInt(1, 5));
        // the volume's 8 KB end where Settings' 8 KB begin
        var end = 64 * 1024 - settings.Bytes;
        Assert.Equal(block, model.Memory[(end - 512)..end]);
        Assert.Equal(block, model.Memory[(end - 16 * 512)..(end - 15 * 512)]);
        Assert.Equal(5, settings.GetInt(1));
        var back = new byte[512];
        Assert.True(blocks.ReadBlock(15, back));
        Assert.Equal(block, back);
    }

    [Fact]
    public void The_blocks_of_one_unit_cost_one_erase_and_read_back_before_the_flush()
    {
        var model = new StorageAreaModel(64 * 1024, 4096, 1);
        var blocks = new StorageBlocksCore<FakeArea>(new FakeArea(model), 32);
        var data = Enumerable.Range(0, 512).Select(i => (byte)(i * 3)).ToArray();

        for (var i = 0u; i < 8; i++)
        {
            Assert.True(blocks.WriteBlock(i, data));
        }

        var back = new byte[512];
        Assert.True(blocks.ReadBlock(3, back));
        Assert.Equal(data, back);
        Assert.Equal(0, model.Erases);
        Assert.True(blocks.Flush());
        Assert.Equal(1, model.Erases);
        Assert.True(blocks.Flush()); // nothing more to write
        Assert.Equal(1, model.Erases);
    }

    [Fact]
    public void Fat_mounts_an_mkfs_fat_volume_in_the_area_reads_its_files_and_writes_new_ones()
    {
        var image = FatImageDevice.Load("fat16-frag.img");
        var model = new StorageAreaModel(image.Length + 64 * 1024, 4096, 1);
        var area = new FakeArea(model);
        var blocks = new StorageBlocksCore<FakeArea>(area, (uint)(image.Length / 512));
        Assert.Equal((uint)(image.Length / 512), blocks.BlockCount);
        var end = model.Memory.Length - new SettingsCore<FakeArea>(area).Bytes;
        image.CopyTo(model.Memory, end - image.Length);

        var disk = new Fat<StorageBlocksCore<FakeArea>>(blocks, new byte[512]);
        Assert.True(disk.Mount(), disk.Error.ToString());
        var info = Images.Single(i => i.GetProperty("file").GetString() == "fat16-frag.img");
        foreach (var file in info.GetProperty("files").EnumerateArray().Where(f => !f.GetProperty("is_dir").GetBoolean()))
        {
            var path = FatImageTests.ShortPath(file);
            Assert.Equal(file.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(ReadAll(ref disk, path))));
        }

        var data = Enumerable.Range(0, 10_000).Select(i => (byte)(i * 7)).ToArray();
        Assert.True(disk.Create("NEW.BIN", out var created));
        Assert.Equal(data.Length, disk.Write(ref created, data));
        Assert.True(disk.Close(ref created));
        Assert.True(blocks.Flush());

        var again = new Fat<StorageBlocksCore<FakeArea>>(new StorageBlocksCore<FakeArea>(area, blocks.BlockCount), new byte[512]);
        Assert.True(again.Mount());
        Assert.Equal(data, ReadAll(ref again, "NEW.BIN"));
    }

    [Theory]
    [InlineData(55 * 1024, 1024, 2, 100u)]        // the Blue Pill's area after a 9 KB program: FAT12, 1 KB pages
    [InlineData(2036 * 1024, 4096, 1, 4000u)]     // a Pico's: FAT12 in about 2 MB, 4 KB sectors
    [InlineData(812 * 1024, 4096, 4, 1600u)]      // the nRF52840's: 4-byte words
    public void Fat_formats_a_volume_in_the_area_writes_files_and_reads_them_back_after_a_remount(int size, int erase,
        int write, uint count)
    {
        var model = new StorageAreaModel(size, erase, write);
        var area = new FakeArea(model);
        var blocks = new StorageBlocksCore<FakeArea>(area, count);
        Assert.Equal(count, blocks.BlockCount);
        var settings = new SettingsCore<FakeArea>(area);
        Assert.True(settings.SetInt(1, 42));

        var disk = new Fat<StorageBlocksCore<FakeArea>>(blocks, new byte[512]);
        Assert.True(disk.Format(), disk.Error.ToString());
        Assert.Equal(FatType.Fat12, disk.Type);
        var data = Enumerable.Range(0, 3000).Select(i => (byte)(i * 13)).ToArray();
        Assert.True(disk.Create("LOG.BIN", out var file));
        Assert.Equal(data.Length, disk.Write(ref file, data));
        Assert.True(disk.Close(ref file));
        Assert.True(disk.Append("NOTE.TXT", out var note));
        Assert.Equal(5, disk.Write(ref note, "hello"u8));
        Assert.True(disk.Close(ref note));
        Assert.True(blocks.Flush());

        var again = new Fat<StorageBlocksCore<FakeArea>>(new StorageBlocksCore<FakeArea>(area, count), new byte[512]);
        Assert.True(again.Mount(), again.Error.ToString());
        Assert.Equal(data, ReadAll(ref again, "LOG.BIN"));
        Assert.Equal("hello"u8.ToArray(), ReadAll(ref again, "NOTE.TXT"));
        // Settings' units, after the volume, untouched
        Assert.Equal(42, settings.GetInt(1));
    }

    [Theory]
    [InlineData(1024 * 1024, 128 * 1024, 32)] // the STM32H743's sectors: no buffer that big
    [InlineData(1024, 1, 1)]                   // an EEPROM
    [InlineData(64 * 1024, 4096, 1)]           // more blocks than the area has
    public void An_area_without_room_or_with_units_too_big_or_too_small_has_no_blocks(int size, int erase, int write)
    {
        var blocks = new StorageBlocksCore<FakeArea>(new FakeArea(new StorageAreaModel(size, erase, write)), 200);

        Assert.Equal(0u, blocks.BlockCount);
        Assert.False(blocks.ReadBlock(0, new byte[512]));
    }

    private static byte[] ReadAll<TDevice>(ref Fat<TDevice> disk, string path) where TDevice : struct, IBlockDevice
    {
        Assert.True(disk.Open(path, out var file), $"{path}: {disk.Error}");
        var bytes = new byte[file.Size];
        Assert.Equal(bytes.Length, disk.Read(ref file, bytes));
        return bytes;
    }
}
