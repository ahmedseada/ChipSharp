using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' SdCardSdio on .NET (S1): its logic, SdCardSdioCore, over a model of a card on a fake ISdBus
/// (<see cref="FakeSdCard"/>): the start-up in its order (CMD0, CMD8, CMD55 and ACMD41 until the card has started, CMD2,
/// CMD3, CMD9, CMD7, ACMD6 and the bus's four lines, CMD16 on a card of standard capacity) below 400 kHz until then and at
/// the card's frequency after; the block's number as the address on a card of high capacity and its first byte's on one of
/// standard capacity; each result of the bus as the error it is; no card; a block past the end; a write's wait and a
/// failed block's recovery.
/// </summary>
public sealed class SdCardSdioLogicTests
{
    [Fact]
    public void An_SDHC_card_starts_in_the_order_below_400_kHz_then_runs_four_lines_at_25_MHz()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 1024 * 8) { StartPolls = 3 };
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));

        Assert.True(sd.Open(), sd.Error.ToString());

        Assert.Equal((SdCardType.Sdhc, 8192u, SdError.None), (sd.Type, sd.BlockCount, sd.Error));
        Assert.True(sd.HighCapacity);
        Assert.Equal(
            [
                "CMD0", "CMD8 1AA", "CMD55 0", "ACMD41 40FF8000", "CMD55 0", "ACMD41 40FF8000", "CMD55 0", "ACMD41 40FF8000",
                "CMD2", "CMD3", "CMD9 12340000", "CMD7 12340000", "CMD55 12340000", "ACMD6 2", "width 4", "clock 25000000",
                "CMD13 12340000",
            ],
            card.Log.Where(line => !line.StartsWith("clock 390000", StringComparison.Ordinal)));
        // the first clock is the slow one, and every command before the 4-bit switch went at it
        Assert.Equal("clock 390000", card.Log[0]);
        Assert.All(card.Commands.TakeWhile(command => command.Name != "CMD13"), command => Assert.Equal(390_000, command.Hertz));
    }

    [Fact]
    public void A_standard_capacity_card_gets_CMD16_and_its_blocks_byte_addresses()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdsc, blocks: 4096);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card), frequency: 12_000_000);
        Span<byte> block = stackalloc byte[512];

        Assert.True(sd.Open(), sd.Error.ToString());
        Assert.True(sd.ReadBlock(5, block));

        Assert.Equal((SdCardType.Sdsc, 4096u), (sd.Type, sd.BlockCount));
        Assert.False(sd.HighCapacity);
        Assert.Contains("CMD16 200", card.Log);
        Assert.Equal(card.Log.IndexOf("width 4") + 1, card.Log.IndexOf("CMD16 200"));
        Assert.Contains("clock 12000000", card.Log);
        Assert.Equal("CMD17 A00", card.Log[^1]);            // block 5: its first byte, 5 * 512
        Assert.Equal(5, block[0]);
    }

    [Fact]
    public void A_high_capacity_card_reads_and_writes_by_the_blocks_number()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 2048);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));
        Span<byte> block = stackalloc byte[512];
        block.Fill(0x5A);

        Assert.True(sd.Open());
        Assert.True(sd.WriteBlock(9, block));
        Assert.Contains("CMD24 9", card.Log);
        Assert.Equal("CMD13 12340000", card.Log[^1]);       // and the write waited for the card to be ready
        block.Clear();
        Assert.True(sd.ReadBlock(9, block));
        Assert.Equal("CMD17 9", card.Log[^1]);
        Assert.Equal(0x5A, block[100]);
    }

    [Fact]
    public void A_card_of_version_1_does_not_answer_CMD8_and_is_asked_ACMD41_without_HCS()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Version1, blocks: 4096);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));

        Assert.True(sd.Open(), sd.Error.ToString());

        Assert.Equal(SdCardType.Sd1, sd.Type);
        Assert.Contains("ACMD41 FF8000", card.Log);
        Assert.DoesNotContain("ACMD41 40FF8000", card.Log);
        Assert.Contains("CMD16 200", card.Log);
    }

    [Fact]
    public void No_card_is_NoCard_whether_the_bus_does_not_open_or_nothing_answers()
    {
        var closed = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(new FakeSdCard(FakeSdCard.Kind.None, 0) { BusOpens = false }));
        var silent = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(new FakeSdCard(FakeSdCard.Kind.None, 0)));
        Span<byte> block = stackalloc byte[512];

        Assert.False(closed.Open());
        Assert.Equal(SdError.NoCard, closed.Error);
        Assert.False(silent.Open());
        Assert.Equal((SdError.NoCard, SdBusResult.NoResponse, SdCardType.None, 0u),
            (silent.Error, silent.Result, silent.Type, silent.BlockCount));
        Assert.False(silent.ReadBlock(0, block));
        Assert.Equal(SdError.NotOpen, silent.Error);
    }

    [Fact]
    public void A_block_past_the_end_and_a_span_not_512_long_are_refused_before_the_bus()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 1024);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));
        Assert.True(sd.Open());
        var commands = card.Log.Count;
        Span<byte> block = stackalloc byte[512];

        Assert.False(sd.ReadBlock(1024, block));
        Assert.Equal(SdError.OutOfRange, sd.Error);
        Assert.False(sd.WriteBlock(5, block[..100]));
        Assert.Equal(SdError.BadLength, sd.Error);
        Assert.Equal(commands, card.Log.Count);
        Assert.True(sd.ReadBlock(1023, block));
        Assert.Equal(SdError.None, sd.Error);
    }

    [Theory]
    [InlineData(SdBusResult.DataCrc, SdError.Crc)]
    [InlineData(SdBusResult.ResponseCrc, SdError.Crc)]
    [InlineData(SdBusResult.DataTimeout, SdError.Timeout)]
    [InlineData(SdBusResult.Busy, SdError.Timeout)]
    [InlineData(SdBusResult.NoResponse, SdError.NoCard)]
    public void Each_result_of_the_bus_on_a_block_is_the_error_it_names_and_the_card_is_brought_back(SdBusResult result,
        SdError error)
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 1024);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));
        Assert.True(sd.Open());
        Span<byte> block = stackalloc byte[512];

        card.NextBlock = result;
        Assert.False(sd.ReadBlock(3, block));

        Assert.Equal((error, result), (sd.Error, sd.Result));
        Assert.Equal("CMD13 12340000", card.Log[^1]);       // where the card is, asked after the block
        Assert.True(sd.ReadBlock(4, block));                // and the next block works
        Assert.Equal((SdError.None, SdBusResult.Done), (sd.Error, sd.Result));
    }

    [Fact]
    public void The_cards_own_status_says_out_of_range_and_write_protected_and_a_card_still_sending_is_stopped()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 1024);
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));
        Assert.True(sd.Open());
        Span<byte> block = stackalloc byte[512];

        card.NextStatus = 1u << 31;                         // OUT_OF_RANGE
        Assert.False(sd.ReadBlock(7, block));
        Assert.Equal(SdError.OutOfRange, sd.Error);

        card.NextStatus = 1u << 26;                         // WP_VIOLATION
        Assert.False(sd.WriteBlock(7, block));
        Assert.Equal(SdError.WriteError, sd.Error);

        // a block lost while the card still sends: CMD13 says data, CMD12 stops it
        card.NextBlock = SdBusResult.DataCrc;
        card.StateAfterFailure = 5;
        Assert.False(sd.ReadBlock(8, block));
        Assert.Contains("CMD12 0", card.Log);
        Assert.True(sd.ReadBlock(8, block));
    }

    [Fact]
    public void A_card_that_never_starts_up_times_out_after_its_two_seconds()
    {
        var card = new FakeSdCard(FakeSdCard.Kind.Sdhc, blocks: 1024) { StartPolls = int.MaxValue };
        var sd = new SdCardSdioCore<FakeSdBus>(new FakeSdBus(card));

        Assert.False(sd.Open());

        Assert.Equal(SdError.Timeout, sd.Error);
        Assert.InRange(card.Waited, 2_000_000, 4_500_000);   // 1 ms a step, at least 2 s
    }
}

