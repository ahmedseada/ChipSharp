using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Aps6404 on .NET: its logic, Aps6404Core, over a model of the 8 MB SPI PSRAM sold as the
/// APS6404L, ESP-PSRAM64H and LY68L6400 (<see cref="Aps6404Model"/>, which decodes each transfer as the APS6404L-3SQR
/// datasheet has it in SPI mode: Reset Enable and Reset, Read ID, Read 03h, Fast Read 0Bh, Write 02h; the 1 KB pages, and
/// chip select low no longer than tCEM at the bus's clock). The ID's sizes as ESP-IDF reads them; the burst a clock
/// allows; Open resets then reads the ID, twice when the first is wrong; no chip, a failed die; reads and writes at any
/// address and length at several clocks, split at the pages and at the burst, Fast Read above 33 MHz; nothing before
/// Open or outside the chip. And the part itself: its size and members, made with default it finds no chip, made with
/// pins it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class Aps6404LogicTests
{
    [Theory]
    [InlineData(0x0D5D40, 8 << 20)]                     // EID bits 7-5 010: 64 Mbit
    [InlineData(0x0D5D52, 8 << 20)]
    [InlineData(0x0D5D20, 4 << 20)]                     // 001: 32 Mbit
    [InlineData(0x0D5D00, 2 << 20)]                     // 000: 16 Mbit
    [InlineData(0x0D5D26, 8 << 20)]                     // ESP-IDF's 64 Mbit trial part
    [InlineData(0x005D40, 8 << 20)]                     // another maker's, Known Good Die
    [InlineData(0x0D5D60, 0)]                           // 011: not a size of the family
    [InlineData(0x0D5DE0, 0)]
    [InlineData(0x0D5540, 0)]                           // KGD 55h: a failed die
    [InlineData(0xFFFFFF, 0)]                           // no chip, the bus high
    [InlineData(0x000000, 0)]                           // no chip, the bus low
    public void SizeOf_needs_Known_Good_Die_and_reads_the_size_from_the_EIDs_top_bits(int id, int size)
    {
        Assert.Equal(size, Aps6404.SizeOf(id));
    }

    [Theory]
    [InlineData(33_000_000, 16)]
    [InlineData(31_250_000, 15)]
    [InlineData(62_500_000, 16)]                        // the most, whatever the clock
    [InlineData(133_000_000, 16)]
    [InlineData(16_000_000, 8)]
    [InlineData(8_000_000, 4)]
    [InlineData(2_000_000, 1)]
    [InlineData(1_999_999, 0)]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    public void Burst_is_the_bytes_that_take_4_us_at_the_clock_and_16_at_most(int frequency, int bytes)
    {
        Assert.Equal(bytes, Aps6404.Burst(frequency));
        if (bytes is > 0 and < 16)
        {
            Assert.True(bytes * 8.0 / frequency <= 4e-6);
            Assert.True((bytes + 1) * 8.0 / frequency > 4e-6);
        }
    }

    [Fact]
    public void Open_resets_the_chip_then_reads_its_ID()
    {
        var chip = new Aps6404Model();
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), 33_000_000);

        Assert.True(ram.Open());

        Assert.Equal(0x0D5D40, ram.Id);
        Assert.Equal(8 << 20, ram.Size);
        Assert.Equal(["66/1", "99/1", "9F000000/7"], chip.Log);
        Assert.Equal(1, chip.Resets);
        Assert.Equal(1, chip.Waited);                   // tRST
    }

    [Fact]
    public void A_first_Read_ID_that_says_no_good_die_is_read_again_as_ESP_IDF_does()
    {
        var chip = new Aps6404Model { FirstIdWrong = true };
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), 33_000_000);

        Assert.True(ram.Open());
        Assert.Equal(["66/1", "99/1", "9F000000/7", "9F000000/7"], chip.Log);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_nothing_is_sent_before_or_after_it(int level)
    {
        var chip = new Aps6404Model { Absent = (byte)level };
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), 33_000_000);

        Everything_says_false(ref ram);
        Assert.Empty(chip.Log);

        Assert.False(ram.Open());
        Assert.Equal(0, ram.Id);
        Assert.Equal(0, ram.Size);
        chip.Log.Clear();
        Everything_says_false(ref ram);
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void A_failed_die_is_not_opened()
    {
        var chip = new Aps6404Model { Kgd = 0x55 };
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), 33_000_000);
        Assert.False(ram.Open());
        Assert.Equal(0, ram.Size);
    }

    [Theory]
    [InlineData(33_000_000, 0x3F0, 100)]               // across a page end, Read 03h
    [InlineData(33_000_000, 0, 5000)]
    [InlineData(62_500_000, 0x7FFF00, 256)]             // to the chip's end, Fast Read 0Bh
    [InlineData(133_000_000, 0x12345, 3000)]
    [InlineData(16_000_000, 0x1000, 40)]
    [InlineData(8_000_000, 0x13FE, 9)]
    [InlineData(1_000_000, 0x400 - 2, 4)]               // too slow for tCEM: a byte a transfer
    public void Writes_and_reads_split_at_the_pages_and_at_the_burst_the_clock_allows(int frequency, int address, int length)
    {
        var (chip, ram) = Opened(frequency);
        var data = Pattern(length, address);

        Assert.True(ram.Write(address, data));
        Assert.Equal(data, chip.Memory.AsSpan(address, length).ToArray());
        var writes = chip.Transfers.ToList();

        chip.Transfers.Clear();
        var back = new byte[length];
        Assert.True(ram.Read(address, back));
        Assert.Equal(data, back);
        var reads = chip.Transfers.ToList();

        // no transfer crosses a page, every one fits the burst (or is the shortest there is), the reads are Fast Reads
        // above 33 MHz
        Assert.Equal(0, chip.Crossings);
        var fast = frequency > 33_000_000;
        Assert.All(reads, t => Assert.Equal(fast ? 0x0B : 0x03, t.Instruction));
        Assert.All(writes, t => Assert.Equal(0x02, t.Instruction));
        var burst = Aps6404.Burst(frequency);
        foreach (var (transfers, header) in new[] { (writes, 4), (reads, fast ? 5 : 4) })
        {
            Assert.Equal(length, transfers.Sum(t => t.Length - header));
            Assert.All(transfers, t => Assert.True(t.Length <= Math.Max(burst, header + 1), $"{t.Length} bytes"));
            Assert.All(transfers, t => Assert.True(t.Length - header == 1 || t.Length * 8.0 / frequency <= 4e-6));
            Assert.All(transfers, t => Assert.True(t.Length <= 16));

            // one after another, each from where the last ended, each as long as it may be
            var at = address;
            foreach (var transfer in transfers)
            {
                Assert.Equal(at, transfer.Address);
                var room = 1024 - (at & 1023);
                Assert.Equal(Math.Min(Math.Min(room, address + length - at), Math.Max(burst - header, 1)), transfer.Length - header);
                at += transfer.Length - header;
            }
        }
    }

    [Fact]
    public void On_the_2_MB_part_the_pages_are_512_bytes()
    {
        var chip = new Aps6404Model { Eid = 0x00, Page = 512 };
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), 100_000_000);
        Assert.True(ram.Open());
        Assert.Equal(2 << 20, ram.Size);
        chip.Transfers.Clear();

        Assert.True(ram.Write(0x1F0, Pattern(100, 1)));
        Assert.Equal(0, chip.Crossings);
        Assert.Contains(chip.Transfers, t => t.Address == 0x200);
        Assert.False(ram.Write((2 << 20) - 1, new byte[2]));
    }

    [Fact]
    public void A_read_or_write_past_the_end_empty_or_at_a_negative_address_says_false_and_sends_nothing()
    {
        var (chip, ram) = Opened(33_000_000);
        var size = 8 << 20;
        Assert.False(ram.Read(size - 4, new byte[5]));
        Assert.False(ram.Write(size - 4, new byte[5]));
        Assert.False(ram.Read(size, new byte[1]));
        Assert.False(ram.Read(-1, new byte[1]));
        Assert.False(ram.Write(-1, new byte[1]));
        Assert.False(ram.Read(0, []));
        Assert.False(ram.Write(0, []));
        Assert.Empty(chip.Log);

        Assert.True(ram.Write(size - 4, new byte[4]));
        Assert.True(ram.Read(size - 4, new byte[4]));
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_these_members()
    {
        Assert.Equal(12, Unsafe.SizeOf<Aps6404>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 frequency)", "Burst(Int32 frequency)", "Open()",
                "Read(Int32 address, Span`1 data)", "SizeOf(Int32 id)", "Write(Int32 address, ReadOnlySpan`1 data)",
                "get_Id()", "get_Size()",
            ],
            RadioMembers.Of(typeof(Aps6404)));
        var core = typeof(Aps6404Core<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Aps6404);
        Assert.False(none.Open());                       // zeros back: no hardware reached
        Assert.False(none.Read(0, new byte[1]));
        Assert.False(none.Write(0, new byte[1]));
        Assert.Equal(0, none.Size);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Aps6404(bus: 0, cs: 17, frequency: 33_000_000));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    private static void Everything_says_false(ref Aps6404Core<FakeSpi> ram)
    {
        Assert.False(ram.Read(0, new byte[1]));
        Assert.False(ram.Write(0, [0]));
    }

    private static (Aps6404Model Chip, Aps6404Core<FakeSpi> Ram) Opened(int frequency)
    {
        // tCEM checked at every clock that can keep it (below 5 MHz not even the shortest transfer does)
        var chip = new Aps6404Model { Hertz = frequency >= 5_000_000 ? frequency : 0 };
        var ram = new Aps6404Core<FakeSpi>(new FakeSpi(chip), frequency);
        Assert.True(ram.Open());
        chip.Log.Clear();
        chip.Transfers.Clear();
        return (chip, ram);
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i * 7 + seed) % 253))];
}

