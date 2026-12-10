using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Mb85rs on .NET: its logic, Mb85rsCore, over a model of an SPI FRAM (<see cref="Mb85rsModel"/>,
/// which decodes each transfer as Fujitsu's MB85RS64 datasheet has it: WREN, WRDI, RDSR, READ and WRITE, WEL cleared when
/// chip select goes high after a WRITE, the block protection; the address of one byte with A8 in the op-code, two or
/// three). Open sets and clears WEL and reads it; no chip, a chip that ignores WREN; reads and writes at any address and
/// length for every size, 128 bytes a transfer, each write after WREN and a status read; a write into a protected block,
/// which the chip does not report; a chip that stops answering; nothing before Open or outside the memory. And the part
/// itself: its size and members, made with default it finds no chip, made with pins it reaches ChipSharp.Hardware.
/// </summary>
public sealed class Mb85rsLogicTests
{
    [Theory]
    [InlineData(512)]
    [InlineData(2048)]
    [InlineData(8192)]
    [InlineData(32768)]
    [InlineData(65536)]
    [InlineData(131072)]
    [InlineData(524288)]
    [InlineData(2 << 20)]
    public void SizeOf_takes_a_power_of_two_from_512_to_2_MB(int size)
    {
        Assert.Equal(size, Mb85rs.SizeOf(size));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(256)]
    [InlineData(1000)]
    [InlineData(4 << 20)]
    [InlineData(-512)]
    public void SizeOf_is_0_for_any_other_size(int size)
    {
        Assert.Equal(0, Mb85rs.SizeOf(size));
        var chip = new Mb85rsModel(8192);
        var memory = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), size);
        Assert.False(memory.Open());
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void Open_sets_and_clears_the_write_enable_latch_reading_it_each_time()
    {
        var chip = new Mb85rsModel(8192);
        var memory = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), 8192);

        Assert.True(memory.Open());

        Assert.Equal(["06/1", "0500/2", "04/1", "0500/2"], chip.Log);
        Assert.False(chip.WriteEnabled);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_nothing_is_sent_before_or_after_it(int level)
    {
        var chip = new Mb85rsModel(8192) { Absent = (byte)level };
        var memory = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), 8192);

        Everything_says_false(ref memory);
        Assert.Empty(chip.Log);

        Assert.False(memory.Open());
        chip.Log.Clear();
        Everything_says_false(ref memory);
        Assert.Empty(chip.Log);
    }

    [Fact]
    public void A_chip_that_ignores_WREN_is_not_opened()
    {
        var chip = new Mb85rsModel(8192) { IgnoresWren = true };
        var memory = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), 8192);
        Assert.False(memory.Open());
    }

    [Theory]
    [InlineData(512, 0, 1)]
    [InlineData(512, 0xF0, 40)]                         // across A8: the op-code says the start's, the chip counts on
    [InlineData(512, 0x100, 256)]
    [InlineData(2048, 0x7F0, 16)]
    [InlineData(8192, 0x1F00, 256)]
    [InlineData(32768, 0x10F0, 1000)]
    [InlineData(65536, 0xFFFF, 1)]
    [InlineData(131072, 0x0FF80, 300)]                  // three address bytes from 128 KB on
    [InlineData(262144, 0x3FF80, 128)]
    [InlineData(2 << 20, 0x1FFF00, 256)]
    public void Writes_and_reads_any_address_and_length_128_bytes_a_transfer_each_write_after_WREN(int size, int address, int length)
    {
        var (chip, memory) = Opened(size);
        var data = Pattern(length, address);

        Assert.True(memory.Write(address, data));
        Assert.Equal(data, chip.Memory.AsSpan(address, length).ToArray());
        var writes = chip.Log.ToList();

        chip.Log.Clear();
        new Random(address).NextBytes(chip.Memory);
        var expected = chip.Memory.AsSpan(address, length).ToArray();
        var back = new byte[length];
        Assert.True(memory.Read(address, back));
        Assert.Equal(expected, back);

        // each transfer the op-code (with A8 in bit 3 on the 512-byte part), the address, then 128 bytes at most; each
        // write after WREN and a status read that shows WEL
        var transfers = (length + 127) / 128;
        Assert.Equal(3 * transfers, writes.Count);
        Assert.Equal(transfers, chip.Log.Count);
        for (var i = 0; i < transfers; i++)
        {
            var at = address + 128 * i;
            var count = Math.Min(128, length - 128 * i);
            Assert.Equal("06/1", writes[3 * i]);
            Assert.Equal("0500/2", writes[3 * i + 1]);
            Assert.Equal(Expected(0x02, at, count, size), writes[3 * i + 2]);
            Assert.Equal(Expected(0x03, at, count, size), chip.Log[i]);
        }

        Assert.Equal(transfers, chip.Writes);
        Assert.False(chip.WriteEnabled);
    }

    [Fact]
    public void A_write_into_a_protected_block_is_not_stored_and_the_chip_does_not_say_so()
    {
        var (chip, memory) = Opened(8192);
        chip.BlockProtect = 3;                          // BP1 BP0 11: all of it

        Assert.True(memory.Write(0x0100, [1, 2, 3]));   // WEL was set: the driver cannot tell
        Assert.Equal(new byte[3], chip.Memory.AsSpan(0x0100, 3).ToArray());
        Assert.False(chip.WriteEnabled);                // cleared all the same

        chip.BlockProtect = 2;                          // 10: the upper half
        Assert.True(memory.Write(0x0F00, [4, 5, 6]));
        Assert.Equal([4, 5, 6], chip.Memory.AsSpan(0x0F00, 3).ToArray());
        Assert.True(memory.Write(0x1000, [7]));
        Assert.Equal(0, chip.Memory[0x1000]);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void A_chip_that_stops_answering_makes_the_write_say_false_before_it_sends_the_data(int level)
    {
        var (chip, memory) = Opened(8192);
        chip.Absent = (byte)level;

        Assert.False(memory.Write(0, [1, 2]));
        Assert.Equal(["06/1", "0500/2"], chip.Log);
    }

    [Fact]
    public void A_read_or_write_past_the_end_empty_or_at_a_negative_address_says_false_and_sends_nothing()
    {
        var (chip, memory) = Opened(8192);
        Assert.False(memory.Read(8192 - 4, new byte[5]));
        Assert.False(memory.Write(8192 - 4, new byte[5]));
        Assert.False(memory.Read(8192, new byte[1]));
        Assert.False(memory.Read(-1, new byte[1]));
        Assert.False(memory.Write(-1, new byte[1]));
        Assert.False(memory.Read(0, []));
        Assert.False(memory.Write(0, []));
        Assert.Empty(chip.Log);

        Assert.True(memory.Write(8192 - 4, new byte[4]));
        Assert.True(memory.Read(0, new byte[8192]));
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_these_members()
    {
        Assert.Equal(12, Unsafe.SizeOf<Mb85rs>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 size)", "Open()", "Read(Int32 address, Span`1 data)", "SizeOf(Int32 size)",
                "Write(Int32 address, ReadOnlySpan`1 data)", "get_Size()",
            ],
            RadioMembers.Of(typeof(Mb85rs)));
        var core = typeof(Mb85rsCore<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(System.Reflection.GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Mb85rs);
        Assert.False(none.Open());                       // no size, nothing sent
        Assert.False(none.Read(0, new byte[1]));
        Assert.False(none.Write(0, new byte[1]));
        Assert.Equal(0, none.Size);

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Mb85rs(bus: 0, cs: 17, size: 8192));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    /// <summary>
    /// A transfer as the model logs it: the op-code (on the 512-byte part with A8 in bit 3), the address (one, two or three
    /// bytes), the length.
    /// </summary>
    private static string Expected(int instruction, int at, int count, int size) => size switch
    {
        512 => $"{instruction | (at >> 5 & 8):X2}{at & 0xFF:X2}/{2 + count}",
        <= 65536 => $"{instruction:X2}{at:X4}/{3 + count}",
        _ => $"{instruction:X2}{at:X6}/{4 + count}",
    };

    private static void Everything_says_false(ref Mb85rsCore<FakeSpi> memory)
    {
        Assert.False(memory.Read(0, new byte[1]));
        Assert.False(memory.Write(0, [0]));
    }

    private static (Mb85rsModel Chip, Mb85rsCore<FakeSpi> Memory) Opened(int size)
    {
        var chip = new Mb85rsModel(size);
        var memory = new Mb85rsCore<FakeSpi>(new FakeSpi(chip), size);
        Assert.True(memory.Open());
        chip.Log.Clear();
        return (chip, memory);
    }

    private static byte[] Pattern(int length, int seed) => [.. Enumerable.Range(0, length).Select(i => (byte)((i * 3 + seed) % 241))];
}