/// <summary>
/// The fake bus: a struct, as SdCardSdioCore takes its bus, over the card it shares (the core keeps the bus in a readonly
/// field, so the state is the card's).
/// </summary>
internal readonly struct FakeSdBus(FakeSdCard card) : ISdBus
{
    public bool Open() => card.Open();

    public int Clock(int hertz) => card.Clock(hertz);

    public void Width(int lines) => card.Log.Add($"width {lines}");

    public SdBusResult Command(int index, uint argument, SdResponse response) => card.Command(index, argument, response);

    public uint Response(int word) => card.Answer[word];

    public SdBusResult Read(int index, uint argument, Span<byte> block) => card.Read(index, argument, block);

    public SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block) => card.Write(index, argument, block);

    public void Delay(int microseconds) => card.Waited += microseconds;
}

/// <summary>
/// A model of an SD card on the bus, as SdCardSdioCore's sources describe one: it answers CMD8 with its pattern (not a
/// card of version 1), ACMD41 with its OCR (started after <see cref="StartPolls"/> asks, CCS on a card of high
/// capacity), CMD3 with its address 0x1234, CMD9 with a CSD of version 2 or 1 for its size, and R1 with its state (transfer,
/// ready for data); it keeps 512-byte blocks by the address the driver gives, and a log of what the driver did.
/// </summary>
internal sealed class FakeSdCard(FakeSdCard.Kind kind, uint blocks)
{
    public enum Kind
    {
        None,
        Version1,
        Sdsc,
        Sdhc,
    }

    private const uint Rca = 0x1234;
    private const uint Ready = (1u << 8) | (4u << 9);       // READY_FOR_DATA, CURRENT_STATE tran

    private readonly Dictionary<uint, byte[]> _blocks = [];
    private int _hertz;
    private int _polls;
    private bool _application;
    private int _state = 4;

