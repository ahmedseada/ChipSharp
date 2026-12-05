using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' W25q on .NET: its logic, W25qCore, over a model of a Winbond W25Q (<see cref="W25qModel"/>, which
/// decodes each instruction as the W25Q16JV to W25Q128JV datasheets have them). The JEDEC ID of each size, no chip, a
/// busy chip; Read Data and Fast Read at any address and length, 256 bytes a transfer; Page Program split at the pages;
/// each erase and the bound of its wait (tSE, tBE1, tBE2, tCE as the datasheets' maxima); Write Enable before each and WEL
/// checked after, with Write Disable for one the protection refused; the status registers, the one-time bits never set;
/// protection on and off; power-down. And the part itself: its size and members, made with default it finds no chip,
/// made with pins it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class W25qLogicTests
{
    [Theory]
    [InlineData(0xEF4015, 2 << 20)]                     // W25Q16JV-IQ
    [InlineData(0xEF4016, 4 << 20)]                     // W25Q32JV-IQ
    [InlineData(0xEF4017, 8 << 20)]                     // W25Q64JV-IQ
    [InlineData(0xEF4018, 16 << 20)]                    // W25Q128JV-IQ
    [InlineData(0xEF7018, 16 << 20)]                    // W25Q128JV-IM
    [InlineData(0xC84016, 4 << 20)]                     // another maker's, of 4 MB
    [InlineData(0xEF4014, 0)]                           // 1 MB: below the range
    [InlineData(0xEF4019, 0)]                           // 32 MB: 4-byte addresses, out of scope
    [InlineData(0xFFFFFF, 0)]                           // no chip, the bus high
    [InlineData(0x000000, 0)]                           // no chip, the bus low
    [InlineData(0xFF4016, 0)]
    public void SizeOf_is_two_to_the_capacity_byte_for_0x15_to_0x18_and_0_for_no_chip(int jedecId, int size)
    {
        Assert.Equal(size, W25q.SizeOf(jedecId));
    }

    [Theory]
    [InlineData(0x15)]
    [InlineData(0x16)]
    [InlineData(0x17)]
    [InlineData(0x18)]
    public void Open_releases_power_down_waits_tRES1_and_reads_the_JEDEC_ID_of_each_size(int capacity)
    {
        var chip = new W25qModel(capacity);
        var flash = new W25qCore<FakeSpi>(new FakeSpi(chip));

        Assert.True(flash.Open());

        Assert.Equal(0xEF4000 | capacity, flash.JedecId);
        Assert.Equal(1 << capacity, flash.Size);
        Assert.Equal(["AB/1", "9F000000/4"], chip.Log);
        Assert.Equal(3, chip.Waited);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_nothing_is_sent_before_or_after_it(int level)
    {
        var chip = new W25qModel { Absent = (byte)level };
        var flash = new W25qCore<FakeSpi>(new FakeSpi(chip));

        Everything_says_false(ref flash);
        Assert.Empty(chip.Log);

        Assert.False(flash.Open());
        Assert.Equal(0, flash.JedecId);
        Assert.Equal(0, flash.Size);
        chip.Log.Clear();
        Everything_says_false(ref flash);
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void A_chip_still_busy_ignores_the_JEDEC_ID_and_Open_says_false_until_it_is_done()
    {
        var chip = new W25qModel { Stuck = true };
        var flash = new W25qCore<FakeSpi>(new FakeSpi(chip));
        Assert.False(flash.Open());

        chip.Stuck = false;
        Assert.True(flash.Open());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0x1F0, 1000)]
    [InlineData(0x3FFF00, 256)]
    [InlineData((4 << 20) - 1, 1)]
    [InlineData(0x12345, 4096)]
    public void Read_and_FastRead_give_the_bytes_at_any_address_and_length_256_a_transfer(int address, int length)
    {
        var (chip, flash) = Opened();
        new Random(address).NextBytes(chip.Memory);
        var expected = chip.Memory.AsSpan(address, length).ToArray();

        var data = new byte[length];
        Assert.True(flash.Read(address, data));
        Assert.Equal(expected, data);
        var reads = chip.Log.ToList();

        chip.Log.Clear();
        Array.Clear(data);
        Assert.True(flash.FastRead(address, data));
        Assert.Equal(expected, data);

        // each transfer the instruction, the 3-byte address (high first), Fast Read's dummy byte, then 256 bytes at most
        var transfers = (length + 255) / 256;
        Assert.Equal(transfers, reads.Count);
        Assert.Equal(transfers, chip.Log.Count);
        for (var i = 0; i < transfers; i++)
        {
            var at = address + 256 * i;
            var count = Math.Min(256, length - 256 * i);
            Assert.Equal($"03{at:X6}/{4 + count}", reads[i]);
            Assert.Equal($"0B{at:X6}/{5 + count}", chip.Log[i]);
        }
    }

    [Fact]
    public void A_read_past_the_end_empty_or_at_a_negative_address_says_false_and_sends_nothing()
    {
        var (chip, flash) = Opened();
        Assert.False(flash.Read(4 << 20, new byte[1]));
        Assert.False(flash.Read((4 << 20) - 1, new byte[2]));
        Assert.False(flash.FastRead(-1, new byte[1]));
        Assert.False(flash.Read(0, []));
        Assert.False(flash.Program((4 << 20) - 255, new byte[256]));
        Assert.False(flash.EraseSector(4 << 20));
        Assert.False(flash.EraseBlock64(-4096));
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void Program_splits_at_the_256_byte_pages_each_after_Write_Enable_and_waited_for()
    {
        var (chip, flash) = Opened();
        var data = Pattern(600, 7);

        Assert.True(flash.Program(0x10F0, data));

        // the chip wraps a page past its end: unsplit, the bytes would land at the page's start
        Assert.Equal(data, chip.Memory.AsSpan(0x10F0, 600).ToArray());
        Assert.All(chip.Memory.AsSpan(0, 0x10F0).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.All(chip.Memory.AsSpan(0x10F0 + 600).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(4, chip.Programs);
        Assert.Equal(["0010F0/20", "001100/260", "001200/260", "001300/76"],
            chip.Log.Where(l => l.StartsWith("02", StringComparison.Ordinal)).Select(l => l[2..]));

        // before each: Write Enable, then Status Register-1 (WEL set, BUSY clear); after: status until BUSY clears
        Assert.Equal(["06/1", "0500/2", "020010F0/20", "0500/2", "0500/2", "0500/2", "06/1"], chip.Log.Take(7));
        Assert.False(chip.WriteEnabled);
        Assert.Equal(2 * 4 * 100, chip.Waited);         // two status reads busy a page, 100 us apart
    }

    [Fact]
    public void Program_turns_bits_from_1_to_0_only_as_the_chip_does_so_erase_first()
    {
        var (chip, flash) = Opened();
        Assert.True(flash.Program(0x2000, [0xF0, 0x0F]));
        Assert.True(flash.Program(0x2000, [0x3C, 0x3C]));
        Assert.Equal([0x30, 0x0C], chip.Memory[0x2000..0x2002]);

        Assert.True(flash.EraseSector(0x2001));
        Assert.True(flash.Program(0x2000, [0x3C, 0x3C]));
        Assert.Equal([0x3C, 0x3C], chip.Memory[0x2000..0x2002]);
    }

    [Theory]
    [InlineData(0x20, 4096, 400)]                       // tSE
    [InlineData(0x52, 32768, 1600)]                     // tBE1
    [InlineData(0xD8, 65536, 2000)]                     // tBE2
    public void Each_erase_clears_the_sector_or_block_that_holds_the_address_and_waits_at_most_its_bound(int instruction,
        int size, int milliseconds)
    {
        var (chip, flash) = Opened();
        Array.Clear(chip.Memory);
        var address = 3 * size + size / 2 + 5;

        Assert.True(Erase(ref flash, instruction, address));
        Assert.All(chip.Memory.AsSpan(3 * size, size).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(0, chip.Memory[3 * size - 1]);
        Assert.Equal(0, chip.Memory[4 * size]);
        Assert.Contains($"{instruction:X2}{address:X6}/4", chip.Log);

        // a chip that never finishes: false once the datasheet's maximum has passed, in steps of 1 ms
        chip.BusyReads = int.MaxValue;
        chip.Waited = 0;
        Assert.False(Erase(ref flash, instruction, address));
        Assert.Equal(milliseconds * 1000L, chip.Waited);
    }

    [Theory]
    [InlineData(0x15, 25)]
    [InlineData(0x16, 50)]
    [InlineData(0x17, 100)]
    [InlineData(0x18, 200)]
    public void EraseChip_clears_it_all_and_waits_at_most_tCE_25_s_for_each_2_MB(int capacity, int seconds)
    {
        var (chip, flash) = Opened(capacity);
        Array.Clear(chip.Memory);
        Assert.True(flash.EraseChip());
        Assert.All(chip.Memory, b => Assert.Equal(0xFF, b));
        Assert.Contains("C7/1", chip.Log);

        chip.BusyReads = int.MaxValue;
        chip.Waited = 0;
        Assert.False(flash.EraseChip());
        Assert.Equal(seconds * 1_000_000L, chip.Waited);
    }

    [Fact]
    public void A_program_that_never_finishes_says_false_after_tPP_3_ms()
    {
        var (chip, flash) = Opened();
        chip.BusyReads = int.MaxValue;
        Assert.False(flash.Program(0, [1, 2, 3]));
        Assert.Equal(3000, chip.Waited);
        Assert.True(flash.IsBusy());
    }

    [Fact]
    public void Protect_sets_BP_111_or_000_clearing_CMP_TB_and_SEC_and_keeping_SRP()
    {
        var (chip, flash) = Opened();
        chip.Status1 = 0x80 | 0x20 | 0x04;              // SRP, TB, BP0
        chip.Status2 = 0x40 | 0x02;                     // CMP, QE

        Assert.True(flash.Protect(true));
        Assert.Equal(0x80 | 0x1C, chip.Status1);
        Assert.Equal(0x02, chip.Status2);
        Assert.True(chip.AllProtected);
        Assert.Contains("3102/2", chip.Log);            // CMP off first
        Assert.Contains("019C/2", chip.Log);

        chip.Log.Clear();
        Assert.True(flash.Protect(true));                // already so: nothing written
        Assert.DoesNotContain(chip.Log, l => l.StartsWith("06", StringComparison.Ordinal));

        Assert.True(flash.Protect(false));
        Assert.Equal(0x80, chip.Status1);
        Assert.False(chip.AllProtected);
    }

    [Fact]
    public void A_program_or_erase_the_protection_refuses_says_false_and_Write_Disable_clears_WEL()
    {
        var (chip, flash) = Opened();
        Assert.True(flash.Protect(true));
        chip.Log.Clear();

        Assert.False(flash.Program(0x100, [0x00]));
        Assert.False(flash.EraseSector(0));
        Assert.False(flash.EraseChip());
        Assert.Equal(0xFF, chip.Memory[0x100]);
        Assert.Equal(3, chip.Log.Count(l => l == "04/1"));
        Assert.False(chip.WriteEnabled);

        // a chip that cleared WEL for a refused one looks like one that ran it: W25qBlocks reads back for that
        chip.ClearsWelWhenRefused = true;
        Assert.True(flash.Program(0x100, [0x00]));
        Assert.Equal(0xFF, chip.Memory[0x100]);

        Assert.True(flash.Protect(false));
        Assert.True(flash.Program(0x100, [0x00]));
        Assert.Equal(0x00, chip.Memory[0x100]);
    }

    [Fact]
    public void The_status_registers_read_and_write_with_their_instructions_and_the_written_bits_read_back()
    {
        var (chip, flash) = Opened();
        chip.Status3 = 0x60;
        Assert.Equal(0x00, flash.ReadStatus(1));
        Assert.Equal(0x02, flash.ReadStatus(2));
        Assert.Equal(0x60, flash.ReadStatus(3));
        Assert.Equal(-1, flash.ReadStatus(0));
        Assert.Equal(-1, flash.ReadStatus(4));
        Assert.Equal(["0500/2", "3500/2", "1500/2"], chip.Log);

        chip.Log.Clear();
        Assert.True(flash.WriteStatus(3, 0x04));         // WPS, DRV 100 %
        Assert.Equal(0x04, chip.Status3);
        Assert.Equal(["06/1", "0500/2", "1104/2", "0500/2", "0500/2", "0500/2", "1500/2"], chip.Log);
        Assert.True(flash.WriteStatus(2, 0x40));         // CMP (QE stays at 1: not compared)
        Assert.Equal(0x42, chip.Status2);
        Assert.True(flash.WriteStatus(1, 0xFF));         // WEL and BUSY only say
        Assert.Equal(0xFC, chip.Status1);
        Assert.False(flash.WriteStatus(4, 0));
    }

    [Theory]
    [InlineData(0x08)]                                  // LB1
    [InlineData(0x10)]                                  // LB2
    [InlineData(0x20)]                                  // LB3
    [InlineData(0x01)]                                  // SRL
    public void WriteStatus_never_sets_the_one_time_LB_bits_or_SRL_but_writes_them_back_as_they_are(int bit)
    {
        var (chip, flash) = Opened();
        chip.Log.Clear();
        Assert.False(flash.WriteStatus(2, 0x02 | bit));
        Assert.Equal(["3500/2"], chip.Log);              // read, and refused: nothing written
        Assert.Equal(0x02, chip.Status2);

        // already set (as the chip came): a read-modify-write of the register keeps it
        chip.Status2 = 0x02 | (bit & 0x38);
        if (bit != 0x01)
        {
            Assert.True(flash.WriteStatus(2, flash.ReadStatus(2) | 0x40));
            Assert.Equal(0x42 | bit, chip.Status2);
        }
    }

    [Fact]
    public void With_SRP_and_WP_low_the_registers_are_locked_and_WriteStatus_says_false()
    {
        var (chip, flash) = Opened();
        chip.Status1 = 0x80;
        chip.WriteProtectLow = true;
        Assert.False(flash.WriteStatus(1, 0x9C));
        Assert.False(flash.Protect(true));
        Assert.Equal(0x80, chip.Status1);
        Assert.False(chip.WriteEnabled);                 // Write Disable after the write that did not run

        chip.WriteProtectLow = false;
        Assert.True(flash.Protect(true));
    }

    [Fact]
    public void Sleep_powers_the_chip_down_and_the_flash_says_false_until_Open_wakes_it()
    {
        var (chip, flash) = Opened();
        flash.Sleep();
        Assert.True(chip.PoweredDown);
        Assert.Equal(3, chip.Waited);                    // tDP
        Assert.Equal(0, flash.JedecId);
        chip.Log.Clear();
        Everything_says_false(ref flash);
        flash.Sleep();
        Assert.Empty(chip.Log);

        Assert.True(flash.Open());
        Assert.False(chip.PoweredDown);
        Assert.True(flash.Read(0, new byte[4]));
    }

    [Fact]
    public void IsBusy_reads_BUSY_in_Status_Register_1()
    {
        var (chip, flash) = Opened();
        Assert.False(flash.IsBusy());
        chip.Stuck = true;
        Assert.True(flash.IsBusy());
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_these_members()
    {
        Assert.Equal(8, Unsafe.SizeOf<W25q>());
        Assert.Equal(256, W25q.PageSize);
        Assert.Equal(4096, W25q.SectorSize);
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs)", "EraseBlock32(Int32 address)", "EraseBlock64(Int32 address)", "EraseChip()",
                "EraseSector(Int32 address)", "FastRead(Int32 address, Span`1 data)", "IsBusy()", "Open()",
                "Program(Int32 address, ReadOnlySpan`1 data)", "Protect(Boolean on)", "Read(Int32 address, Span`1 data)",
                "ReadStatus(Int32 register)", "SizeOf(Int32 jedecId)", "Sleep()", "WriteStatus(Int32 register, Int32 value)",
                "get_JedecId()", "get_Size()",
            ],
            RadioMembers.Of(typeof(W25q)));
        var core = typeof(W25qCore<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(W25q);
        Assert.False(none.Open());                       // zeros back: no hardware reached
        Assert.False(none.Read(0, new byte[1]));
        Assert.Equal(0, none.Size);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new W25q(bus: 0, cs: 17));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    private static void Everything_says_false(ref W25qCore<FakeSpi> flash)
    {
        Assert.False(flash.Read(0, new byte[1]));
        Assert.False(flash.FastRead(0, new byte[1]));
        Assert.False(flash.Program(0, [0]));
        Assert.False(flash.EraseSector(0));
        Assert.False(flash.EraseBlock32(0));
        Assert.False(flash.EraseBlock64(0));
        Assert.False(flash.EraseChip());
        Assert.False(flash.IsBusy());
        Assert.Equal(-1, flash.ReadStatus(1));
        Assert.False(flash.WriteStatus(1, 0));
        Assert.False(flash.Protect(true));
    }

    private static bool Erase(ref W25qCore<FakeSpi> flash, int instruction, int address) => instruction switch
    {
        0x20 => flash.EraseSector(address),
        0x52 => flash.EraseBlock32(address),
        _ => flash.EraseBlock64(address),
    };

    private static (W25qModel Chip, W25qCore<FakeSpi> Flash) Opened(int capacity = 0x16)
    {
        var chip = new W25qModel(capacity);
        var flash = new W25qCore<FakeSpi>(new FakeSpi(chip));
        Assert.True(flash.Open());
        chip.Log.Clear();
        chip.Waited = 0;
        return (chip, flash);
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i + seed) % 251))];
}
