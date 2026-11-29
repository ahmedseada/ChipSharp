using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Rc522 on .NET: its logic, Rc522Core, over a model of an MFRC522 and its cards
/// (<see cref="Rc522Model"/>, which decodes each SPI frame as the data sheet has it). The reset and the settings of
/// PCD_Init, the version of NXP's chips and of clones, no chip; REQA and WUPA; the cascade levels of a 4-, 7- and
/// 10-byte UID; no card, two cards colliding, an answer with a wrong CRC_A; MIFARE Classic's authentication with the
/// right key and a wrong one, a read and a write, a trailer refused, StopCrypto; HLTA. CRC_A against ISO/IEC 14443-3's
/// check values and a bit-by-bit model of annex B. And the part itself: its size and members, made with default it
/// finds no chip, made with pins it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class Rc522LogicTests
{
    private static readonly byte[] Uid4 = [0x01, 0x02, 0x03, 0x04];
    private static readonly byte[] Uid7 = [0x04, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66];
    private static readonly byte[] Uid10 = [0x04, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99];
    private static readonly byte[] DefaultKey = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

    [Theory]
    [InlineData(new byte[] { 0x00, 0x00 }, 0x1EA0)]
    [InlineData(new byte[] { 0x12, 0x34 }, 0xCF26)]
    [InlineData(new byte[] { 0x50, 0x00 }, 0xCD57)]                                   // HLTA
    [InlineData(new byte[] { 0x30, 0x04 }, 0xEE26)]                                   // READ block 4
    [InlineData(new byte[] { 0x93, 0x70, 0x01, 0x02, 0x03, 0x04, 0x04 }, 0x258E)]     // SELECT 01 02 03 04
    public void CrcA_gives_the_standards_check_values(byte[] data, int crc)
    {
        Assert.Equal(crc, Rc522.CrcA(data));
        Assert.Equal(crc, Rc522Model.CrcBits(data));
    }

    [Fact]
    public void CrcA_a_byte_at_a_time_is_annex_Bs_CRC_bit_by_bit_for_any_bytes()
    {
        var random = new Random(14443);
        Assert.Equal(0x6363, Rc522.CrcA([]));
        for (var length = 1; length < 40; length++)
        {
            var data = new byte[length];
            random.NextBytes(data);
            Assert.Equal(Rc522Model.CrcBits(data), Rc522.CrcA(data));

            // the bytes and their CRC_A, low byte first, give 0 as the residue's check
            var crc = Rc522.CrcA(data);
            Assert.Equal(0, Rc522.CrcA([.. data, (byte)crc, (byte)(crc >> 8)]));
        }
    }

    [Fact]
    public void Bcc_is_the_XOR_of_the_four_bytes_and_the_trailers_are_the_last_block_of_each_sector()
    {
        Assert.Equal(0x04, Rc522.Bcc(Uid4));
        Assert.Equal(0x88 ^ 0x04 ^ 0x11 ^ 0x22, Rc522.Bcc([0x88, 0x04, 0x11, 0x22]));
        Assert.Equal([3, 7, 11, 63, 127, 143, 159, 255],
            Enumerable.Range(0, 256).Where(Rc522.IsTrailer).Where(b => b is < 12 or 63 or 127 or > 128 and < 160 or 255));
        Assert.Equal(32 + 8, Enumerable.Range(0, 256).Count(Rc522.IsTrailer));   // a 4K: 32 sectors of 4, 8 of 16
    }

    [Fact]
    public void Open_resets_the_chip_and_sets_it_up_as_PCD_Init_does_with_the_antenna_on()
    {
        var chip = new Rc522Model(version: 0x92) { StartReads = 2 };
        var reader = new Rc522Core<FakeSpi>(new FakeSpi(chip));

        Assert.True(reader.Open());

        Assert.Equal(0x92, reader.Version);
        Assert.Equal(0x00, chip[Rc522Model.TxModeReg]);
        Assert.Equal(0x00, chip[Rc522Model.RxModeReg]);
        Assert.Equal(0x26, chip[Rc522Model.ModWidthReg]);
        Assert.Equal(0x80, chip[Rc522Model.TModeReg]);
        Assert.Equal(0xA9, chip[Rc522Model.TPrescalerReg]);
        Assert.Equal(0x03E8, chip[Rc522Model.TReloadRegH] << 8 | chip[Rc522Model.TReloadRegL]);
        Assert.Equal(0x40, chip[Rc522Model.TxAskReg]);
        Assert.Equal(0x3D, chip[Rc522Model.ModeReg]);
        Assert.Equal(0x00, chip[Rc522Model.CollReg] & 0x80);
        Assert.Equal(0x83, chip[Rc522Model.TxControlReg]);   // its reset value 0x80, and both antenna drivers

        // the reset pin low then high, SoftReset (CommandReg 0x01 << 1 = 0x02, then 0x0F), and waits until PowerDown
        // clears: two reads still showed it
        Assert.Equal(["RST low", "wait 10", "RST high", "wait 50000", "020F", "wait 50000", "8200", "wait 50000",
            "8200", "wait 50000", "8200"], chip.Log.Take(11));
        // a register read is its address byte (reg << 1 | 0x80) and a 0x00; VersionReg 0x37 reads 0x6E
        Assert.Contains("EE00", chip.Log);
    }

    [Theory]
    [InlineData(0x91)]
    [InlineData(0x92)]
    [InlineData(0x88)]
    [InlineData(0x12)]
    [InlineData(0xB2)]
    public void Open_takes_NXPs_versions_and_the_clones_and_keeps_the_version(int version)
    {
        var reader = new Rc522Core<FakeSpi>(new FakeSpi(new Rc522Model((byte)version)));
        Assert.True(reader.Open());
        Assert.Equal(version, reader.Version);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFF)]
    public void With_no_chip_Open_says_false_and_every_other_call_false_before_it(int level)
    {
        var chip = new Rc522Model { Absent = (byte)level };
        var reader = new Rc522Core<FakeSpi>(new FakeSpi(chip));

        Assert.False(reader.Present());
        Assert.False(reader.ReadUid(new byte[10], out var length));
        Assert.Equal(0, length);
        Assert.False(reader.Halt());
        Assert.False(reader.Authenticate(4, DefaultKey, Uid4));
        Assert.False(reader.Read(4, new byte[16]));
        Assert.False(reader.Write(4, new byte[16]));
        reader.StopCrypto();
        Assert.Empty(chip.Log);                                        // nothing sent before Open

        Assert.False(reader.Open());
        Assert.Equal(0, reader.Version);
        Assert.False(reader.Present());
    }

    [Fact]
    public void A_card_with_a_4_byte_UID_answers_REQA_and_one_cascade_level_selects_it()
    {
        var (chip, reader) = Opened(new Rc522Model.Card(Uid4));
        Span<byte> uid = stackalloc byte[10];

        Assert.True(reader.Present());
        Assert.True(reader.ReadUid(uid, out var length));

        Assert.Equal(4, length);
        Assert.Equal(Uid4, uid[..4].ToArray());
        Assert.Equal(0x08, reader.Sak);
        Assert.Equal("active", chip.Cards[0].State);
        Assert.Equal(
            [
                [0x26],                                                    // REQA, 7 bits
                [0x93, 0x20],                                              // ANTICOLLISION, cascade level 1
                [0x93, 0x70, 0x01, 0x02, 0x03, 0x04, 0x04, 0x8E, 0x25],    // SELECT, the BCC and the CRC_A
            ],
            chip.Sent);
    }

    [Fact]
    public void A_7_byte_UID_comes_in_two_levels_after_the_cascade_tag_and_a_10_byte_one_in_three()
    {
        var (chip, reader) = Opened(new Rc522Model.Card(Uid7, sak: 0x00));
        var uid = new byte[10];
        Assert.True(reader.Present());
        Assert.True(reader.ReadUid(uid, out var length));
        Assert.Equal(7, length);
        Assert.Equal(Uid7, uid[..7]);
        Assert.Equal(0x00, reader.Sak);                                    // an Ultralight
        Assert.Equal([0x26, 0x93, 0x93, 0x95, 0x95], chip.Sent.Select(frame => (int)frame[0]));
        Assert.Equal([0x88, 0x04, 0x11, 0x22], chip.Sent[2][2..6]);       // the cascade tag, then the first three

        (chip, reader) = Opened(new Rc522Model.Card(Uid10, sak: 0x20));
        Assert.True(reader.Present());
        Assert.True(reader.ReadUid(uid, out length));
        Assert.Equal(10, length);
        Assert.Equal(Uid10, uid);
        Assert.Equal(0x20, reader.Sak);
        Assert.Equal([0x26, 0x93, 0x93, 0x95, 0x95, 0x97, 0x97], chip.Sent.Select(frame => (int)frame[0]));
    }

    [Fact]
    public void A_UID_longer_than_the_span_says_false()
    {
        var (_, reader) = Opened(new Rc522Model.Card(Uid7));
        Assert.True(reader.Present());
        Assert.False(reader.ReadUid(new byte[4], out var length));
        Assert.Equal(0, length);
    }

    [Fact]
    public void With_no_card_REQA_runs_into_the_chips_timer_and_Present_and_ReadUid_say_false()
    {
        var (chip, reader) = Opened();

        Assert.False(reader.Present());
        Assert.False(reader.ReadUid(new byte[10], out _));
        Assert.Equal([[0x26], [0x93, 0x20]], chip.Sent);
        Assert.DoesNotContain(chip.Log, line => line == "wait 100");    // the TimerIRq ended each wait at once
    }

    [Fact]
    public void Two_cards_collide_in_ANTICOLLISION_and_ReadUid_says_false()
    {
        var (_, reader) = Opened(new Rc522Model.Card(Uid4), new Rc522Model.Card([0x11, 0x22, 0x33, 0x44]));

        Assert.True(reader.Present());                                     // the same ATQA from both
        Assert.False(reader.ReadUid(new byte[10], out _));

        // cards of different types collide in the ATQA too: a card is still there
        var (_, mixed) = Opened(new Rc522Model.Card(Uid4), new Rc522Model.Card(Uid7));
        Assert.True(mixed.Present());
        Assert.False(mixed.ReadUid(new byte[10], out _));
    }

    [Fact]
    public void An_answer_with_a_wrong_CRC_A_says_false_in_SELECT_and_in_READ()
    {
        var card = new Rc522Model.Card(Uid4) { BadCrc = true };
        var (_, reader) = Opened(card);
        Assert.True(reader.Present());
        Assert.False(reader.ReadUid(new byte[10], out _));

        var good = new Rc522Model.Card(Uid4);
        var (_, other) = Opened(good);
        Assert.True(other.Present() && other.ReadUid(new byte[10], out _) && other.Authenticate(4, DefaultKey, Uid4));
        good.BadCrc = true;
        Assert.False(other.Read(4, new byte[16]));
    }

    [Fact]
    public void A_MIFARE_Classic_block_reads_and_writes_after_the_right_key_and_the_write_is_on_the_card()
    {
        var card = new Rc522Model.Card(Uid4);
        card.Blocks[4] = [.. Enumerable.Range(0x40, 16).Select(b => (byte)b)];
        var (chip, reader) = Opened(card);
        Span<byte> uid = stackalloc byte[10];
        Assert.True(reader.Present());
        Assert.True(reader.ReadUid(uid, out var length));

        Assert.True(reader.Authenticate(4, DefaultKey, uid[..length]));
        Assert.Equal(0x08, chip[Rc522Model.Status2Reg] & 0x08);           // MFCrypto1On
        var data = new byte[16];
        Assert.True(reader.Read(4, data));
        Assert.Equal(card.Blocks[4], data);
        Assert.Equal([0x30, 0x04, 0x26, 0xEE], chip.Sent[^1]);            // READ 4 and its CRC_A

        byte[] written = [.. "ChipSharp RC522!"u8];
        Assert.True(reader.Write(5, written));
        Assert.Equal(written, card.Blocks[5]);
        Assert.Equal([0xA0, 0x05], chip.Sent[^2][..2]);
        Assert.Equal([.. written, .. Crc(written)], chip.Sent[^1]);       // the data and its CRC_A, low byte first
        Assert.True(reader.Read(5, data));
        Assert.Equal(written, data);

        // a sector trailer only when the call says so; a span of 15 neither; then the crypto off
        Assert.False(reader.Write(7, written));
        Assert.Equal(new byte[] { 0xFF, 0x07, 0x80, 0x69 }, card.Blocks[7][6..10]);
        Assert.False(reader.Write(4, written.AsSpan(0, 15)));
        Assert.False(reader.Read(4, new byte[15]));
        Assert.True(reader.Write(7, card.Blocks[7], trailer: true));
        reader.StopCrypto();
        Assert.Equal(0, chip[Rc522Model.Status2Reg] & 0x08);
        Assert.False(reader.Read(4, data));                                // not authenticated: a NAK
    }

    [Fact]
    public void Key_B_authenticates_and_a_wrong_key_says_false_and_reads_nothing()
    {
        var card = new Rc522Model.Card(Uid7, sak: 0x08);
        card.Blocks[11].AsSpan(10).Fill(0xA5);                            // sector 2's key B
        var (chip, reader) = Opened(card);
        var uid = new byte[10];
        Assert.True(reader.Present());
        Assert.True(reader.ReadUid(uid, out var length));

        Assert.False(reader.Authenticate(8, [1, 2, 3, 4, 5, 6], uid.AsSpan(0, length)));
        Assert.Equal(0, chip[Rc522Model.Status2Reg] & 0x08);
        Assert.False(reader.Read(8, new byte[16]));

        // the card stopped answering: select it again, with key B this time; the UID's last four bytes go with it
        Assert.True(reader.Present(wake: true) && reader.ReadUid(uid, out length));
        Assert.True(reader.Authenticate(8, [0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5], uid.AsSpan(0, length), keyB: true));
        Assert.True(reader.Read(9, new byte[16]));

        Assert.False(reader.Authenticate(8, DefaultKey.AsSpan(0, 5), uid));   // a key of 5 bytes
        Assert.False(reader.Authenticate(8, DefaultKey, uid.AsSpan(0, 3)));   // a UID of 3
        Assert.False(reader.Authenticate(256, DefaultKey, uid));
    }

    [Fact]
    public void Halt_is_HLTA_which_the_card_does_not_answer_and_then_only_WUPA_wakes_it()
    {
        var (chip, reader) = Opened(new Rc522Model.Card(Uid4));
        Assert.True(reader.Present() && reader.ReadUid(new byte[10], out _));

        Assert.True(reader.Halt());
        Assert.Equal([0x50, 0x00, 0x57, 0xCD], chip.Sent[^1]);
        Assert.Equal("halt", chip.Cards[0].State);
        Assert.False(reader.Present());
        Assert.True(reader.Present(wake: true));
        Assert.Equal([0x52], chip.Sent[^1]);
    }

    [Fact]
    public void The_part_is_a_struct_of_its_core_with_the_members_the_README_lists()
    {
        Assert.Equal(5, Unsafe.SizeOf<Rc522>());
        Assert.Equal(3, Unsafe.SizeOf<SpiDevice>());
        Assert.NotNull(typeof(SpiDevice).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 reset = -1)", "Authenticate(Int32 block, ReadOnlySpan`1 key, ReadOnlySpan`1 uid, Boolean keyB = False)",
                "Bcc(ReadOnlySpan`1 bytes)", "CrcA(ReadOnlySpan`1 data)", "Halt()", "IsTrailer(Int32 block)", "Open()",
                "Present(Boolean wake = False)", "Read(Int32 block, Span`1 data)", "ReadUid(Span`1 uid, Int32& length)",
                "StopCrypto()", "Write(Int32 block, ReadOnlySpan`1 data, Boolean trailer = False)", "get_Sak()", "get_Version()",
            ],
            RadioMembers.Of(typeof(Rc522)));
        var core = typeof(Rc522Core<>).GetGenericArguments()[0];
        Assert.True(core.GenericParameterAttributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(ISpiDevice)], core.GetGenericParameterConstraints().Where(t => t.IsInterface));
    }

    [Fact]
    public void Made_with_default_it_finds_no_chip_on_dotnet_and_made_with_pins_it_reaches_Pin_which_runs_on_a_chip()
    {
        var none = default(Rc522);
        Assert.False(none.Open());                                     // zeros back, no wait: no hardware reached
        Assert.False(none.Present());

        var error = Assert.Throws<PlatformNotSupportedException>(() => new Rc522(bus: 0, cs: 17, reset: 20));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET", error.Message);
    }

    private static (Rc522Model Chip, Rc522Core<FakeSpi> Reader) Opened(params Rc522Model.Card[] cards)
    {
        var chip = new Rc522Model();
        chip.Cards.AddRange(cards);
        var reader = new Rc522Core<FakeSpi>(new FakeSpi(chip));
        Assert.True(reader.Open());
        chip.Sent.Clear();
        return (chip, reader);
    }

    private static byte[] Crc(byte[] data)
    {
        var crc = Rc522Model.CrcBits(data);
        return [(byte)crc, (byte)(crc >> 8)];
    }
}

/// <summary>The public members of the radio parts, for their tests.</summary>
internal static class RadioMembers
{
    /// <summary>The public members a type declares, as "Name(Type name = default, ...)", in order.</summary>
    public static IEnumerable<string> Of(Type type)
    {
        static string Signature(MethodBase method) =>
            $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}" +
                (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})";
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetConstructors().Cast<MethodBase>().Concat(type.GetMethods(Declared)).Select(Signature)
            .Order(StringComparer.Ordinal);
    }
}
