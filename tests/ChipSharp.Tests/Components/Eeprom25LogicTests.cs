using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Eeprom25 on .NET: its logic, Eeprom25Core, over a model of a 25-series SPI EEPROM
/// (<see cref="Eeprom25Model"/>, which decodes each transfer as Microchip's 25LC080C to 25LC256 datasheet has it: WREN,
/// WRDI, RDSR, READ and WRITE, WEL and WIP, pages that wrap, the block protection, the write cycle; the address of one
/// byte, of one byte with A8 in the instruction, two or three). The default pages; the sizes and pages it takes; Open
/// sets and clears WEL and reads it, no chip, a busy chip; reads at any address and length, 128 bytes a transfer; writes
/// split at the pages, each after WREN and a status read, waited for on WIP and read back; a page given larger than the
/// chip's, which the read-back catches; a protected block, WRDI after it; a chip that stays busy; nothing before Open or
/// outside the memory. And the part itself: its size and members, made with default it finds no chip, made with pins it
/// reaches ChipSharp.Hardware.
/// </summary>
public sealed class Eeprom25LogicTests
{
    [Fact]
    public void The_default_page_is_the_smallest_any_25_series_part_of_the_size_has()
    {
        Assert.Equal(
            [8, 8, 8, 16, 16, 32, 32, 64, 64, 128, 256, 256, 256],
            new[] { 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536, 131072, 262144, 524288 }.Select(Eeprom25.PageSize));
        Assert.All(new[] { 0, 64, 1000, 3000, 1 << 20, -128 }, size => Assert.Equal(0, Eeprom25.PageSize(size)));
    }