/// <summary>One read or write the model took: its instruction, its address and its length, header included.</summary>
internal sealed record Aps6404Transfer(int Instruction, int Address, int Length);

/// <summary>
/// A model of the APS6404L SPI PSRAM, for <see cref="Aps6404LogicTests"/>: each SPI transfer one instruction with chip
/// select low around it, as the APS6404L-3SQR datasheet (rev. 2.3) has them in SPI mode: Reset Enable 66h and Reset 99h
/// (only right after it), Read ID 9Fh (three address bytes, then the maker, the KGD byte and the EID), Read 03h (up to
/// 33 MHz), Fast Read 0Bh (a dummy byte), Write 02h. Reads and writes before the first reset fail the test (the
/// datasheet's power-up needs one); a burst that crosses a page is counted in <see cref="Crossings"/>; a transfer longer
/// than tCEM (8 us) at <see cref="Hertz"/> fails the test.
/// </summary>
internal sealed class Aps6404Model : ISpiModel
{
    private bool _resetEnabled;
    private bool _idRead;

    /// <summary>The array's bytes: 8 MB, or 2 MB with an EID of 0.</summary>
    public byte[] Memory => _memory ??= new byte[Aps6404.SizeOf(0x0D5D00 | Eid) is > 0 and var size ? size : 8 << 20];

