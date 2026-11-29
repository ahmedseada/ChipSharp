using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using ChipSharp.Backend.Llvm;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' SdCard, the SPI-mode SD card driver, on .NET: a struct of 16 bytes with short names; the
/// protocol's pieces, public static methods that touch no hardware, against the SD Association's Physical Layer
/// Simplified Specification 9.10 (its CMD0, CMD8 and CMD17 CRC7s and its 512 x 0xFF CRC16, section 4.5) and against
/// the specification's formulas worked out here another way (the CRCs as the polynomial division they are, the CSD's
/// fields packed bit by bit); the hardware path, which on .NET reaches the chip-only Pin, and a card made with default,
/// which touches nothing; and what ChipSharp compiles of it: no heap, for a chip without one, over Spi, Pin and Timing
/// alone, nothing of it in a program that does not use it. The SPI conversation itself is proven by building it for
/// each chip (<see cref="SdCardBuildTests"/> and the chip folders' SdCard*BuildTests): no simulator here has an SD card.
/// </summary>
public sealed class SdCardLibraryTests : IDisposable
{
    // the specification's sample CSDs (handoff 4.6.7): a 1 GB-class SDSC (version 1.0) and an 8 GB-class SDHC (2.0)
    private static readonly byte[] CsdVersion1 = [0x00, 0x26, 0x00, 0x32, 0x5B, 0x59, 0x83, 0xBF, 0xFF, 0xDB, 0xFF, 0x80, 0x0A, 0x40, 0x00, 0x9D];
    private static readonly byte[] CsdVersion2 = [0x40, 0x0E, 0x00, 0x32, 0x5B, 0x59, 0x00, 0x00, 0x3B, 0x37, 0x7F, 0x80, 0x0A, 0x40, 0x00, 0x67];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void SdCard_is_a_struct_of_16_bytes_that_opens_reads_and_writes_blocks_and_gives_the_protocols_pieces()
    {
        var type = typeof(SdCard);
        Assert.Equal("ChipSharp.Components", type.Namespace);
        Assert.True(type.IsValueType);
        Assert.Equal(16, Unsafe.SizeOf<SdCard>());
        Assert.Contains(typeof(IBlockDevice), type.GetInterfaces());
        Assert.DoesNotContain(type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic),
            field => !field.IsLiteral);