    [Theory]
    [InlineData(32768, 0, 32768)]
    [InlineData(32768, 64, 32768)]
    [InlineData(32768, 8, 32768)]
    [InlineData(512, 16, 512)]
    [InlineData(131072, 256, 131072)]
    [InlineData(128, 128, 128)]
    [InlineData(32768, 3, 0)]                           // not a power of two
    [InlineData(32768, 4, 0)]                           // below 8
    [InlineData(32768, 512, 0)]                         // above 256
    [InlineData(128, 256, 0)]                           // larger than the memory
    [InlineData(1000, 0, 0)]
    [InlineData(1 << 20, 256, 0)]
    public void It_takes_the_sizes_of_the_25_series_and_a_power_of_two_page_from_8_to_256(int size, int page, int taken)
    {
        var chip = new Eeprom25Model(32768);
        var memory = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), size, page);
        Assert.Equal(taken, memory.Size);
        if (taken == 0)
        {
            Assert.False(memory.Open());
            Assert.Empty(chip.Log);
        }
    }

    [Fact]
    public void Open_sets_and_clears_the_write_enable_latch_reading_it_each_time()
    {
        var chip = new Eeprom25Model(32768);
        var memory = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), 32768, 0);

        Assert.True(memory.Open());

        Assert.Equal(["06/1", "0500/2", "04/1", "0500/2"], chip.Log);
        Assert.False(chip.WriteEnabled);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_nothing_is_sent_before_or_after_it(int level)
    {
        var chip = new Eeprom25Model(32768) { Absent = (byte)level };
        var memory = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), 32768, 0);

        Everything_says_false(ref memory);
        Assert.Empty(chip.Log);

        Assert.False(memory.Open());
        chip.Log.Clear();
        Everything_says_false(ref memory);
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void A_chip_still_storing_a_page_is_not_opened_until_it_is_done()
    {
        var chip = new Eeprom25Model(32768) { Stuck = true };
        var memory = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), 32768, 0);
        Assert.False(memory.Open());

        chip.Stuck = false;
        Assert.True(memory.Open());
    }

    [Theory]
    [InlineData(128, 0, 0, 1)]
    [InlineData(128, 0, 0x76, 6)]                       // across an 8-byte page
    [InlineData(256, 16, 0x10, 0xF0)]
    [InlineData(512, 16, 0xF8, 20)]                     // across A8: the instruction's bit 3
    [InlineData(2048, 0, 0x7F0, 16)]
    [InlineData(32768, 0, 0x10F0, 100)]                 // 16, 64, 20
    [InlineData(32768, 0, 0x7FC0, 64)]
    [InlineData(65536, 0, 0xFF00, 256)]
    [InlineData(131072, 0, 0x1FF00, 256)]               // 256-byte pages, 128 bytes a write cycle
    [InlineData(524288, 256, 0x10, 300)]
    public void Writes_split_at_the_pages_each_after_WREN_waited_for_and_read_back(int size, int page, int address, int length)
    {
        var physical = page == 0 ? Eeprom25.PageSize(size) : page;
        var (chip, memory) = Opened(size, page, physical);
        var data = Pattern(length, address);

        Assert.True(memory.Write(address, data));

        Assert.Equal(data, chip.Memory.AsSpan(address, length).ToArray());
        var chunk = Math.Min(physical, 128);
        var expected = new List<(int At, int Count)>();
        for (var at = address; at < address + length;)
        {
            var count = Math.Min(chunk - (at & (chunk - 1)), address + length - at);
            expected.Add((at, count));
            at += count;
        }

        Assert.Equal(expected, chip.Cycles);
        Assert.False(chip.WriteEnabled);

        // each write: WREN, RDSR (WEL set, WIP clear), WRITE, RDSR until WIP clears (100 us apart), READ back
        var first = chip.Log.Take(4 + chip.BusyReads + 1).ToList();
        Assert.Equal("06/1", first[0]);
        Assert.Equal("0500/2", first[1]);
        Assert.Equal(Expected(0x02, address, expected[0].Count, size), first[2]);
        Assert.All(first.Skip(3).Take(chip.BusyReads + 1), line => Assert.Equal("0500/2", line));
        Assert.Equal(Expected(0x03, address, expected[0].Count, size), chip.Log[4 + chip.BusyReads]);
        Assert.Equal(expected.Count * chip.BusyReads * 100L, chip.Waited);
    }

    [Theory]
    [InlineData(128, 0, 1)]
    [InlineData(512, 0xF0, 40)]
    [InlineData(32768, 0x10F0, 1000)]
    [InlineData(131072, 0x0FFF0, 300)]
    public void Reads_any_address_and_length_128_bytes_a_transfer_across_the_pages(int size, int address, int length)
    {
        var (chip, memory) = Opened(size, 0, Eeprom25.PageSize(size));
        new Random(address).NextBytes(chip.Memory);
        var back = new byte[length];

        Assert.True(memory.Read(address, back));

        Assert.Equal(chip.Memory.AsSpan(address, length).ToArray(), back);
        var transfers = (length + 127) / 128;
        Assert.Equal(transfers, chip.Log.Count);
        for (var i = 0; i < transfers; i++)
        {
            Assert.Equal(Expected(0x03, address + 128 * i, Math.Min(128, length - 128 * i), size), chip.Log[i]);
        }
    }

    [Fact]
    public void A_page_given_larger_than_the_chips_wraps_on_the_chip_and_the_read_back_says_false()
    {
        var (chip, memory) = Opened(1024, 32, physical: 16);     // a 25LC080C given the 25LC080D's page

        Assert.False(memory.Write(0x100, Pattern(32, 1)));
        Assert.Equal(Pattern(32, 1).AsSpan(16, 16).ToArray(), chip.Memory.AsSpan(0x100, 16).ToArray());   // wrapped
    }

    [Fact]
    public void A_write_into_a_protected_block_is_refused_and_WEL_cleared_with_WRDI()
    {
        var (chip, memory) = Opened(32768, 0, 64);
        chip.BlockProtect = 2;                          // 10: the upper half

        Assert.True(memory.Write(0x3FF0, Pattern(16, 2)));
        Assert.False(memory.Write(0x4000, Pattern(16, 3)));
        Assert.Equal(new byte[16], chip.Memory.AsSpan(0x4000, 16).ToArray());
        Assert.Equal("04/1", chip.Log[^1]);
        Assert.False(chip.WriteEnabled);
    }

    [Fact]
    public void A_write_whose_cycle_never_ends_says_false_after_20_ms()
    {
        var (chip, memory) = Opened(32768, 0, 64);
        chip.StuckAfterWrite = true;

        Assert.False(memory.Write(0, [1]));
        Assert.Equal(20_000, chip.Waited);
    }

    [Fact]
    public void A_read_or_write_past_the_end_empty_or_at_a_negative_address_says_false_and_sends_nothing()
    {
        var (chip, memory) = Opened(32768, 0, 64);
        Assert.False(memory.Read(32768 - 4, new byte[5]));
        Assert.False(memory.Write(32768 - 4, new byte[5]));
        Assert.False(memory.Read(32768, new byte[1]));
        Assert.False(memory.Read(-1, new byte[1]));
        Assert.False(memory.Write(-1, new byte[1]));
        Assert.False(memory.Read(0, []));
        Assert.False(memory.Write(0, []));
        Assert.Empty(chip.Log);

        Assert.True(memory.Write(32768 - 4, new byte[4]));
        Assert.True(memory.Read(0, new byte[32768]));
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_these_members()
    {
        Assert.Equal(12, Unsafe.SizeOf<Eeprom25>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 size, Int32 page = 0)", "Open()", "PageSize(Int32 size)",
                "Read(Int32 address, Span`1 data)", "Write(Int32 address, ReadOnlySpan`1 data)", "get_Size()",
            ],
            RadioMembers.Of(typeof(Eeprom25)));
        var core = typeof(Eeprom25Core<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Eeprom25);
        Assert.False(none.Open());                       // no size, nothing sent
        Assert.False(none.Read(0, new byte[1]));
        Assert.False(none.Write(0, new byte[1]));
        Assert.Equal(0, none.Size);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Eeprom25(bus: 0, cs: 17, size: 32768));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    /// <summary>
    /// A READ or WRITE as the model logs it: the instruction (on the 512-byte part with A8 in bit 3), the address (one,
    /// two or three bytes), the length.
    /// </summary>
    private static string Expected(int instruction, int at, int count, int size) => size switch
    {
        <= 256 => $"{instruction:X2}{at:X2}/{2 + count}",
        512 => $"{instruction | (at >> 5 & 8):X2}{at & 0xFF:X2}/{2 + count}",
        <= 65536 => $"{instruction:X2}{at:X4}/{3 + count}",
        _ => $"{instruction:X2}{at:X6}/{4 + count}",
    };

    private static void Everything_says_false(ref Eeprom25Core<FakeSpi> memory)
    {
        Assert.False(memory.Read(0, new byte[1]));
        Assert.False(memory.Write(0, [0]));
    }

    private static (Eeprom25Model Chip, Eeprom25Core<FakeSpi> Memory) Opened(int size, int page, int physical)
    {
        var chip = new Eeprom25Model(size, physical);
        var memory = new Eeprom25Core<FakeSpi>(new FakeSpi(chip), size, page);
        Assert.True(memory.Open());
        chip.Log.Clear();
        return (chip, memory);
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i * 5 + seed) % 239 + 1))];
}

