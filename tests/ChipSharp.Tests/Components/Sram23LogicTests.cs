using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Sram23 on .NET: its logic, Sram23Core, over a model of Microchip's 23-series serial SRAMs
/// (<see cref="Sram23Model"/>, which decodes each transfer as the 23A256/23K256 and 23A1024/23LC1024 datasheets have it:
/// READ, WRITE, RDSR/RDMR and WRSR/WRMR, the three modes, two or three address bytes). Open puts the chip in sequential
/// mode (the 23K256 starts in byte mode) and reads it back; no chip; reads and writes at any address and length, 128 bytes
/// a transfer, with the address of each size; nothing before Open or outside the memory. And the part itself: its size
/// and members, made with default it finds no chip, made with pins it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class Sram23LogicTests
{
    [Theory]
    [InlineData(8192, 8192)]
    [InlineData(32768, 32768)]
    [InlineData(65536, 65536)]
    [InlineData(131072, 131072)]
    [InlineData(0, 0)]
    [InlineData(4096, 0)]
    [InlineData(16384, 0)]
    [InlineData(262144, 0)]
    [InlineData(-32768, 0)]
    public void SizeOf_takes_the_sizes_of_the_23_series_only(int size, int expected)
    {
        Assert.Equal(expected, Sram23.SizeOf(size));
        Assert.Equal(expected, new Sram23Core<FakeSpi>(new FakeSpi(new Sram23Model(32768)), size).Size);
    }

    [Theory]
    [InlineData(32768, 0x00)]                           // the 23K256: byte mode at power-on
    [InlineData(131072, 0x40)]                          // the 23LC1024: sequential mode at power-on
    public void Open_writes_sequential_mode_and_reads_it_back(int size, int powerOn)
    {
        var chip = new Sram23Model(size) { Mode = powerOn };
        var ram = new Sram23Core<FakeSpi>(new FakeSpi(chip), size);

        Assert.True(ram.Open());

        Assert.Equal(["0140/2", "0500/2"], chip.Log);
        Assert.Equal(0x40, chip.Mode);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_nothing_is_sent_before_or_after_it(int level)
    {
        var chip = new Sram23Model(131072) { Absent = (byte)level };
        var ram = new Sram23Core<FakeSpi>(new FakeSpi(chip), 131072);

        Everything_says_false(ref ram);
        Assert.Empty(chip.Log);

        Assert.False(ram.Open());
        chip.Log.Clear();
        Everything_says_false(ref ram);
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void A_chip_that_keeps_another_mode_is_not_taken()
    {
        var chip = new Sram23Model(32768) { ModeFixed = true };
        var ram = new Sram23Core<FakeSpi>(new FakeSpi(chip), 32768);
        Assert.False(ram.Open());
    }

    [Fact]
    public void A_size_that_is_not_one_of_the_list_sends_nothing()
    {
        var chip = new Sram23Model(32768);
        var ram = new Sram23Core<FakeSpi>(new FakeSpi(chip), 32000);
        Assert.False(ram.Open());
        Assert.Empty(chip.Log);
        Assert.Equal(0, ram.Size);
    }

    [Theory]
    [InlineData(8192, 0, 1)]
    [InlineData(8192, 0x1F00, 256)]
    [InlineData(32768, 0x7FFF, 1)]
    [InlineData(32768, 0x10F0, 1000)]
    [InlineData(65536, 0xFF80, 128)]
    [InlineData(131072, 0x1FF00, 256)]
    [InlineData(131072, 0x0FFC0, 300)]
    public void Writes_and_reads_any_address_and_length_128_bytes_a_transfer_with_two_or_three_address_bytes(int size, int address, int length)
    {
        var (chip, ram) = Opened(size);
        var data = Pattern(length, address);

        Assert.True(ram.Write(address, data));
        Assert.Equal(data, chip.Memory.AsSpan(address, length).ToArray());
        var writes = chip.Log.ToList();

        chip.Log.Clear();
        new Random(address).NextBytes(chip.Memory);
        var expected = chip.Memory.AsSpan(address, length).ToArray();
        var back = new byte[length];
        Assert.True(ram.Read(address, back));
        Assert.Equal(expected, back);

        // each transfer the instruction, the address (two bytes up to 64 KB, three above), then 128 bytes at most
        var wide = size > 65536;
        var header = wide ? 4 : 3;
        var transfers = (length + 127) / 128;
        Assert.Equal(transfers, writes.Count);
        Assert.Equal(transfers, chip.Log.Count);
        for (var i = 0; i < transfers; i++)
        {
            var at = address + 128 * i;
            var count = Math.Min(128, length - 128 * i);
            var bytes = wide ? $"{at:X6}" : $"{at:X4}";
            Assert.Equal($"02{bytes}/{header + count}", writes[i]);
            Assert.Equal($"03{bytes}/{header + count}", chip.Log[i]);
        }
    }

    [Fact]
    public void A_read_or_write_past_the_end_empty_or_at_a_negative_address_says_false_and_sends_nothing()
    {
        var (chip, ram) = Opened(32768);
        Assert.False(ram.Read(32768 - 4, new byte[5]));
        Assert.False(ram.Write(32768 - 4, new byte[5]));
        Assert.False(ram.Read(32768, new byte[1]));
        Assert.False(ram.Read(-1, new byte[1]));
        Assert.False(ram.Write(-1, new byte[1]));
        Assert.False(ram.Read(0, []));
        Assert.False(ram.Write(0, []));
        Assert.Empty(chip.Log);

        Assert.True(ram.Write(32768 - 4, new byte[4]));
        Assert.True(ram.Read(0, new byte[32768]));
    }

    [Fact]
    public void A_transfer_never_runs_past_the_end_of_the_memory_so_the_chips_roll_over_is_never_used()
    {
        var (chip, ram) = Opened(131072);
        Assert.True(ram.Write(131072 - 200, Pattern(200, 9)));
        Assert.True(ram.Read(131072 - 200, new byte[200]));
        Assert.Equal(0, chip.RolledOver);
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_these_members()
    {
        Assert.Equal(12, Unsafe.SizeOf<Sram23>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 size)", "Open()", "Read(Int32 address, Span`1 data)", "SizeOf(Int32 size)",
                "Write(Int32 address, ReadOnlySpan`1 data)", "get_Size()",
            ],
            RadioMembers.Of(typeof(Sram23)));
        var core = typeof(Sram23Core<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Sram23);
        Assert.False(none.Open());                       // no size, nothing sent
        Assert.False(none.Read(0, new byte[1]));
        Assert.False(none.Write(0, new byte[1]));
        Assert.Equal(0, none.Size);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Sram23(bus: 0, cs: 17, size: 32768));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    private static void Everything_says_false(ref Sram23Core<FakeSpi> ram)
    {
        Assert.False(ram.Read(0, new byte[1]));
        Assert.False(ram.Write(0, [0]));
    }

    private static (Sram23Model Chip, Sram23Core<FakeSpi> Ram) Opened(int size)
    {
        var chip = new Sram23Model(size);
        var ram = new Sram23Core<FakeSpi>(new FakeSpi(chip), size);
        Assert.True(ram.Open());
        chip.Log.Clear();
        return (chip, ram);
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i + seed) % 251))];
}