    public List<string> Log { get; } = [];

    public List<(string Name, int Hertz)> Commands { get; } = [];

    public uint[] Answer { get; } = new uint[4];

    public bool BusOpens { get; init; } = true;

    public int StartPolls { get; init; } = 1;

    public long Waited { get; set; }

    /// <summary>What the next block's transfer says (Done for a good one).</summary>
    public SdBusResult NextBlock { get; set; }

    /// <summary>The status the next block's command answers with.</summary>
    public uint NextStatus { get; set; }

    /// <summary>The state a failed block leaves the card in (4 transfer, 5 sending data).</summary>
    public int StateAfterFailure { get; set; } = 4;

    public bool Open() => BusOpens;

    public int Clock(int hertz)
    {
        _hertz = hertz;
        Log.Add($"clock {hertz}");
        return hertz;
    }

    public SdBusResult Command(int index, uint argument, SdResponse response)
    {
        var name = (_application && index != 55 ? "ACMD" : "CMD") + index;
        Log.Add(index is 0 or 2 or 3 ? name : $"{name} {argument:X}");
        Commands.Add((name, _hertz));
        var application = _application;
        _application = false;
        Array.Clear(Answer);
        if (kind == Kind.None)
        {
            return SdBusResult.NoResponse;
        }

        switch (application && index != 55 ? 100 + index : index)
        {
            case 0:
                _polls = 0;
                return SdBusResult.Done;
            case 8 when kind == Kind.Version1:
                return SdBusResult.NoResponse;
            case 8:
                Answer[0] = argument & 0xFFF;
                return SdBusResult.Done;
            case 55:
                _application = true;
                Answer[0] = Ready | (1u << 5);              // APP_CMD
                return SdBusResult.Done;
            case 141:
                Answer[0] = 0x00FF8000 | (++_polls >= StartPolls ? 1u << 31 : 0)
                    | (kind == Kind.Sdhc && (argument & 0x40000000) != 0 ? 0x40000000u : 0);
                return SdBusResult.Done;
            case 2:
                Answer[3] = 0x03534453;                     // a CID: its maker, "SD", ...
                return SdBusResult.Done;
            case 3:
                Answer[0] = (Rca << 16) | 0x0500;
                return SdBusResult.Done;
            case 9:
                Csd();
                return SdBusResult.Done;
            case 12:
                _state = 4;
                Answer[0] = Ready;
                return SdBusResult.Done;
            case 13:
                Answer[0] = (1u << 8) | ((uint)_state << 9);
                _state = 4;
                return SdBusResult.Done;
            default:
                Answer[0] = Ready;
                return SdBusResult.Done;
        }
    }

    public SdBusResult Read(int index, uint argument, Span<byte> block)
    {
        Log.Add($"CMD{index} {argument:X}");
        if (Failed() is { } result)
        {
            return result;
        }

        if (_blocks.TryGetValue(argument, out var data))
        {
            data.CopyTo(block);
        }
        else
        {
            block.Fill((byte)(kind == Kind.Sdhc ? argument : argument >> 9));
        }

        return SdBusResult.Done;
    }

    public SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block)
    {
        Log.Add($"CMD{index} {argument:X}");
        if (Failed() is { } result)
        {
            return result;
        }

        _blocks[argument] = block.ToArray();
        return SdBusResult.Done;
    }

    /// <summary>The block's command's answer, and its result when it fails.</summary>
    private SdBusResult? Failed()
    {
        Answer[0] = Ready | NextStatus;
        var status = NextStatus;
        var result = NextBlock;
        NextStatus = 0;
        NextBlock = SdBusResult.Done;
        if (result != SdBusResult.Done || status != 0)
        {
            _state = StateAfterFailure;
            StateAfterFailure = 4;
            return result;
        }

        return null;
    }

    /// <summary>The CSD in R2's words (its bits 127 to 96 in word 3): version 2 (C_SIZE) for SDHC, version 1 for the others.</summary>
    private void Csd()
    {
        Span<byte> csd = stackalloc byte[16];
        if (kind == Kind.Sdhc)
        {
            var units = blocks / 1024 - 1;                  // (C_SIZE + 1) * 512 KB
            csd[0] = 0x40;
            csd[7] = (byte)((units >> 16) & 0x3F);
            csd[8] = (byte)(units >> 8);
            csd[9] = (byte)units;
        }
        else
        {
            // READ_BL_LEN 9 (512 bytes), C_SIZE_MULT 7 (512), C_SIZE + 1 = blocks / 512
            var size = blocks / 512 - 1;
            csd[5] = 0x09;
            csd[6] = (byte)((size >> 10) & 0x03);
            csd[7] = (byte)(size >> 2);
            csd[8] = (byte)((size & 0x03) << 6);
            csd[9] = 0x03;
            csd[10] = 0x80;
        }

        for (var i = 0; i < 16; i++)
        {
            Answer[3 - (i >> 2)] |= (uint)csd[i] << (24 - 8 * (i & 3));
        }
    }
}