/// <summary>
/// A model of an SPI FRAM, for <see cref="Mb85rsLogicTests"/>: each SPI transfer one op-code with chip select low around
/// it, as Fujitsu's MB85RS64 datasheet (DS501-00012-7v2-E) has them: WREN 06h and WRDI 04h set and clear WEL; RDSR 05h
/// reads WPEN, BP1, BP0 and WEL (bit 0 is 0); READ 03h and WRITE 02h, with the address in one byte and A8 in the
/// op-code's bit 3 (512 bytes), two bytes (up to 64 KB) or three; a WRITE stores its bytes when WEL is set, but not in the
/// block BP1 and BP0 protect (01 the upper quarter, 10 the upper half, 11 all), and clears WEL either way.
/// </summary>
internal sealed class Mb85rsModel(int size) : ISpiModel
{
    private bool _wel;

    /// <summary>The array's bytes.</summary>
    public byte[] Memory { get; } = new byte[size];

    /// <summary>BP1 and BP0, 0 to 3.</summary>
    public int BlockProtect { get; set; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; set; }

    /// <summary>When set, WREN does nothing (not an FRAM).</summary>
    public bool IgnoresWren { get; init; }

    public bool WriteEnabled => _wel;

    /// <summary>The WRITEs that stored their bytes.</summary>
    public int Writes { get; private set; }