    private byte[]? _memory;

    public int Kgd { get; init; } = 0x5D;

    public int Eid { get; init; } = 0x40;

    /// <summary>The page a burst must not cross.</summary>
    public int Page { get; init; } = 1024;

    /// <summary>The bus's clock, for tCEM; 0: not checked.</summary>
    public int Hertz { get; init; }

    /// <summary>When set, the first Read ID answers a failed die's KGD (55h).</summary>
    public bool FirstIdWrong { get; init; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; init; }

    public int Resets { get; private set; }

    public int Crossings { get; private set; }

    public long Waited { get; private set; }

    /// <summary>Every transfer: its first four bytes in hex (the instruction and the address), then its length.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Every read and write.</summary>
    public List<Aps6404Transfer> Transfers { get; } = [];

    public void Transfer(Span<byte> bytes)
    {
        Log.Add($"{Convert.ToHexString(bytes[..Math.Min(bytes.Length, 4)])}/{bytes.Length}");
        if (Absent is { } level)
        {
            bytes.Fill(level);
            return;
        }

        if (Hertz > 0)
        {
            Assert.True(bytes.Length * 8.0 / Hertz <= 8e-6, $"chip select low for {bytes.Length} bytes at {Hertz} Hz: longer than tCEM");
        }

        var sent = bytes.ToArray();
        bytes.Fill(0xFF);
        var instruction = sent[0];
        var resetEnabled = _resetEnabled;
        _resetEnabled = false;
        switch (instruction)
        {
            case 0x66:
                Assert.Single(sent);
                _resetEnabled = true;
                break;
            case 0x99:
                Assert.Single(sent);
                if (resetEnabled)
                {
                    Resets++;
                }

                break;
            case 0x9F:
                Assert.Equal(7, sent.Length);
                bytes[4] = 0x0D;
                bytes[5] = (byte)(FirstIdWrong && !_idRead ? 0x55 : Kgd);
                bytes[6] = (byte)Eid;
                _idRead = true;
                break;
            case 0x03 or 0x0B:
            {
                Assert.True(Resets > 0, "a read before the reset");
                Assert.True(instruction == 0x0B || Hertz <= 33_000_000, "Read 03h above 33 MHz");
                var header = instruction == 0x03 ? 4 : 5;
                Assert.True(sent.Length > header);
                var address = Address(sent);
                Transfers.Add(new(instruction, address, sent.Length));
                Count(address, sent.Length - header);
                for (var i = header; i < sent.Length; i++)
                {
                    bytes[i] = Memory[(address + i - header) % Memory.Length];
                }

                break;
            }

            case 0x02:
            {
                Assert.True(Resets > 0, "a write before the reset");
                Assert.True(sent.Length > 4);
                var address = Address(sent);
                Transfers.Add(new(instruction, address, sent.Length));
                Count(address, sent.Length - 4);
                for (var i = 4; i < sent.Length; i++)
                {
                    Memory[(address + i - 4) % Memory.Length] = sent[i];
                }

                break;
            }

            default:
                Assert.Fail($"instruction {instruction:X2}h is not one the driver sends");
                break;
        }
    }

    public void Enable(bool high) => Log.Add(high ? "enable high" : "enable low");

    public void Wait(int microseconds) => Waited += microseconds;

    private static int Address(byte[] sent) => sent[1] << 16 | sent[2] << 8 | sent[3];

    private void Count(int address, int length)
    {
        if ((address & ~(Page - 1)) != ((address + length - 1) & ~(Page - 1)))
        {
            Crossings++;
        }
    }
}
