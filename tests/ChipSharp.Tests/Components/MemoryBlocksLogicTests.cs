using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Mb85rsBlocks, Eeprom25Blocks and At24cBlocks on .NET: their logic, MemoryBlocks, over the
/// drivers' own logic and the test project's models of the chips (<see cref="Mb85rsModel"/>, <see cref="Eeprom25Model"/>)
/// and over a memory of the test's own. Fat finds no volume on a new chip, formats it FAT12, writes files that read back
/// after a remount, the chip's bytes whole by <see cref="FatImageView"/>'s own reading; on the EEPROM only the bytes
/// that changed are written, a page at a time, and a block written as it is costs no write; block n is the memory's
/// bytes from n * 512; nothing past the end, a span that is not 512 bytes, or a memory that fails. And the parts: their
/// sizes and members, made with default they have no blocks.
/// </summary>
public sealed class MemoryBlocksLogicTests
{
    [Fact]
    public void Fat_formats_an_MB85RS256_FRAM_writes_files_and_they_read_back_after_a_remount_the_FRAM_whole()
    {
        var chip = new Mb85rsModel(32768);
        var fram = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), 32768);
        Assert.True(fram.Open());
        var blocks = new MemoryBlocks<Mb85rsCore<FakeSpi>>(fram, compare: false);
        Assert.Equal(64u, blocks.BlockCount);
        var disk = new Fat<MemoryBlocks<Mb85rsCore<FakeSpi>>>(blocks, new byte[512]);

        Assert.False(disk.Mount());                                           // a new chip: zeros
        Assert.Equal(FatError.NoFileSystem, disk.Error);
        Assert.True(disk.Format(), disk.Error.ToString());
        Assert.Equal((FatType.Fat12, 61u, 512u), (disk.Type, disk.Clusters, disk.ClusterBytes));

        var data = FatImageTests.Pattern(20_000, 7);
        Assert.True(disk.CreateDirectory("DATA"));
        Assert.True(disk.Create("DATA/BIG.BIN", out var big));
        Assert.Equal(data.Length, disk.Write(ref big, data));
        Assert.True(disk.Close(ref big));
        for (int line = 0; line < 30; line++)
        {
            Assert.True(disk.Append("LOG.TXT", out var log));
            Assert.Equal(7, disk.Write(ref log, "line\r\n\0"u8[..7]));
            Assert.True(disk.Close(ref log));
        }

        // the chip's bytes, read by FatImageView's own parser: nothing held anywhere else
        var view = new FatImageView(chip.Memory.ToArray());
        Assert.Empty(view.Problems());
        Assert.Equal(data, view.Read("DATA/BIG.BIN"));
        Assert.Equal(30 * 7, view.Read("LOG.TXT").Length);

        // a new volume, over new blocks over the same chip
        var again = new Fat<MemoryBlocks<Mb85rsCore<FakeSpi>>>(new MemoryBlocks<Mb85rsCore<FakeSpi>>(fram, compare: false),
            new byte[512]);
        Assert.True(again.Mount());
        Assert.True(again.Open("DATA/BIG.BIN", out var file));
        var back = new byte[data.Length];
        Assert.Equal(data.Length, again.Read(ref file, back));
        Assert.Equal(data, back);
        Assert.Equal(61u - 1 - 40 - 1, again.FreeClusters());

        // a block is the FRAM's 512 bytes from its number * 512, written whole, 128 bytes a transfer
        chip.Log.Clear();
        var block = FatImageTests.Pattern(512, 1);
        Assert.True(blocks.WriteBlock(63, block));
        Assert.Equal(block, chip.Memory.AsSpan(63 * 512, 512).ToArray());
        Assert.Equal(12, chip.Log.Count);                                     // 4 times WREN, RDSR, WRITE
        Assert.Equal("027E00/131", chip.Log[2]);
    }

    [Fact]
    public void On_a_25LC256_EEPROM_only_the_bytes_that_changed_are_written_a_page_each_and_a_block_as_it_is_not_at_all()
    {
        var chip = new Eeprom25Model(32768, 64) { BusyReads = 1 };
        chip.Memory.AsSpan().Fill(0xFF);                                      // as it comes: all ones
        var eeprom = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), 32768, 64);
        Assert.True(eeprom.Open());
        var blocks = new MemoryBlocks<Eeprom25Core<FakeSpi>>(eeprom, compare: true);
        var disk = new Fat<MemoryBlocks<Eeprom25Core<FakeSpi>>>(blocks, new byte[512]);
        Assert.False(disk.Mount());
        Assert.Equal(FatError.NoFileSystem, disk.Error);

        // the format: the FAT's block, the root's and the boot sector, every byte of each changed from 0xFF
        Assert.True(disk.Format());
        Assert.Equal(24, chip.Cycles.Count);
        Assert.All(chip.Cycles, cycle => Assert.Equal(64, cycle.Count));

        // a file of 10 bytes: its directory entry made (the root's first page: its bytes 0 to 25, name to time), the
        // FAT's entry (cluster 2's: bytes 3 and 4), its data block (cluster 2, block 3: all 8 pages, 10 bytes and the
        // zeros after them over 0xFF), then its entry's cluster and size (bytes 26 and 28, 2 and 10, the bytes between)
        chip.Cycles.Clear();
        Assert.True(disk.Create("A.TXT", out var file));
        Assert.Equal(10, disk.Write(ref file, FatImageTests.Pattern(10, 3)));
        Assert.True(disk.Close(ref file));
        Assert.Equal(
            [(1024, 26), (512 + 3, 2), (1536, 64), (1600, 64), (1664, 64), (1728, 64), (1792, 64), (1856, 64), (1920, 64),
             (1984, 64), (1024 + 26, 3)],
            chip.Cycles);

        // the file opened and the same bytes written over it: its block and its entry are as they were, nothing written
        chip.Cycles.Clear();
        Assert.True(disk.Open("A.TXT", out file));
        Assert.Equal(10, disk.Write(ref file, FatImageTests.Pattern(10, 3)));
        Assert.True(disk.Close(ref file));
        Assert.Empty(chip.Cycles);

        // a block written as it is: read, compared, not written; two bytes either side of a page's end: two pages
        var block = chip.Memory.AsSpan(20 * 512, 512).ToArray();
        Assert.True(blocks.WriteBlock(20, block));
        Assert.Empty(chip.Cycles);
        block[63] ^= 1;
        block[64] ^= 1;
        Assert.True(blocks.WriteBlock(20, block));
        Assert.Equal([(20 * 512 + 63, 1), (20 * 512 + 64, 1)], chip.Cycles);
        Assert.Equal(block, chip.Memory.AsSpan(20 * 512, 512).ToArray());

        var view = new FatImageView(chip.Memory.ToArray());
        Assert.Empty(view.Problems());
        Assert.Equal(FatImageTests.Pattern(10, 3), view.Read("A.TXT"));
    }

    [Theory]
    [InlineData(0, 0u)]
    [InlineData(511, 0u)]
    [InlineData(512, 1u)]
    [InlineData(1000, 1u)]
    [InlineData(2048, 4u)]
    [InlineData(2 << 20, 4096u)]
    public void Block_n_is_the_memorys_bytes_from_n_times_512_as_many_as_fit_whole(int size, uint count)
    {
        var memory = new ByteMemory(size);
        var blocks = new MemoryBlocks<FakeMemory>(new FakeMemory(memory), compare: false);
        Assert.Equal(count, blocks.BlockCount);
        if (count == 0)
        {
            Assert.False(blocks.ReadBlock(0, new byte[512]));
            Assert.False(blocks.WriteBlock(0, new byte[512]));
            Assert.Equal(0, memory.Calls);
            return;
        }

        var block = FatImageTests.Pattern(512, (int)count);
        Assert.True(blocks.WriteBlock(count - 1, block));
        Assert.Equal(block, memory.Bytes.AsSpan((int)(count - 1) * 512, 512).ToArray());
        var back = new byte[512];
        Assert.True(blocks.ReadBlock(count - 1, back));
        Assert.Equal(block, back);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_block_past_the_end_a_span_not_512_bytes_long_or_a_memory_that_fails_says_false(bool compare)
    {
        var memory = new ByteMemory(4096);
        var blocks = new MemoryBlocks<FakeMemory>(new FakeMemory(memory), compare);

        Assert.False(blocks.ReadBlock(8, new byte[512]));
        Assert.False(blocks.WriteBlock(8, new byte[512]));
        Assert.False(blocks.ReadBlock(0, new byte[511]));
        Assert.False(blocks.WriteBlock(0, new byte[513]));
        Assert.Equal(0, memory.Calls);

        memory.FailReads = true;
        Assert.False(blocks.ReadBlock(1, new byte[512]));
        Assert.Equal(!compare, blocks.WriteBlock(1, new byte[512]));         // with compare, the write reads first
        memory.FailReads = false;
        memory.FailWrites = true;
        Assert.False(blocks.WriteBlock(2, FatImageTests.Pattern(512, 2)));
        Assert.True(blocks.WriteBlock(2, new byte[512]) == compare);          // as it is: with compare, nothing to write
    }

    [Fact]
    public void The_parts_are_small_structs_of_the_logic_and_made_with_default_have_no_blocks()
    {
        Assert.Equal(16, Unsafe.SizeOf<Mb85rsBlocks>());
        Assert.Equal(16, Unsafe.SizeOf<Eeprom25Blocks>());
        Assert.Equal(5, Unsafe.SizeOf<At24cBlocks>());
        foreach (var type in new[] { typeof(Mb85rsBlocks), typeof(Eeprom25Blocks), typeof(At24cBlocks) })
        {
            Assert.True(type.IsValueType);
            Assert.Contains(typeof(IBlockDevice), type.GetInterfaces());
        }

        Assert.Contains(typeof(IByteMemory), typeof(At24c).GetInterfaces());
        Assert.Contains(typeof(IByteMemory), typeof(Mb85rsCore<FakeSpi>).GetInterfaces());
        Assert.Contains(typeof(IByteMemory), typeof(Eeprom25Core<FakeSpi>).GetInterfaces());

        var none = default(Mb85rsBlocks);
        Assert.Equal(0u, none.BlockCount);
        Assert.False(none.ReadBlock(0, new byte[512]));
        var nothing = default(Eeprom25Blocks);
        Assert.Equal(0u, nothing.BlockCount);
        Assert.False(nothing.WriteBlock(0, new byte[512]));
        var empty = default(At24cBlocks);
        Assert.Equal(0u, empty.BlockCount);
        Assert.False(empty.ReadBlock(0, new byte[512]));

        // an At24c is made with no call of the hardware; its blocks read through I2c, which runs on a chip only
        var eeprom = new At24cBlocks(new At24c(bus: 0, address: 0x50, size: 32768));
        Assert.Equal(64u, eeprom.BlockCount);
        var error = Assert.Throws<PlatformNotSupportedException>(() => eeprom.ReadBlock(0, new byte[512]));
        Assert.Contains("runs on a chip, not on .NET", error.Message, StringComparison.Ordinal);
    }
}

/// <summary>A memory of the test's own, for <see cref="MemoryBlocksLogicTests"/>: bytes, the calls made, failures to make.</summary>
internal sealed class ByteMemory(int size)
{
    public byte[] Bytes { get; } = new byte[size];

    public int Calls { get; set; }

    public bool FailReads { get; set; }

    public bool FailWrites { get; set; }
}

/// <summary>The <see cref="IByteMemory"/> MemoryBlocks runs over on .NET: a struct over a <see cref="ByteMemory"/>.</summary>
internal readonly struct FakeMemory(ByteMemory memory) : IByteMemory
{
    public int Size => memory.Bytes.Length;

    public bool Read(int address, Span<byte> data)
    {
        memory.Calls++;
        if (memory.FailReads || address < 0 || data.Length == 0 || data.Length > Size - address)
        {
            return false;
        }

        memory.Bytes.AsSpan(address, data.Length).CopyTo(data);
        return true;
    }

    public bool Write(int address, ReadOnlySpan<byte> data)
    {
        memory.Calls++;
        if (memory.FailWrites || address < 0 || data.Length == 0 || data.Length > Size - address)
        {
            return false;
        }

        data.CopyTo(memory.Bytes.AsSpan(address));
        return true;
    }
}