    /// <summary>Every transfer: its first bytes in hex (the op-code and the address), then its length.</summary>
    public List<string> Log { get; } = [];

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
        var op = Memory.Length == 512 ? sent[0] & 0xF7 : sent[0];
        switch (op)
        {
            case 0x06:
                Assert.Single(sent);
                _wel = !IgnoresWren;
                break;
            case 0x04:
                Assert.Single(sent);
                _wel = false;
                break;
            case 0x05:
                Assert.Equal(2, sent.Length);
                bytes[1] = (byte)(BlockProtect << 2 | (_wel ? 0x02 : 0));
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
                if (_wel)
                {
                    var address = Address(sent);
                    var stored = false;
                    for (var i = header; i < sent.Length; i++)
                    {
                        var at = (address + i - header) % Memory.Length;
                        if (!Protected(at))
                        {
                            Memory[at] = sent[i];
                            stored = true;
                        }
                    }

                    Writes += stored ? 1 : 0;
                }

                _wel = false;                           // at chip select's rise after a WRITE, stored or not
                break;
            }

            default:
                Assert.Fail($"op-code {sent[0]:X2}h is not one the driver sends");
                break;
        }
    }

    public void Enable(bool high) => Log.Add(high ? "enable high" : "enable low");

    public void Wait(int microseconds) => Assert.Fail("the driver never waits");

    private bool Protected(int address) => BlockProtect switch
    {
        1 => address >= Memory.Length / 4 * 3,
        2 => address >= Memory.Length / 2,
        3 => true,
        _ => false,
    };

    private int Address(byte[] sent) => AddressBytes switch
    {
        1 => (sent[0] & 0x08) << 5 | sent[1],
        2 => (sent[1] << 8 | sent[2]) & (Memory.Length - 1),
        _ => (sent[1] << 16 | sent[2] << 8 | sent[3]) & (Memory.Length - 1),
    };
}