        static string Signature(MethodBase method) =>
            $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}" +
                (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})";
        Assert.Equal(
            [".ctor(Int32 bus, Int32 sck, Int32 tx, Int32 rx, Int32 chipSelect, Int32 frequency = 4000000, Boolean crc = False)"],
            type.GetConstructors().Select(Signature));
        Assert.Equal(
            ["Open()", "ReadBlock(UInt32 block, Span`1 data)", "WriteBlock(UInt32 block, ReadOnlySpan`1 data)"],
            type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName).Select(Signature).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "Accepted(ReadOnlySpan`1 r7)", "Address(UInt32 block, Boolean highCapacity)", "Blocks(ReadOnlySpan`1 csd)",
                "Crc16(ReadOnlySpan`1 data)", "Crc7(ReadOnlySpan`1 bytes)", "DataResponse(Byte token)",
                "ErrorToken(Byte token)", "Frame(Int32 command, UInt32 argument, Span`1 frame)", "Kind(ReadOnlySpan`1 ocr)",
                "Response(Byte r1)",
            ],
            type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(Signature)
                .Order(StringComparer.Ordinal));
        Assert.Equal(["BlockCount: UInt32", "Error: SdError", "HighCapacity: Boolean", "Type: SdCardType"],
            type.GetProperties().Select(p => $"{p.Name}: {p.PropertyType.Name}").Order(StringComparer.Ordinal));
        Assert.All(type.GetProperties(), property => Assert.False(property.CanWrite));

        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(SdCardType)));
        Assert.Equal(["None 0", "Sd1 1", "Sdsc 2", "Sdhc 3"],
            Enum.GetValues<SdCardType>().Select(value => $"{value} {(int)value}"));
        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(SdError)));
        Assert.Equal(
            [
                "None 0", "NotOpen 1", "NoCard 2", "Unusable 3", "Timeout 4", "Crc 5", "Rejected 6", "WriteError 7",
                "OutOfRange 8", "BadLength 9",
            ],
            Enum.GetValues<SdError>().Select(value => $"{value} {(int)value}"));
    }

    /// <summary>
    /// Each command the driver sends, as its 6 bytes; CMD0's and CMD8's are the specification's own (sections 4.5 and
    /// 7.2.2: "0x40,0x0,0x0,0x0,0x0,0x95"; CMD8's CRC 0x87, which SdFat, Arduino's SD and FatFs send too), CMD17's
    /// CRC7 the specification's example (0101010), the others worked out with its polynomial.
    /// </summary>
    [Theory]
    [InlineData(0, 0u, "40 00 00 00 00 95")]           // GO_IDLE_STATE
    [InlineData(8, 0x1AAu, "48 00 00 01 AA 87")]       // SEND_IF_COND: 2.7-3.6 V, check pattern 0xAA
    [InlineData(55, 0u, "77 00 00 00 00 65")]          // APP_CMD
    [InlineData(41, 0x40000000u, "69 40 00 00 00 77")] // ACMD41 with HCS
    [InlineData(41, 0u, "69 00 00 00 00 E5")]          // ACMD41 of a version 1 card
    [InlineData(58, 0u, "7A 00 00 00 00 FD")]          // READ_OCR
    [InlineData(16, 512u, "50 00 00 02 00 15")]        // SET_BLOCKLEN 512
    [InlineData(59, 1u, "7B 00 00 00 01 83")]          // CRC_ON_OFF: on
    [InlineData(59, 0u, "7B 00 00 00 00 91")]          // CRC_ON_OFF: off
    [InlineData(9, 0u, "49 00 00 00 00 AF")]           // SEND_CSD
    [InlineData(13, 0u, "4D 00 00 00 00 0D")]          // SEND_STATUS
    [InlineData(17, 0u, "51 00 00 00 00 55")]          // READ_SINGLE_BLOCK of byte 0, or of block 0
    [InlineData(1, 0u, "41 00 00 00 00 F9")]           // SEND_OP_COND (MMC; the driver never sends it)
    public void Frame_writes_a_command_as_the_card_takes_it(int command, uint argument, string bytes)
    {
        Span<byte> frame = stackalloc byte[6];
        SdCard.Frame(command, argument, frame);

        Assert.Equal(bytes, Convert.ToHexString(frame).Chunk(2).Select(pair => new string(pair)).Aggregate((a, b) => $"{a} {b}"));
    }

    [Fact]
    public void Crc7_is_the_specifications_and_every_frame_ends_in_it_shifted_left_with_a_1()
    {
        // the specification's examples (section 4.5): CMD0 1001010, CMD17 0101010, the response to CMD17 0110011
        Assert.Equal(0b1001010, SdCard.Crc7([0x40, 0x00, 0x00, 0x00, 0x00]));
        Assert.Equal(0b0101010, SdCard.Crc7([0x51, 0x00, 0x00, 0x00, 0x00]));
        Assert.Equal(0b0110011, SdCard.Crc7([0x11, 0x00, 0x00, 0x09, 0x00]));
        Assert.Equal(0, SdCard.Crc7([]));

        // a CSD's last byte is the CRC7 of the other 15, shifted left with a 1
        Assert.Equal(CsdVersion1[15], (SdCard.Crc7(CsdVersion1.AsSpan(0, 15)) << 1) | 1);
        Assert.Equal(CsdVersion2[15], (SdCard.Crc7(CsdVersion2.AsSpan(0, 15)) << 1) | 1);

        // every command with arguments of every bit, against the remainder of M(x) * x^7 / (x^7 + x^3 + 1) worked out
        // as a division
        var random = new Random(1);
        Span<byte> frame = stackalloc byte[6];
        for (var command = 0; command < 64; command++)
        {
            foreach (var argument in new[] { 0u, 1u, 0x1AAu, 0x40000000u, 0xFFFFFFFFu, 0x80000000u, (uint)random.NextInt64(1L << 32) })
            {
                SdCard.Frame(command, argument, frame);
                var message = (ulong)(0x40 | command) << 32 | argument;
                Assert.Equal((byte)(0x40 | command), frame[0]);
                Assert.Equal(argument, (uint)(frame[1] << 24 | frame[2] << 16 | frame[3] << 8 | frame[4]));
                Assert.Equal(Remainder(message, 40, 0b1000_1001, 7), (ulong)SdCard.Crc7(frame[..5]));
                Assert.Equal((SdCard.Crc7(frame[..5]) << 1) | 1, frame[5]);
            }
        }

        // the command's index takes 6 bits: bit 7 is the start bit, 0, and bit 6 the transmission bit, 1
        SdCard.Frame(0xFF, 0, frame);
        Assert.Equal(0x7F, frame[0]);
    }

    [Fact]
    public void Crc16_is_CRC_16_XMODEM_as_the_specification_has_it()
    {
        // the specification's check value (section 4.5), and CRC-16/XMODEM's
        Assert.Equal(0x7FA1, SdCard.Crc16(Enumerable.Repeat((byte)0xFF, 512).ToArray()));
        Assert.Equal(0x0000, SdCard.Crc16(new byte[512]));
        Assert.Equal(0x31C3, SdCard.Crc16("123456789"u8));
        Assert.Equal(0x0000, SdCard.Crc16([]));

        // blocks of every kind, against the remainder of M(x) * x^16 / (x^16 + x^12 + x^5 + 1) worked out as a division
        var random = new Random(2);
        foreach (var length in new[] { 1, 2, 3, 16, 100, 512 })
        {
            var data = new byte[length];
            random.NextBytes(data);
            Assert.Equal(Remainder(new BigInteger(data, isUnsigned: true, isBigEndian: true), length * 8, 0x11021, 16),
                (ulong)SdCard.Crc16(data));
        }
    }

    [Fact]
    public void Blocks_counts_a_cards_blocks_from_its_CSD_of_version_1_or_2()
    {
        // the samples: (3839 + 1) * 2^(7 + 2) * 2^9 bytes; (15159 + 1) * 512 KB
        Assert.Equal(1_966_080u, SdCard.Blocks(CsdVersion1));
        Assert.Equal(15_523_840u, SdCard.Blocks(CsdVersion2));

        // version 1.0 of every size there is: C_SIZE [73:62], C_SIZE_MULT [49:47], READ_BL_LEN [83:80]; a 2 GB card
        // has blocks of 1024 bytes, and 4096 * 2^9 of them
        Assert.Equal(4_194_304u, SdCard.Blocks(Csd(0, (73, 62, 4095), (49, 47, 7), (83, 80, 10))));
        Assert.Equal(16u, SdCard.Blocks(Csd(0, (73, 62, 3), (49, 47, 0), (83, 80, 9))));
        var random = new Random(3);
        for (var i = 0; i < 200; i++)
        {
            var (size, multiplier, length) = (random.Next(4096), random.Next(8), random.Next(9, 12));
            Assert.Equal((ulong)(size + 1) << (multiplier + 2) << length >> 9,
                SdCard.Blocks(Csd(0, (73, 62, (ulong)size), (49, 47, (ulong)multiplier), (83, 80, (ulong)length))));
        }

        // version 2.0: C_SIZE [69:48], 22 bits, of 512 KB each: SDHC 0x001010 to 0x00FF5F, SDXC up to 0x3FFEFF (2 TB)
        foreach (var size in new ulong[] { 0x001010, 0x00FF5F, 0x00FFFF, 0x3FFEFF })
        {
            Assert.Equal((size + 1) * 1024, SdCard.Blocks(Csd(1, (69, 48, size))));
        }

        // no size: a CSD of version 3.0 (SDUC, which has no SPI mode) or 3 (reserved), too short, or one whose block
        // length is not 512, 1024 or 2048
        Assert.Equal(0u, SdCard.Blocks(Csd(2, (69, 48, 0x1000))));
        Assert.Equal(0u, SdCard.Blocks(Csd(3, (69, 48, 0x1000))));
        Assert.Equal(0u, SdCard.Blocks(CsdVersion2.AsSpan(0, 15)));
        Assert.Equal(0u, SdCard.Blocks([]));
        Assert.Equal(0u, SdCard.Blocks(Csd(0, (73, 62, 100), (49, 47, 7), (83, 80, 8))));
        Assert.Equal(0u, SdCard.Blocks(Csd(0, (73, 62, 100), (49, 47, 7), (83, 80, 12))));
    }

    [Fact]
    public void Response_Accepted_and_Kind_read_the_R1_R7_and_R3_answers()
    {
        // R1: bit 0 idle, 1 erase reset, 2 illegal command, 3 CRC error, 4 erase sequence, 5 address, 6 parameter; bit 7
        // set is no answer at all (DO stays high)
        Assert.Equal(SdError.None, SdCard.Response(0x00));
        Assert.Equal(SdError.NotOpen, SdCard.Response(0x01));
        Assert.Equal(SdError.Crc, SdCard.Response(0x08));
        Assert.Equal(SdError.Crc, SdCard.Response(0x09));
        Assert.All(new byte[] { 0x02, 0x04, 0x05, 0x10, 0x20, 0x40, 0x60, 0x7F & ~0x08 },
            r1 => Assert.Equal(SdError.Rejected, SdCard.Response(r1)));
        Assert.All(Enumerable.Range(0x80, 0x80).Select(r1 => (byte)r1), r1 => Assert.Equal(SdError.NoCard, SdCard.Response(r1)));

        // R7, CMD8's answer after its R1: voltage accepted 0001 (2.7-3.6 V) and the pattern echoed; a card that does not
        // take the voltage answers VCA 0 (the specification's table 7-5)
        Assert.True(SdCard.Accepted([0x00, 0x00, 0x01, 0xAA]));
        Assert.True(SdCard.Accepted([0x20, 0x00, 0xF1, 0xAA]));          // command version 2, reserved bits
        Assert.False(SdCard.Accepted([0x00, 0x00, 0x00, 0xAA]));
        Assert.False(SdCard.Accepted([0x00, 0x00, 0x02, 0xAA]));
        Assert.False(SdCard.Accepted([0x00, 0x00, 0x01, 0xAB]));
        Assert.False(SdCard.Accepted([0xFF, 0xFF, 0xFF, 0xFF]));          // a version 1 card: only R1 came
        Assert.False(SdCard.Accepted([0x00, 0x01, 0xAA]));

        // R3, CMD58's: the OCR, bit 31 (started up) and bit 30 (CCS) in its first byte
        Assert.Equal(SdCardType.Sdhc, SdCard.Kind([0xC0, 0xFF, 0x80, 0x00]));
        Assert.Equal(SdCardType.Sdsc, SdCard.Kind([0x80, 0xFF, 0x80, 0x00]));
        Assert.Equal(SdCardType.None, SdCard.Kind([0x40, 0xFF, 0x80, 0x00]));  // CCS means nothing before bit 31
        Assert.Equal(SdCardType.None, SdCard.Kind([0x00, 0xFF, 0x80, 0x00]));
        Assert.Equal(SdCardType.None, SdCard.Kind([0xC0, 0xFF, 0x80]));
    }

    [Fact]
    public void DataResponse_and_ErrorToken_read_the_tokens_of_a_write_and_of_a_read()
    {
        // a write's data response, xxx0sss1: 010 taken, 101 a CRC error, 110 a write error
        Assert.Equal(SdError.None, SdCard.DataResponse(0xE5));
        Assert.Equal(SdError.None, SdCard.DataResponse(0x05));
        Assert.Equal(SdError.Crc, SdCard.DataResponse(0x0B));
        Assert.Equal(SdError.WriteError, SdCard.DataResponse(0x0D));
        Assert.Equal(SdError.WriteError, SdCard.DataResponse(0xED));
        Assert.All(new byte[] { 0xFF, 0x00, 0x01, 0x07, 0x09, 0x0F, 0x1F, 0x15 },
            token => Assert.Equal(SdError.Rejected, SdCard.DataResponse(token)));

        // the byte a read's wait ended on: the start token, nothing (still 0xFF), or a data error token, 0000xxxx: bit
        // 0 error, 1 card controller error, 2 card ECC failed, 3 out of range
        Assert.Equal(SdError.None, SdCard.ErrorToken(0xFE));
        Assert.Equal(SdError.Timeout, SdCard.ErrorToken(0xFF));
        Assert.Equal(SdError.OutOfRange, SdCard.ErrorToken(0x08));
        Assert.Equal(SdError.OutOfRange, SdCard.ErrorToken(0x0F));
        Assert.All(new byte[] { 0x01, 0x02, 0x04, 0x07, 0x00 }, token => Assert.Equal(SdError.Rejected, SdCard.ErrorToken(token)));
        Assert.All(new byte[] { 0x18, 0x10, 0x7F, 0xFC, 0xFD, 0x80 }, token => Assert.Equal(SdError.Rejected, SdCard.ErrorToken(token)));
    }

    [Fact]
    public void Address_is_the_block_on_a_high_capacity_card_and_its_first_byte_on_a_standard_one()
    {
        Assert.Equal(1536u, SdCard.Address(3, highCapacity: false));
        Assert.Equal(3u, SdCard.Address(3, highCapacity: true));
        Assert.Equal(0u, SdCard.Address(0, highCapacity: false));
        // the last block of a 2 GB card, and of a 2 TB one
        Assert.Equal(0x7FFFFE00u, SdCard.Address(4_194_303, highCapacity: false));
        Assert.Equal(0xFFFBFFFFu, SdCard.Address(0xFFFBFFFF, highCapacity: true));
    }

    [Fact]
    public void On_dotnet_the_protocols_pieces_run_a_card_reaches_Pin_and_a_default_card_touches_nothing()
    {
        Assert.Equal(0x7FA1, SdCard.Crc16(Enumerable.Repeat((byte)0xFF, 512).ToArray()));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17))
                .Message);

        // default: no pins, so nothing reaches the hardware, and every method says false with the reason
        var card = default(SdCard);
        var block = new byte[512];
        Assert.Equal(SdCardType.None, card.Type);
        Assert.Equal(0u, card.BlockCount);
        Assert.Equal(SdError.None, card.Error);
        Assert.False(card.HighCapacity);
        Assert.False(card.ReadBlock(0, block));
        Assert.Equal(SdError.NotOpen, card.Error);
        Assert.False(card.WriteBlock(0, block));
        Assert.Equal(SdError.NotOpen, card.Error);
        Assert.False(card.ReadBlock(0, new byte[100]));
        Assert.Equal(SdError.NotOpen, card.Error);
        Assert.False(card.Open());
        Assert.Equal(SdError.NoCard, card.Error);
        Assert.Equal(SdCardType.None, card.Type);

        // the file system's view of it: a device of no blocks
        Assert.Equal(0u, Blocks(card));
        static uint Blocks<TDevice>(TDevice device) where TDevice : struct, IBlockDevice => device.BlockCount;
    }

    [Fact]
    public void In_a_program_it_is_compiled_over_Spi_Pin_and_Timing_alone_with_no_heap_and_no_static_field()
    {
        var (program, module) = Lower("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17, crc: true);
                    Span<byte> block = stackalloc byte[512];
                    if (card.Open() && card.ReadBlock(0, block))
                    {
                        block[0] ^= 1;
                        card.WriteBlock(card.BlockCount - 1, block);
                    }

                    Pin.Output(25);
                    Pin.Write(25, card.HighCapacity && card.Error == SdError.None);
                }
            }
            """);

        var methods = program.Methods.Where(method => method.DeclaringType.FullName == "ChipSharp.Components.SdCard")
            .Select(method => method.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            ".ctor", "Open", "ReadBlock", "WriteBlock", "Start", "Command", "Expect", "Data", "Send", "Written", "Wait",
            "Frame", "Crc7", "Crc16", "Blocks", "Response", "Accepted", "Kind", "DataResponse", "ErrorToken", "Address",
        }, methods);

        // the bus, the pins and the waits, and none of its own (the others stop a program that indexes a span wrongly,
        // which it never does); no table, no static field, no heap
        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        string[] hardware =
        [
            "ChipSharp.Runtime.DelayMicroseconds", "ChipSharp.Runtime.DelayMilliseconds", "ChipSharp.Runtime.PinOutput",
            "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiTransfer",
            "ChipSharp.Runtime.SpiWrite",
        ];
        Assert.Equal(hardware, externals.Where(name => !name.EndsWith("OutOfRange", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal));
        Assert.Empty(module.Globals);
        Assert.False(module.UsesHeap);
    }

    [Fact]
    public void A_program_that_uses_none_of_it_has_none_of_it_and_one_that_takes_a_CRC_only_that()
    {
        var (none, _) = Lower("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Pin.Output(2);
                    Pin.Write(2, true);
                }
            }
            """);
        Assert.DoesNotContain(none.Methods, method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.",
            StringComparison.Ordinal));

        var (crc, module) = Lower("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Span<byte> block = stackalloc byte[512];
                    Pin.Output(2);
                    Pin.Write(2, SdCard.Crc16(block) == 0);
                }
            }
            """);
        Assert.Equal(["Crc16"], crc.Methods.Where(method => method.DeclaringType.FullName == "ChipSharp.Components.SdCard")
            .Select(method => method.Name));
        Assert.DoesNotContain(module.Functions, f => f.Name.StartsWith("ChipSharp.Runtime.Spi", StringComparison.Ordinal));
    }

    /// <summary>
    /// Two cards on one bus, each with its chip select: one in a static field, one a local passed by ref. (A method of the
    /// program generic over IBlockDevice, <c>where TDevice : struct, IBlockDevice</c>, compiles too when the program is
    /// built with dotnet build, as chipsharp check says of one; not when it is compiled here, against the runtime's own
    /// assemblies, whose Span is System.Private.CoreLib's where ChipSharp.Components' is System.Runtime's.)
    /// </summary>
    [Fact]
    public void On_a_chip_without_a_heap_two_cards_on_one_bus_compile_as_structs_on_the_stack_and_in_a_static_field()
    {
        var noHeap = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");
        var source = """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static SdCard logs;

                static void Main()
                {
                    logs = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);
                    var backup = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 20, frequency: 25_000_000);
                    Span<byte> block = stackalloc byte[512];
                    if (logs.Open() && backup.Open())
                    {
                        Copy(ref backup, block);
                    }
                }

                static void Copy(ref SdCard to, Span<byte> block)
                {
                    for (var i = 0u; i < 4 && i < logs.BlockCount && i < to.BlockCount; i++)
                    {
                        if (logs.ReadBlock(i, block))
                        {
                            to.WriteBlock(i, block);
                        }
                    }
                }
            }
            """;
        var assembly = Load(source);

        Assert.Empty(WholeProgramPass.Check(assembly, noHeap).Problems);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(assembly, noHeap));
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, noHeap.WithoutHeap()).Files.Select(file => file.Content));
        Assert.Contains("ChipSharp_Runtime_SpiTransfer", llvm);
        Assert.DoesNotContain("chipsharp_new_object", llvm);
    }

    /// <summary>
    /// The remainder of <paramref name="message"/> (<paramref name="bits"/> long) times x^<paramref name="degree"/>,
    /// divided by <paramref name="polynomial"/> (of that degree, its x^degree bit set), worked out bit by bit as long
    /// division: the CRC as its definition has it.
    /// </summary>
    private static ulong Remainder(BigInteger message, int bits, ulong polynomial, int degree)
    {
        var dividend = message << degree;
        var divisor = new BigInteger(polynomial);
        for (var bit = bits + degree - 1; bit >= degree; bit--)
        {
            if (!(dividend >> bit).IsEven)
            {
                dividend ^= divisor << (bit - degree);
            }
        }

        return (ulong)dividend;
    }

    /// <summary>
    /// A CSD of version <paramref name="version"/> ([127:126]) with <paramref name="fields"/> (high bit, low bit, value)
    /// set, all other bits 0 but the last (always 1), and its CRC7: 16 bytes, most significant first.
    /// </summary>
    private static byte[] Csd(int version, params (int High, int Low, ulong Value)[] fields)
    {
        var bits = new BigInteger(version) << 126;
        foreach (var (high, low, value) in fields)
        {
            Assert.True(value < 1ul << (high - low + 1));
            bits |= new BigInteger(value) << low;
        }

        var csd = new byte[16];
        bits.ToByteArray(isUnsigned: true, isBigEndian: true).CopyTo(csd, 16 - bits.GetByteCount(isUnsigned: true));
        csd[15] = (byte)((SdCard.Crc7(csd.AsSpan(0, 15)) << 1) | 1);
        return csd;
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Card");
        return IlAssembly.Load(bytes, "Card.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }

    private static (IlProgram Program, TirModule Module) Lower(string source)
    {
        var program = WholeProgramPass.Analyze(Load(source));
        return (program, IlToTir.Lower(program));
    }
}