/// <summary>
/// A model of a Microchip 23-series serial SRAM, for <see cref="Sram23LogicTests"/>: each SPI transfer one instruction
/// with chip select low around it, as the 23A256/23K256 (DS22100C) and 23A1024/23LC1024 (DS20005142C) datasheets have
/// them: READ 03h and WRITE 02h with a 16-bit address (up to 64 KB) or a 24-bit one (128 KB), RDSR/RDMR 05h and
/// WRSR/WRMR 01h. The STATUS (MODE) register's bits 7 and 6: byte mode (00) reads or writes one byte, page mode (10) wraps
/// within 32 bytes, sequential mode (01) goes on and rolls over at the array's end (counted in <see cref="RolledOver"/>).
/// </summary>
internal sealed class Sram23Model : ISpiModel
{
    public Sram23Model(int size)
    {
        Memory = new byte[size];
        Mode = size > 32768 ? 0x40 : 0x00;           // the 23LC512 and 23LC1024 start sequential
    }

    /// <summary>The array's bytes.</summary>
    public byte[] Memory { get; }

    /// <summary>The STATUS (MODE) register.</summary>
    public int Mode { get; set; }

    /// <summary>When set, a write of the register changes nothing (not a 23-series SRAM).</summary>
    public bool ModeFixed { get; init; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; init; }

    /// <summary>How many bytes a read or write in sequential mode took past the array's end, from its start.</summary>
    public int RolledOver { get; private set; }

    /// <summary>Every transfer: its first bytes in hex (the instruction and the address), then its length.</summary>
    public List<string> Log { get; } = [];

    private int AddressBytes => Memory.Length > 65536 ? 3 : 2;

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
        switch (sent[0])
        {
            case 0x01:
                Assert.Equal(2, sent.Length);
                if (!ModeFixed)
                {
                    Assert.Equal(0, sent[1] & 0x3E);            // the reserved bits written as 0
                    Mode = sent[1] & (Memory.Length > 32768 ? 0xC0 : 0xC1);   // HOLD (bit 0) on the 23K256 only
                }

                break;
            case 0x05:
                Assert.Equal(2, sent.Length);
                bytes[1] = (byte)Mode;
                break;
            case 0x03:
            {
                var header = 1 + AddressBytes;
                Assert.True(sent.Length > header);
                var address = Address(sent);
                for (var i = header; i < sent.Length; i++)
                {
                    if (Place(address, i - header) is { } at)
                    {
                        bytes[i] = Memory[at];
                    }
                }

                break;
            }

            case 0x02:
            {
                var header = 1 + AddressBytes;
                Assert.True(sent.Length > header);
                var address = Address(sent);
                for (var i = header; i < sent.Length; i++)
                {
                    if (Place(address, i - header) is { } at)
                    {
                        Memory[at] = sent[i];
                    }
                }

                break;
            }

            default:
                Assert.Fail($"instruction {sent[0]:X2}h is not one the driver sends");
                break;
        }
    }

    public void Enable(bool high) => Log.Add(high ? "enable high" : "enable low");

    public void Wait(int microseconds) => Assert.Fail("the driver never waits");

    /// <summary>Where the <paramref name="index"/>th byte of a read or write from <paramref name="address"/> goes, by the mode; null: nowhere.</summary>
    private int? Place(int address, int index)
    {
        switch (Mode & 0xC0)
        {
            case 0x00:
                return index == 0 ? address : null;
            case 0x80:
                return (address & ~31) | ((address + index) & 31);
            default:
                var at = address + index;
                if (at >= Memory.Length)
                {
                    RolledOver++;
                }

                return at % Memory.Length;
        }
    }

    // the address bytes after the instruction; the bits above the array ignored ("don't care")
    private int Address(byte[] sent) =>
        (AddressBytes == 3 ? sent[1] << 16 | sent[2] << 8 | sent[3] : sent[1] << 8 | sent[2]) & (Memory.Length - 1);
}
