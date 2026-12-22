using System.Buffers.Binary;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Hex;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The PMS150G (wave 3: pms150g-bare and pms150g-bare-8mhz) and ChipSharp's own client of the Easy PDK protocol that
/// writes it ("easypdk-client", src/ChipSharp.Flasher.EasyPdkProg), on its one-time programmable path, the one the PMS150G
/// takes: the chip's programming facts (<see cref="PdkProgramming"/>, its target's "programming", and the errors for a
/// setting not shaped so), its word scrambling (<see cref="PdkScramble"/>, against the simulators' own reading of the same
/// table), the calibration loop written for each core (<see cref="PdkCalibrationLoop"/>), the payloads of each command
/// (<see cref="EasyPdkSession"/>), and a whole flash against a stand-in programmer (<see cref="FakeEasyPdkProgrammer"/>,
/// PdkSharp 0.8's answers, a PMS150G in its socket that keeps the program's words and scrambles them on its lines): its
/// progress lines, each refusal word for word, 'Q' after every failure, and nothing written when anything is wrong. The
/// flash chips' path (W6c) is wave 6's and not here.
/// </summary>
public sealed class EasyPdkClientPms150gTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The IHRC calibration's marker for 2 MHz at 5.0 V in the PDK13's code (and a, #k: 0x1400 | k).</summary>
    private static readonly ushort[] Marker = [.. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk13)];

    /// <summary>
    /// A PDK13 program: <c>nop</c> (word 0), the marker (words 1-10), a few words to word 13; one in the words the chip
    /// keeps as they are (40) and one in the next scrambled run (70).
    /// </summary>
    private static readonly ushort[] Words = [0x0000, .. Marker, 0x1234 & 0x1FFF, 0x0ABC, 0x180B];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    // ---- the boards and the chip ----

    [Theory]
    [InlineData("pms150g-bare", 2_000_000, 8, 57600)]
    [InlineData("pms150g-bare-8mhz", 8_000_000, 2, 115200)]
    public void The_PMS150G_boards_are_the_PDK13_chip_with_their_clock_and_console_flashed_by_ChipSharps_own_client(
        string board, long clockHz, int divider, int baud)
    {
        var target = Shipped.Load(board);
        var tools = ChipSharp.Setup.TargetTools.Read(target);

        Assert.Equal([board, .. board.EndsWith("8mhz", StringComparison.Ordinal) ? new[] { "pms150g-bare" } : [], "pms150g", "pdk13"],
            target.InheritanceChain.Take(board.EndsWith("8mhz", StringComparison.Ordinal) ? 4 : 3));
        Assert.Equal(clockHz.ToString(System.Globalization.CultureInfo.InvariantCulture), target.Setting("clockHz"));
        Assert.Equal("ihrc", target.Setting("clock.source"));
        Assert.Equal(divider.ToString(System.Globalization.CultureInfo.InvariantCulture), target.Setting("clock.divider"));
        Assert.Equal(baud.ToString(System.Globalization.CultureInfo.InvariantCulture), target.Setting("consoleTx.baud"));
        Assert.Equal("7", target.Setting("consoleTx.pin"));
        Assert.Equal(EasyPdkClientFlasher.FlasherName, target.Setting("flasher"));
        Assert.Empty(tools.Flash);       // nothing to install: the client is in chipsharp
        Assert.Empty(tools.Fallback);    // and easypdkprog cannot write the chip
        Assert.Equal(["sdcc"], tools.Build);
        Assert.Equal(3, tools.Drivers.Count);   // the ESP32 board's CP2102 and CH340, the RP2s' own USB
        Assert.Contains(tools.Drivers, hint => hint.Contains("10c4:ea60", StringComparison.Ordinal));
        Assert.Contains(tools.Drivers, hint => hint.Contains("1a86:7523", StringComparison.Ordinal));
        Assert.Contains(tools.Drivers, hint => hint.Contains("1209:0001", StringComparison.Ordinal));
        Assert.Equal("4", target.Setting("pins.LED"));
    }

    [Fact]
    public void The_PMS150G_is_the_PMS150Cs_registers_and_PAPL_with_1K_OTP_words_64_bytes_and_its_57_kHz_ILRC()
    {
        var pms150g = Shipped.Load("pms150g-bare");
        var pms150c = Shipped.Load("pms150c-bare");
        var registers = pms150g.Settings["ioRegisters"]!.AsObject().Select(pair => (Name: pair.Key, Value: (string)pair.Value!)).ToList();
        var theirs = pms150c.Settings["ioRegisters"]!.AsObject().Select(pair => (Name: pair.Key, Value: (string)pair.Value!)).ToList();

        Assert.Equal([.. theirs.Append((Name: "papl", Value: "0x13")).OrderBy(pair => pair.Name, StringComparer.Ordinal)],
            registers.OrderBy(pair => pair.Name, StringComparer.Ordinal));
        Assert.True(OtpProgram.IsOneTimeProgrammable(pms150g));
        Assert.Equal((2016UL, 64UL), (pms150g.Memory["program"].End, pms150g.Memory["ram"].End));
        Assert.Equal("2", pms150g.Setting("memory.program.wordSize"));
        Assert.Equal("0x13", pms150g.Setting("ports.A.pullLow"));
        Assert.Equal(["0", "3", "4", "5", "6", "7"],
            pms150g.Settings["ports"]!["A"]!["pins"]!.AsArray().Select(pin => pin!.ToJsonString()));
        Assert.Equal("false", pms150g.Setting("capabilities.pullDown"));
        Assert.Equal("57000", pms150g.Setting("clocks.ilrcHz"));
        Assert.Equal("36", pms150g.Setting("link.stack"));
        Assert.Equal("13", pms150g.Setting("pdk.core"));
        Assert.Equal("0xf9", pms150g.Setting("padauk.padier"));
        Assert.Null(pms150g.Setting("padauk.factoryIhrcTrim"));
        Assert.Null(pms150g.Setting("easypdkprog.ic"));
    }

    [Fact]
    public void The_PMS150Gs_programming_facts_are_its_files_OTP1_2_id_0x639_and_the_write_at_6_5_V()
    {
        var chip = PdkProgramming.Of(Shipped.Load("pms150g-bare"));

        Assert.Equal(("PMS150G", (byte)0x12, (ushort)0x639, 12, 13, 1024), (chip.Ic, chip.Type, chip.Id, chip.AddressBits,
            chip.DataBits, chip.Words));
        Assert.Equal((0x3F5, 0x400), (chip.ExcludeStart, chip.ExcludeEnd));
        Assert.Equal(new PdkVoltages(2500, 5500, 2000, 2000), chip.Read);
        Assert.Equal(new PdkVoltages(3500, 6500, 6500, 6500), chip.Write);
        Assert.Equal((2, 1, 8), (chip.BlockWords, chip.BlockGroups, chip.BlockPulses));
        Assert.Equal((32, 64, "0123f5b78da6c9e4"), (chip.Scramble!.Length, chip.Scramble.Period, chip.Scramble.Bits));
        Assert.Null(chip.Erase);
        Assert.Equal(0, chip.EraseClocks);
        Assert.False(chip.ExcludeFirst);
        Assert.Equal((1800, 5500), (chip.RunMinMillivolts, chip.RunMaxMillivolts));
        Assert.True(chip.IsOtp);
        Assert.Equal(0x1FFF, chip.Blank);
        Assert.Equal("OTP1_2", chip.TypeName);
        var eight = PdkProgramming.Of(Shipped.Load("pms150g-bare-8mhz"));
        Assert.Equal(chip with { Scramble = null }, eight with { Scramble = null });
        Assert.Equal(chip.Scramble.Bits, eight.Scramble!.Bits);
        Assert.Equal(new Dictionary<string, byte> { ["OTP1_2"] = 0x12, ["OTP2_1"] = 0x21, ["OTP2_2"] = 0x22, ["FLASH_1"] = 0xF1,
            ["FLASH_2"] = 0xF2 }, PdkProgramming.Types);
    }

    [Theory]
    [InlineData("""{ "type": "OTP9" }""", "\"programming.type\" is \"OTP9\", not one of OTP1_2, OTP2_1, OTP2_2, FLASH_1, FLASH_2")]
    [InlineData("""{ "type": null }""", "\"programming.type\" is missing (a text)")]
    [InlineData("""{ "ic": " " }""", "\"programming.ic\" is missing (a text)")]
    [InlineData("""{ "id": "0x1000" }""", "\"programming.id\" and its kin must be a 12-bit id, 1-16 address bits, 13-16 data bits and at most 4096 words")]
    [InlineData("""{ "dataBits": 12 }""", "\"programming.id\" and its kin must be a 12-bit id, 1-16 address bits, 13-16 data bits and at most 4096 words")]
    [InlineData("""{ "words": "many" }""", "\"programming.words\" is missing or not a whole number")]
    [InlineData("""{ "exclude": ["0x3f5"] }""", "\"programming.exclude\" must be [first, after the last]: the words never written")]
    [InlineData("""{ "block": { "words": 9 } }""", "\"programming.block.words\" must be 1 to 8 (the programmer's most)")]
    [InlineData("""{ "block": null }""", "\"programming.block\" must be { \"words\": n, \"groups\": n, \"pulses\": n }")]
    [InlineData("""{ "read": { "command": [2.5] } }""", "\"programming.read\" must be { \"command\": [VDD, VPP], \"operation\": [VDD, VPP] } in volts")]
    [InlineData("""{ "write": { "operation": [6.5, 20] } }""", "\"programming.write\" is missing or not a voltage in volts")]
    [InlineData("""{ "scramble": { "bits": "0123f5b78da6c9e" } }""", "\"programming.scramble\" must be { \"length\": n, \"period\": n > 0, \"bits\": 16 hex digits, each once }")]
    [InlineData("""{ "scramble": { "period": 0 } }""", "\"programming.scramble\" must be { \"length\": n, \"period\": n > 0, \"bits\": 16 hex digits, each once }")]
    [InlineData("""{ "erase": { "command": [2.5, 5.5], "operation": [3.0, 9.0], "clocks": 2 } }""", "\"programming.erase\" is for a flash chip: a one-time programmable chip is never erased")]
    [InlineData("""{ "excludeFirst": "yes" }""", "\"programming.excludeFirst\" must be true or false")]
    [InlineData("""{ "run": { "maxVdd": 6.6 } }""", "\"programming.run\" must be { \"minVdd\": volts, \"maxVdd\": volts }, the chip's operating voltage, at most 6.5 V")]
    [InlineData("""{ "run": { "minVdd": 5.5, "maxVdd": 5.5 } }""", "\"programming.run\" must be { \"minVdd\": volts, \"maxVdd\": volts }, the chip's operating voltage, at most 6.5 V")]
    public void A_programming_setting_not_shaped_so_is_an_error_that_names_it(string programming, string why)
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("my-pms150g", $$"""{ "inherits": "pms150g-bare", "programming": {{programming}} }""")));

        var error = Assert.Throws<ChipSharpException>(() => PdkProgramming.Of(targets.Load("my-pms150g")));

        Assert.Equal($"Target 'my-pms150g': {why}.", error.Message);
    }

    [Fact]
    public void A_target_with_no_programming_and_a_flash_chip_with_no_erase_are_errors()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("no-programming", """{ "inherits": "pms150g-bare", "programming": null }"""),
            ("flash-no-erase", """{ "inherits": "pms150g-bare", "programming": { "type": "FLASH_1" } }""")));

        Assert.Equal("Target 'no-programming' is flashed with ChipSharp's client of the Easy PDK protocol but its chip's file " +
            "has no \"programming\": the chip as a programmer meets it (targets/chip/pms150g.json has one).",
            Assert.Throws<ChipSharpException>(() => PdkProgramming.Of(targets.Load("no-programming"))).Message);
        Assert.Equal("Target 'flash-no-erase': \"programming.erase\" is missing: a flash chip is erased before it is written " +
            "({ \"command\": [VDD, VPP], \"operation\": [VDD, VPP], \"clocks\": n }).",
            Assert.Throws<ChipSharpException>(() => PdkProgramming.Of(targets.Load("flash-no-erase"))).Message);
    }

    // ---- the scrambling ----

    [Fact]
    public void The_PMS150Gs_scrambling_swaps_bits_0_and_11_2_and_6_4_and_9_of_words_0_to_31_of_each_64()
    {
        var scramble = PdkScramble.Create(32, 64, "0123f5b78da6c9e4")!;

        Assert.Equal([0x0800], scramble.ToChip([0x0001]));
        Assert.Equal([0x0041], scramble.ToChip([0x0804]));
        Assert.Equal([0x0200], scramble.ToChip([0x0010]));
        Assert.Equal([0x17FF], scramble.ToChip([0x1FFE]));
        Assert.Equal([0x1FFF], scramble.ToChip([0x1FFF]));   // a blank word stays blank
        Assert.Equal([0x0001], scramble.FromChip([0x0800]));
        // words 32-63 as they are, 64-95 moved again
        var words = Enumerable.Range(0, 128).Select(i => (ushort)0x0001).ToArray();
        var chip = scramble.ToChip(words);
        Assert.All(Enumerable.Range(0, 128), i => Assert.Equal(i % 64 < 32 ? 0x0800 : 0x0001, chip[i]));
        Assert.True(scramble.Moves(0) && scramble.Moves(31) && !scramble.Moves(32) && !scramble.Moves(63) && scramble.Moves(64));
    }

    [Fact]
    public void Unscrambling_a_scrambled_word_gives_it_back_and_the_flasher_scrambles_as_the_simulators_socket_does()
    {
        var scramble = PdkScramble.Create(32, 64, "0123f5b78da6c9e4")!;
        var socket = PadaukSocket.Chips["pms150g"].Scramble!;
        var random = new Random(150);
        var words = Enumerable.Range(0, 256).Select(_ => (ushort)random.Next(0, 0x2000)).ToArray();

        Assert.Equal(words, scramble.FromChip(scramble.ToChip(words)));
        Assert.Equal(words, scramble.ToChip(scramble.FromChip(words)));
        var chip = scramble.ToChip(words);
        Assert.All(Enumerable.Range(0, words.Length), i => Assert.Equal(socket.ToChip(i, words[i]), chip[i]));
        // every 13-bit word at a moved address and at one left alone
        foreach (var address in new[] { 0, 33 })
        {
            var all = Enumerable.Range(0, 0x2000).Select(w => (ushort)w).ToArray();
            var at = new ushort[address + 1];
            for (var w = 0; w < all.Length; w++)
            {
                at[address] = all[w];
                Assert.Equal(socket.ToChip(address, all[w]), scramble.ToChip(at)[address]);
            }
        }
    }

    [Theory]
    [InlineData(-1, 64, "0123f5b78da6c9e4")]   // a negative length
    [InlineData(32, 0, "0123f5b78da6c9e4")]    // no period
    [InlineData(32, 64, "0123f5b78da6c9e")]    // 15 digits
    [InlineData(32, 64, "0123f5b78da6c9e44")]  // 17
    [InlineData(32, 64, "0123f5b78da6c9eg")]   // not hex
    [InlineData(32, 64, "0123f5b78da6c9e0")]   // 0 twice, 4 never
    [InlineData(32, 64, "0123F5B78DA6C9Ee")]   // e twice, in two cases
    public void A_scrambling_not_shaped_so_is_none(int length, int period, string bits)
    {
        Assert.Null(PdkScramble.Create(length, period, bits));
    }

    [Fact]
    public void A_scrambling_in_capitals_and_none_moved_are_as_good()
    {
        var capitals = PdkScramble.Create(32, 64, "0123F5B78DA6C9E4")!;
        var none = PdkScramble.Create(0, 64, "0123456789abcdef")!;

        Assert.Equal([0x0800], capitals.ToChip([0x0001]));
        Assert.Equal([0x0001, 0x1234], none.ToChip([0x0001, 0x1234]));
    }

    // ---- the calibration loop ----

    [Theory]
    [InlineData(13, new ushort[] { 0x0F71, 0x0F8D, 0x17FF, 0x1001, 0x0F70, 0x008B, 0x0C90, 0x1001, 0x0E70, 0x1805 }, new ushort[] { 0, 0, 0x1784, 0, 0, 0x008B, 0, 0, 0, 0 })]
    [InlineData(14, new ushort[] { 0x1ED1, 0x1F0D, 0x2FFF, 0x2801, 0x1ED0, 0x018B, 0x1910, 0x2801, 0x1CD0, 0x3005 }, new ushort[] { 0, 0, 0x2F84, 0, 0, 0x018B, 0, 0, 0, 0 })]
    [InlineData(15, new ushort[] { 0x3D91, 0x3E0D, 0x57FF, 0x5001, 0x3D90, 0x010B, 0x3210, 0x5001, 0x3990, 0x6005 }, new ushort[] { 0, 0, 0x5784, 0, 0, 0x010B, 0, 0, 0, 0 })]
    public void The_calibration_loop_and_its_trim_are_each_cores_words(int core, ushort[] loop, ushort[] trimmed)
    {
        Assert.Equal(loop, PdkCalibrationLoop.Loop(core, at: 1, register: 0x0b));
        Assert.Equal(trimmed, PdkCalibrationLoop.Trimmed(core, 0x0b, 0x84));
        Assert.Equal((10, 7), (PdkCalibrationLoop.Words, PdkCalibrationLoop.Cycles));
        // the loop's goto goes back to its set1 PA.3, four words in, wherever it is
        Assert.Equal(loop[9] - 5 + 0x104, PdkCalibrationLoop.Loop(core, at: 0x100, register: 0x0b)[9]);
        // the register the marker names goes into its mov io, a (IHRCR 0x0b above, ILRCR 0x1f here)
        Assert.Equal(loop[5] - 0x0b + 0x1f, PdkCalibrationLoop.Loop(core, at: 1, register: 0x1f)[5]);
        // every trim only clears bits of the loop's words (a one-time programmable word takes it), and a nop is 0
        for (var trim = 0; trim < 256; trim++)
        {
            var words = PdkCalibrationLoop.Trimmed(core, 0x0b, (byte)trim);
            Assert.All(Enumerable.Range(0, 10), i => Assert.Equal(0, words[i] & ~loop[i]));
        }
    }

    [Fact]
    public void A_core_that_is_not_13_14_or_15_has_no_loop_and_a_marker_says_its_calibration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCalibrationLoop.Loop(16, 1, 0x0b));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCalibrationLoop.Trimmed(12, 0x0b, 0));
        Assert.Equal((1, 2_000_000u, 5000, 0x0b), PdkCalibrationLoop.Marker(Words, 1));
        Assert.Equal((1, 8_000_000u, 3300, 0x0b),
            PdkCalibrationLoop.Marker([.. EasyPdkProgFlasher.IhrcCalibrationMarker(8_000_000, 3300, PdkWords.Pdk15)], 0));
    }

    // ---- the session's frames ----

    [Fact]
    public void Each_command_sends_easypdkprogs_payload_for_the_PMS150G()
    {
        var chip = PdkProgramming.Of(Shipped.Load("pms150g-bare"));
        var programmer = new FakeEasyPdkProgrammer { Chip = FakeSocketChip.Pms150g() };
        var session = new EasyPdkSession(programmer);

        Assert.Equal(0x639, session.Read(chip, 4).Result);
        Assert.Equal(0x639, session.BlankCheck(chip));
        Assert.Equal(0x639, session.Verify(chip, 4));
        Assert.Equal(0x639, session.Write(chip, 2, 4));
        Assert.Equal(((byte)0x84, 2_000_120u), session.Calibrate(1, 5000, 2_000_000, 7));

        string Hex(char command) => Convert.ToHexString(programmer.Sent.First(sent => sent.Command == command).Payload);
        // the id, OTP1_2, the command pair and the operation's pair (millivolts, little-endian), then each command's own
        const string ReadHead = "3906" + "12" + "C4090000" + "7C150000" + "D0070000" + "D0070000";
        Assert.Equal(ReadHead + "0000" + "0C" + "0000" + "0D" + "0400", Hex('R'));                       // 27 bytes
        Assert.Equal(ReadHead + "0C" + "0D" + "0004" + "00" + "F503" + "0004", Hex('Z'));               // 28 bytes
        Assert.Equal("3906" + "12" + "AC0D0000" + "64190000" + "64190000" + "64190000" + "0200" + "0C" + "0200" + "0D" + "0400" +
            "02" + "01" + "08", Hex('W'));                                                              // 30 bytes
        Assert.Equal(ReadHead + "0000" + "0C" + "0000" + "0D" + "0400" + "00" + "F503" + "0004", Hex('V'));   // 32 bytes
        Assert.Equal("01000000" + "88130000" + "80841E00" + "07000000", Hex('C'));                      // 16 bytes
        Assert.Equal("0000" + "0800", Hex('G'));                                                        // the 4 words read
    }

    [Fact]
    public void The_buffer_goes_in_128_bytes_a_frame_and_comes_back_in_512()
    {
        var programmer = new FakeEasyPdkProgrammer();
        var session = new EasyPdkSession(programmer);
        var bytes = Enumerable.Range(0, 1100).Select(i => (byte)i).ToArray();

        session.SetBuffer(0x100, bytes);
        var back = session.GetBuffer(0x100, 1100);

        Assert.Equal(bytes, back);
        Assert.Equal(["S:0001", "S:8001", "S:0002", "S:8002", "S:0003", "S:8003", "S:0004", "S:8004", "S:0005", "G:00010002",
            "G:00030002", "G:00054C00"],
            programmer.Sent.Select(sent => $"{sent.Command}:{Convert.ToHexString(sent.Payload.AsSpan(0, sent.Command == 'S' ? 2 : 4))}"));
        Assert.All(programmer.Sent.Where(sent => sent.Command == 'S').SkipLast(1), sent => Assert.Equal(130, sent.Payload.Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetBuffer(EasyPdkSession.BufferBytes - 1, [1, 2]));
    }

    [Fact]
    public void The_version_must_be_an_Easy_PDK_programmers_of_protocol_1_3()
    {
        var pdkSharp = new EasyPdkSession(new FakeEasyPdkProgrammer()).Version();
        Assert.Equal(("FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3", 9, 1, 1, 3, true),
            (pdkSharp.Text, pdkSharp.HardwareMajor, pdkSharp.HardwareMinor, pdkSharp.ProtocolMajor, pdkSharp.ProtocolMinor,
                pdkSharp.IsPdkSharp));
        Assert.False(ProgrammerVersion.Parse("FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3")!.IsPdkSharp);
        Assert.Null(ProgrammerVersion.Parse("ATmega328P"));

        Assert.Equal("The programmer on COM9 speaks the Easy PDK protocol 1.4; ChipSharp's client speaks 1.3 " +
            "(\"FREE-PDK EASY PROG - HW:9.1 SW:0.9 PROTO:1.4\"). Flash the programmer with a firmware of protocol 1.3: " +
            "PdkSharp's, or free-pdk's Easy PDK firmware 1.3.",
            Assert.Throws<ChipSharpException>(() =>
                new EasyPdkSession(new FakeEasyPdkProgrammer { Version = "FREE-PDK EASY PROG - HW:9.1 SW:0.9 PROTO:1.4\n" }).Version()).Message);
        Assert.Equal("The programmer on COM9 answered the version request with \"hello\", not an Easy PDK programmer's " +
            "version (\"FREE-PDK EASY PROG - HW:... SW:... PROTO:1.3\").",
            Assert.Throws<ChipSharpException>(() => new EasyPdkSession(new FakeEasyPdkProgrammer { Version = "hello" }).Version()).Message);
    }

    [Fact]
    public void The_probe_finds_the_PMS150G_at_0x18e40_and_a_refused_or_unanswered_command_is_an_error()
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = FakeSocketChip.Pms150g() };
        var session = new EasyPdkSession(programmer);

        var probe = session.Probe();

        Assert.Equal(new ProbeResult(0x18E40, 4500, 2000, 0x12), probe);
        Assert.True(probe.Found && !probe.Failed);
        Assert.True(probe.IsChip(0x12, 13, 0x639));
        Assert.False(probe.IsChip(0x12, 13, 0xA16));
        Assert.Equal(0x639, probe.Id(13));
        Assert.True(new ProbeResult(0xFFFE, 0, 0, 0).Failed);
        Assert.False(new ProbeResult(0, 0, 0, 0).Found);

        programmer.Refuse.Add('R');
        Assert.Equal("The programmer on COM9 refused 'R' (it answered with an error frame): its firmware may be older than " +
            "the command, or the command's payload was cut short on the way.",
            Assert.Throws<ChipSharpException>(() => session.Read(PdkProgramming.Of(Shipped.Load("pms150g-bare")), 4)).Message);
        Assert.Null(new EasyPdkSession(new FakeEasyPdkProgrammer { Calibration = null }).Calibrate(1, 5000, 2_000_000, 7));
        // 'Q' answered: true; not answered at all: false, and no exception
        Assert.True(session.Stop());
        Assert.False(new EasyPdkSession(new Silent()).Stop());
        Assert.Equal("The programmer on silent did not answer 'I' within 1 s (0 of 3 bytes came).",
            Assert.Throws<ChipSharpException>(() => new EasyPdkSession(new Silent()).Version()).Message);
    }

    [Theory]
    [InlineData(0xFFFF, "the programmer cannot do that for this kind of chip (\"unknown\")")]
    [InlineData(0xFFFE, "the programmer could not set the voltages that enter programming mode (VPP, then VDD)")]
    [InlineData(0xFFFD, "the programmer could not set the operation's voltages (VDD, then VPP): above its limit, or not reached")]
    [InlineData(0xFFFC, "the chip in the socket did not answer with the expected id")]
    [InlineData(0xFFFB, "a word read back differs from what was written")]
    [InlineData(0xFFFA, "the chip is not blank")]
    [InlineData(0xFFF1, "the programmer answered the error 0xfff1")]
    public void Each_error_result_says_what_it_means(int result, string text)
    {
        Assert.Equal(text, EasyPdkSession.ResultError((ushort)result));
    }

    // ---- a whole flash ----

    [Fact]
    public void A_blank_PMS150G_is_written_scrambled_verified_calibrated_and_read_back_in_nine_lines()
    {
        var (programmer, stages) = Flash(FakeSocketChip.Pms150g());

        Assert.Equal([
            "COM9: PdkSharp programmer (FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3)",
            "COM9: the socket holds a PMS150G (OTP1_2, id 0x639)",
            "COM9: the PMS150G is one-time programmable, so it is read first (1024 words at VDD 2.0 V, VPP 2.0 V)",
            "COM9: the PMS150G is blank: writing it, once and for good",
            $"COM9: writing 71 words at VDD 6.5 V, VPP 6.5 V, scrambled as the chip keeps them",
            "COM9: written and verified (71 words)",
            "COM9: calibrating the IHRC for a system clock of 2000000 Hz at 5.0 V",
            "COM9: IHRC calibrated: 2000120 Hz for 2000000 Hz at 5.0 V (IHRCR 0x84)",
            "COM9: written, verified and read back (its clock calibrated: IHRCR 0x84); the pms150g-bare runs it out of the " +
            "programmer's socket (in it: chipsharp start -t pms150g-bare)",
        ], stages.Select(stage => stage.Stage));
        Assert.Equal([0, 0.05, 0.1, 0.2, 0.3, 0.6, 0.7, 0.85, 1], stages.Select(stage => stage.Fraction));
        // 'I', 'P', the chip read ('R', 'G' x 4: 2 KB in 512-byte frames), the blank check, the 71 words in (2 frames),
        // written, verified, calibrated, the trim's 12 words in and written, the chip read again; no 'Q' after a flash
        // that worked, and the port closed
        Assert.Equal("IPRGGGGZSSWVCSWRGGGG", programmer.Commands);
        Assert.True(programmer.Disposed);
        // the chip holds the program as it runs it: the loop's words became the trim, the rest the program's
        var chip = programmer.Chip!;
        ushort[] expected = [0x0000, .. PdkCalibrationLoop.Trimmed(13, 0x0b, 0x84), 0x1234 & 0x1FFF, 0x0ABC, 0x180B];
        Assert.Equal(expected, chip.Words[..expected.Length]);
        Assert.Equal(0x0555, chip.Words[40]);
        Assert.Equal(0x1AAA, chip.Words[70]);
        Assert.All(chip.Words[71..], word => Assert.Equal(0x1FFF, word));
        Assert.All(chip.Words[14..40], word => Assert.Equal(0x1FFF, word));
        // the trim's write: only its blocks (words 0-11, 2 a block), the same address in the buffer and the chip
        var trim = programmer.Sent.Where(sent => sent.Command == 'W').Last().Payload;
        Assert.Equal((0, 0, 12), (BinaryPrimitives.ReadUInt16LittleEndian(trim.AsSpan(19)),
            BinaryPrimitives.ReadUInt16LittleEndian(trim.AsSpan(22)), BinaryPrimitives.ReadUInt16LittleEndian(trim.AsSpan(25))));
        // the words went in scrambled: word 0x0ABC at 12 as the chip keeps it
        Assert.Equal(PadaukSocket.Chips["pms150g"].Scramble!.ToChip(12, 0x0ABC), BinaryPrimitives.ReadUInt16LittleEndian(programmer.Buffer.AsSpan(24)));
    }

    [Fact]
    public void A_PMS150G_that_holds_this_program_calibrated_is_left_as_it_is()
    {
        var chip = FakeSocketChip.Pms150g();
        ushort[] program = [0x0000, .. PdkCalibrationLoop.Trimmed(13, 0x0b, 0x91), 0x1234 & 0x1FFF, 0x0ABC, 0x180B];
        program.CopyTo(chip.Words, 0);
        chip.Words[40] = 0x0555;
        chip.Words[70] = 0x1AAA;

        var (programmer, stages) = Flash(chip);

        Assert.Equal("COM9: the PMS150G already holds this program (its clock calibrated: IHRCR 0x91), so nothing was written; " +
            "the pms150g-bare runs it out of the programmer's socket (in it: chipsharp start -t pms150g-bare)", stages[^1].Stage);
        Assert.Equal(1, stages[^1].Fraction);
        Assert.Equal("IPRGGGG", programmer.Commands);   // read, compared, nothing written, no 'Q'
    }

    /// <summary>Each refusal: what is wrong (<see cref="Change"/>), the message, the commands sent ('Q' last).</summary>
    public static TheoryData<string, string, string> Refusals => new()
    {
        {
            "protocol 1.4",
            "The programmer on COM9 speaks the Easy PDK protocol 1.4; ChipSharp's client speaks 1.3 (\"FREE-PDK EASY PROG - " +
            "HW:9.1 SW:0.9 PROTO:1.4\"). Flash the programmer with a firmware of protocol 1.3: PdkSharp's, or free-pdk's Easy " +
            "PDK firmware 1.3.",
            "IQ"
        },
        {
            "the probe failed",
            "The programmer on COM9 could not probe its socket: the programmer could not set the voltages that enter " +
            "programming mode (VPP, then VDD). Is its +15 V there? Nothing was written.",
            "IPQ"
        },
        {
            "an empty socket",
            "Nothing answered in the programmer's socket on COM9: put a blank PMS150G in it, the right way round (its pin 1 " +
            "where the socket marks it), with every LED dark, and flash again. Nothing was written.",
            "IPQ"
        },
        {
            "a PMS150C",
            "The programmer's socket on COM9 holds an OTP1_2 chip with id 0xa16, a PMS150C, not the PMS150G (OTP1_2, id " +
            "0x639) the target 'pms150g-bare' is for. Check the chip, and that it sits the right way round. Nothing was written.",
            "IPQ"
        },
        {
            "a flash chip",
            "The programmer's socket on COM9 holds a flash chip with id 0xaa1, a PFS154, not the PMS150G (OTP1_2, id 0x639) " +
            "the target 'pms150g-bare' is for. Check the chip, and that it sits the right way round. Nothing was written.",
            "IPQ"
        },
        {
            "another program",
            "The PMS150G in the programmer on COM9 already holds a program, and not this one: word 0x00b holds 0x1fff where " +
            "this program has 0x1234, and 4 more words differ. A one-time programmable chip is written once, for good: it cannot be erased or written " +
            "again. Put a new, blank PMS150G in the socket and flash again. Nothing was written.",
            "IPRGGGGQ"
        },
        {
            "a word past the program written",
            "The PMS150G in the programmer on COM9 is not blank, though its program memory read blank: a word past it (the " +
            "chip's last words) was written before. A one-time programmable chip is written once, for good: it cannot be " +
            "erased or written again. Put a new, blank PMS150G in the socket and flash again. Nothing was written.",
            "IPRGGGGZQ"
        },
        {
            "an older firmware's 6.0 V",
            "The programmer could not write the PMS150G: the programmer could not set the operation's voltages (VDD, then " +
            "VPP): above its limit, or not reached (before it wrote a word: the chip is still blank). The PMS150G's write " +
            "asks VDD 6.5 V: PdkSharp lets this chip alone have up to 6.6 V (an older PdkSharp firmware refuses anything " +
            "above 6.0 V: flash the programmer again), and the Pico's and the RP2350-Zero's VDD stage tops out at about " +
            "6.3 V: use the ESP32 programmer.",
            "IPRGGGGZSSWQ"
        },
        {
            "a calibration that failed",
            "The programmer on COM9 could not calibrate the PMS150G's IHRC (it answered 'C' with an error frame). The chip " +
            "holds the program with the calibration loop in it, its clock not trimmed. A one-time programmable chip is " +
            "written once, for good: it cannot be erased or written again. Put a new, blank PMS150G in the socket and flash " +
            "again.",
            "IPRGGGGZSSWVCQ"
        },
        {
            "a calibration 11 % off",
            "The PMS150G's IHRC calibration reached 2220000 Hz for 2000000 Hz (trim 0xff), more than 10 % off. The chip holds " +
            "the program with the calibration loop in it. A one-time programmable chip is written once, for good: it cannot " +
            "be erased or written again. Put a new, blank PMS150G in the socket and flash again.",
            "IPRGGGGZSSWVCQ"
        },
        {
            "the write refused",
            "The programmer on COM9 refused 'W' (it answered with an error frame): its firmware may be older than the " +
            "command, or the command's payload was cut short on the way.",
            "IPRGGGGZSSWQ"
        },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Each_refusal_says_what_the_chip_holds_and_Q_switches_everything_off(string why, string message, string commands)
    {
        var error = Assert.Throws<ChipSharpException>(() => Flash(FakeSocketChip.Pms150g(), programmer => Change(why, programmer)));

        Assert.Equal(message, error.Message);
        Assert.Equal(commands, Last.Commands);
        Assert.Equal('Q', Last.Sent[^1].Command);
        Assert.True(Last.Disposed);
    }

    // what is wrong, by its name in Refusals
    private static void Change(string why, FakeEasyPdkProgrammer programmer)
    {
        switch (why)
        {
            case "protocol 1.4":
                programmer.Version = "FREE-PDK EASY PROG - HW:9.1 SW:0.9 PROTO:1.4\n";
                break;
            case "the probe failed":
                programmer.ProbeResponse = 0xFFFE;
                break;
            case "an empty socket":
                programmer.Chip = null;
                break;
            case "a PMS150C":
                programmer.Chip = FakeSocketChip.Pms150c();
                break;
            case "a flash chip":
                programmer.Chip = new FakeSocketChip(0xAA1, 0xF1, 14, 2048);
                break;
            case "another program":
                programmer.Chip!.Words[12] = 0x0000;
                break;
            case "a word past the program written":
                programmer.Chip!.Words[0x3F0] = 0x0000;
                break;
            case "an older firmware's 6.0 V":
                programmer.Pms150gVddMillivolts = 6000;
                break;
            case "a calibration that failed":
                programmer.Calibration = null;
                break;
            case "a calibration 11 % off":
                programmer.Calibration = (0xFF, 2_220_000);
                break;
            case "the write refused":
                programmer.Refuse.Add('W');
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(why), why, "no such refusal");
        }
    }

    [Fact]
    public void An_Easy_PDK_that_is_not_PdkSharp_is_named_with_its_VDD_clamp_and_a_PMS150G_that_does_not_verify_is_burnt()
    {
        var verifyFails = new FakeEasyPdkProgrammer { Chip = FakeSocketChip.Pms150g(), Version = "FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3\n" };
        verifyFails.Refuse.Add('V');
        var stages = new List<FlashProgress>();

        Assert.Throws<ChipSharpException>(() => Flash(verifyFails, stages));

        Assert.Equal("COM9: an Easy PDK programmer (FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3), not PdkSharp: its firmware " +
            "1.3 clamps VDD at its own top (about 6.3 V) where the PMS150G's write asks 6.5 V", stages[0].Stage);
        Assert.Equal('Q', verifyFails.Sent[^1].Command);
    }

    [Fact]
    public void A_target_whose_programming_does_not_match_its_chip_is_refused_before_the_programmer_is_looked_for()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("otp-off", """{ "inherits": "pms150g-bare", "memory": { "program": { "otp": false } } }""")));
        var opened = false;
        var flasher = new EasyPdkClientFlasher(() => [], (_, _) => new SerialReply([]), (_, _) =>
        {
            opened = true;
            return new FakeEasyPdkProgrammer();
        });

        var error = Assert.Throws<ChipSharpException>(() =>
            flasher.Flash(Program(), targets.Load("otp-off"), new FlashOptions("COM9"), null));

        Assert.Equal("Target 'otp-off': its \"programming\" (OTP1_2, 13-bit words) does not match its chip " +
            "(\"memory.program.otp\" false, \"pdk.core\" 13).", error.Message);
        Assert.False(opened);
    }

    [Fact]
    public void The_registry_has_ChipSharps_own_Easy_PDK_client_as_easypdk_client()
    {
        var flasher = DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("easypdk-client");

        Assert.IsType<EasyPdkClientFlasher>(flasher);
        Assert.Equal("easypdk-client", flasher.Name);
    }

    // ---- helpers ----

    /// <summary>The programmer of the last <see cref="Flash(FakeSocketChip, Action{FakeEasyPdkProgrammer}?)"/>.</summary>
    private FakeEasyPdkProgrammer Last { get; set; } = new();

    /// <summary>Flashes <see cref="Words"/> into <paramref name="chip"/> in a stand-in programmer on COM9, as pms150g-bare.</summary>
    private (FakeEasyPdkProgrammer Programmer, List<FlashProgress> Stages) Flash(FakeSocketChip chip,
        Action<FakeEasyPdkProgrammer>? change = null)
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = chip };
        change?.Invoke(programmer);
        var stages = new List<FlashProgress>();
        Flash(programmer, stages);
        return (programmer, stages);
    }

    private void Flash(FakeEasyPdkProgrammer programmer, List<FlashProgress> stages)
    {
        Last = programmer;
        var flasher = new EasyPdkClientFlasher(() => [], (_, _) => new SerialReply([]), (port, _) =>
        {
            Assert.Equal("COM9", port);
            return programmer;
        });
        flasher.Flash(Program(), Shipped.Load("pms150g-bare"), new FlashOptions("COM9"), new Stages(stages));
    }

    /// <summary>The program's .hex: <see cref="Words"/> from word 0, 0x0555 at word 40 and 0x1AAA at word 70.</summary>
    private string Program()
    {
        using var stream = new MemoryStream();
        IntelHexImageFormat.Write(
            [.. new (int Word, ushort[] Words)[] { (0, Words), (40, [0x0555]), (70, [0x1AAA]) }.Select(block =>
                ((uint)(2 * block.Word), block.Words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) }).ToArray()))],
            0, stream);
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "Blink.hex");
        File.WriteAllText(path, Encoding.ASCII.GetString(stream.ToArray()));
        return path;
    }

    /// <summary>Keeps every stage reported, in order, as it comes.</summary>
    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }

    /// <summary>A programmer that never answers.</summary>
    private sealed class Silent : IEasyPdkLink
    {
        public string Name => "silent";

        public void Write(ReadOnlySpan<byte> bytes)
        {
        }

        public int Read(Span<byte> buffer, TimeSpan timeout) => 0;

        public void Dispose()
        {
        }
    }
}