/// <summary>
/// A model of a 25-series SPI EEPROM, for <see cref="Eeprom25LogicTests"/>: each SPI transfer one instruction with chip
/// select low around it, as Microchip's 25LC080C to 25LC256 datasheet (DS20002131D) has them: WREN 06h and WRDI 04h set
/// and clear WEL; RDSR 05h reads BP1, BP0, WEL and WIP; READ 03h reads on through the array; WRITE 02h, with WEL set and
/// WIP clear, stores its bytes within the address's page, wrapping past its end (3.3), unless BP1 and BP0 protect the
/// block (01 the upper quarter, 10 the upper half, 11 all: then WEL stays set, the model's choice), and starts the write
/// cycle: WIP set for <see cref="BusyReads"/> status reads (all but RDSR ignored meanwhile), then WEL and WIP clear. The
/// address in one byte (up to 256 bytes), one with A8 in the instruction's bit 3 (512), two (up to 64 KB) or three.
/// </summary>
internal sealed class Eeprom25Model(int size, int page = 64) : ISpiModel
{
    private bool _wel;
    private int _busyLeft;

    /// <summary>The array's bytes.</summary>
    public byte[] Memory { get; } = new byte[size];

    /// <summary>BP1 and BP0, 0 to 3.</summary>
    public int BlockProtect { get; set; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; init; }

    /// <summary>When set, WIP shows set, a write cycle that never ends.</summary>
    public bool Stuck { get; set; }

    /// <summary>When set, the next write cycle never ends.</summary>
    public bool StuckAfterWrite { get; set; }

    /// <summary>How many status reads show WIP after a WRITE.</summary>
    public int BusyReads { get; set; } = 3;

    public bool WriteEnabled => _wel;

    private bool Busy => Stuck || _busyLeft > 0;

    /// <summary>Each write cycle: where it started and how many bytes it stored.</summary>
    public List<(int At, int Count)> Cycles { get; } = [];

    /// <summary>Every transfer: its first bytes in hex (the instruction and the address), then its length.</summary>
    public List<string> Log { get; } = [];

    /// <summary>The microseconds waited.</summary>
    public long Waited { get; set; }

    private int AddressBytes => Memory.Length <= 512 ? 1 : Memory.Length <= 65536 ? 2 : 3;

    public void Transfer(Span<byte> bytes)
    {
        Log.Add($"{Convert.ToHexString(bytes[..Math.Min(bytes.Length, 1 + AddressBytes)])}/{bytes.Length}");
        if (Absent is { } level)
        {
            bytes.Fill(level);
            return;
        }

        var sent = bytes.ToArray();
        bytes.Fill(0xFF);
        var op = Memory.Length == 512 && sent[0] is 0x0B or 0x0A ? sent[0] & 0xF7 : sent[0];
        if (op == 0x05)
        {
            Assert.Equal(2, sent.Length);
            bytes[1] = (byte)(BlockProtect << 2 | (_wel ? 0x02 : 0) | (Busy ? 0x01 : 0));
            if (!Stuck && _busyLeft > 0 && --_busyLeft == 0)
            {
                _wel = false;
            }

            return;
        }

        if (Busy)
        {
            return;                                     // all but RDSR ignored during the write cycle
        }

        switch (op)
        {
            case 0x06:
                Assert.Single(sent);
                _wel = true;
                break;
            case 0x04:
                Assert.Single(sent);
                _wel = false;
                break;
            case 0x03:
            {
                var header = 1 + AddressBytes;
                Assert.True(sent.Length > header);
                var address = Address(sent);
                for (var i = header; i < sent.Length; i++)
                {
                    bytes[i] = Memory[(address + i - header) % Memory.Length];
                }

                break;
            }

            case 0x02:
            {
                var header = 1 + AddressBytes;
                Assert.True(sent.Length > header);
                if (!_wel)
                {
                    break;
                }

                var address = Address(sent);
                if (Protected(address))
                {
                    break;
                }

                // within the page: past its end the address wraps to its start (3.3, the note)
                var start = address & ~(page - 1);
                for (var i = header; i < sent.Length; i++)
                {
                    Memory[start + ((address + i - header) & (page - 1))] = sent[i];
                }

                Cycles.Add((address, sent.Length - header));
                _busyLeft = BusyReads;
                Stuck = StuckAfterWrite;
                break;
            }

            default:
                Assert.Fail($"instruction {sent[0]:X2}h is not one the driver sends");
                break;
        }
    }

    public void Enable(bool high) => Log.Add(high ? "enable high" : "enable low");

    public void Wait(int microseconds) => Waited += microseconds;

    private bool Protected(int address) => BlockProtect switch
    {
        1 => address >= Memory.Length / 4 * 3,
        2 => address >= Memory.Length / 2,
        3 => true,
        _ => false,
    };

    private int Address(byte[] sent) => AddressBytes switch
    {
        1 => Memory.Length == 512 ? (sent[0] & 0x08) << 5 | sent[1] : sent[1] & (Memory.Length - 1),
        2 => (sent[1] << 8 | sent[2]) & (Memory.Length - 1),
        _ => (sent[1] << 16 | sent[2] << 8 | sent[3]) & (Memory.Length - 1),
    };
}
