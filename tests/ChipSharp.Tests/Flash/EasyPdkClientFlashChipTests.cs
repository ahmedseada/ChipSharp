using System.Buffers.Binary;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6c: ChipSharp's own Easy PDK client ("easypdk-client") on every Padauk board, and <c>chipsharp start</c>. Against the
/// stand-in programmer (<see cref="FakeEasyPdkProgrammer"/>, PdkSharp 0.8's answers), no serial port: each board's chip
/// and its "programming" (fpdkicdata.c's facts: the flash chips' erase, the PMS154C's word 0 left out, the run VDD of
/// chipsharp start); the erase's payload; the PFS172's probe one bit early; a flash chip written as easypdkprog's write
/// writes it (probe, erase, blank check, write, verify, calibrate, read back) and each of its refusals; run mode ('X' with
/// its VDD, the chip's serial port in 'D' frames both ways, 'D' frames from before skipped, 'Q' at the end whatever
/// happened); --vdd held to the chip's range; a socket:// programmer; and what chipsharp start says to a board that is no
/// Padauk chip.
/// </summary>
public sealed class EasyPdkClientFlashChipTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the boards ----

    public static TheoryData<string, string, string, int, int, int, bool, bool, int, int> Boards() => new()
    {
        // board, IC, type, id, data bits, words, flash, word 0 left out, run min, run max (mV)
        { "pfs154-bare", "PFS154", "FLASH_1", 0xAA1, 14, 2048, true, false, 2000, 5500 },
        { "pfs172-bare", "PFS172", "FLASH_2", 0xCA6, 14, 2048, true, false, 0, 5000 },
        { "pfs122-bare", "PFS172", "FLASH_2", 0xCA6, 14, 2048, true, false, 1800, 5500 },   // written as a PFS172
        { "pfs173-bare", "PFS173", "FLASH_1", 0xEA2, 15, 3072, true, false, 0, 5000 },
        { "pms150c-bare", "PMS150C", "OTP1_2", 0xA16, 13, 1024, false, false, 2000, 5500 },
        { "pms152-bare", "PMS152", "OTP2_2", 0xA27, 14, 1280, false, false, 1800, 5500 },
        { "pms154c-bare", "PMS154C", "OTP1_2", 0xE06, 14, 2048, false, true, 1800, 5500 },
        { "pms171b-bare", "PMS171B", "OTP2_2", 0xD36, 14, 1536, false, false, 1800, 5500 },
        { "pms150g-bare", "PMS150G", "OTP1_2", 0x639, 13, 1024, false, false, 1800, 5500 },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void Every_Padauk_board_is_flashed_by_ChipSharps_own_client_from_its_chips_programming(string board, string ic,
        string type, int id, int dataBits, int words, bool flash, bool excludeFirst, int runMin, int runMax)
    {
        var target = Shipped.Load(board);
        var chip = PdkProgramming.Of(target);

        Assert.Equal("easypdk-client", target.Flasher);
        Assert.True(PdkStart.IsPadaukBoard(target));
        Assert.True(PdkStart.IsPadaukBoard(Shipped.Load(board + "-8mhz")));
        Assert.Equal((ic, type, (ushort)id, dataBits, words, !flash), (chip.Ic, chip.TypeName, chip.Id, chip.DataBits, chip.Words, chip.IsOtp));
        Assert.Equal(flash, chip.Erase is not null);
        Assert.Equal(flash, chip.EraseClocks > 0);
        Assert.Equal(excludeFirst, chip.ExcludeFirst);
        Assert.Equal((runMin, runMax), (chip.RunMinMillivolts, chip.RunMaxMillivolts));
        Assert.Equal(PdkWords.Of(target).Core, chip.DataBits);
        // no Padauk chip needs easypdkprog now: it is the fallback where easypdkprog 1.3 writes the chip (not the PMS150G)
        Assert.Empty(ChipSharp.Setup.TargetTools.Read(target).Flash);
        Assert.Equal(board == "pms150g-bare" ? [] : ["easypdkprog"], ChipSharp.Setup.TargetTools.Read(target).Fallback);
    }

    [Fact]
    public void The_erase_sends_the_id_the_type_the_four_voltages_and_the_clocks()
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = Pfs154() };
        var session = new EasyPdkSession(programmer);
        var chip = PdkProgramming.Of(Shipped.Load("pfs154-bare"));
        Array.Fill(programmer.Chip.Words, (ushort)0x1234);

        Assert.Equal(0xAA1, session.Erase(chip));

        // 0xAA1, FLASH_1, the command pair 2.5 and 5.5 V, the erase's 3.0 and 9.0 V, 2 clocks: 20 bytes
        Assert.Equal("A10A" + "F1" + "C4090000" + "7C150000" + "B80B0000" + "28230000" + "02",
            Convert.ToHexString(programmer.Sent.Single().Payload));
        Assert.All(programmer.Chip.Words, word => Assert.Equal(0x3FFF, word));
        Assert.Equal("The PMS150C is not a flash chip: it has no erase. (Parameter 'chip')",
            Assert.Throws<ArgumentException>(() => session.Erase(PdkProgramming.Of(Shipped.Load("pms150c-bare")))).Message);
    }

    [Fact]
    public void The_PMS154C_leaves_word_0_out_of_the_blank_check_and_the_verify_and_the_PFS172_answers_one_bit_early()
    {
        var pms154c = PdkProgramming.Of(Shipped.Load("pms154c-bare"));
        var programmer = new FakeEasyPdkProgrammer { Chip = new FakeSocketChip(0xE06, 0x12, 14, 2048) };
        programmer.Chip.Words[0] = 0x0123;   // the system's word 0, which the buffer's 0 does not match
        programmer.Buffer.AsSpan(2, 6).Fill(0xFF);
        var session = new EasyPdkSession(programmer);

        Assert.Equal(0xE06, session.BlankCheck(pms154c));
        Assert.Equal(0xE06, session.Verify(pms154c, 4));
        Assert.Equal(1, programmer.Sent[0].Payload[23]);   // 'Z': word 0 left out
        Assert.Equal(1, programmer.Sent[1].Payload[27]);   // 'V': the same
        var pms150c = PdkProgramming.Of(Shipped.Load("pms150c-bare"));
        var plain = new FakeEasyPdkProgrammer();
        new EasyPdkSession(plain).BlankCheck(pms150c);
        Assert.Equal(0, plain.Sent[0].Payload[23]);

        // the PFS172 answers the probe on 17 clocks, so the 16 read lose its last bit: 0x653 for 0xCA6; both are taken
        Assert.True(new ProbeResult(0x653, 4500, 2000, 0xF0).IsChip(0xF2, 14, 0xCA6));
        Assert.True(new ProbeResult(0xCA6, 4500, 2000, 0xF0).IsChip(0xF2, 14, 0xCA6));
        Assert.False(new ProbeResult(0xCA6, 4500, 2000, 0x12).IsChip(0xF2, 14, 0xCA6));   // an OTP chip's kind
        Assert.False(new ProbeResult(0xAA1, 4500, 2000, 0xF0).IsChip(0xF2, 14, 0xCA6));
        Assert.Equal(0xAA1, new ProbeResult(0x1AA1, 0, 0, 0xF0).Id(14));
    }

    // ---- a flash chip's flash ----

    [Fact]
    public void A_PFS154_is_erased_blank_checked_written_verified_calibrated_and_read_back()
    {
        var chip = Pfs154();
        Array.Fill(chip.Words, (ushort)0x0000);   // an old program's words: a flash chip is erased first
        var (programmer, stages) = Flash(chip);

        Assert.Equal([
            "COM9: PdkSharp programmer (FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3)",
            "COM9: the socket holds a PFS154 (FLASH_1, id 0xaa1)",
            "COM9: erasing the PFS154 (2 erase clocks at VDD 3.0 V, VPP 9.0 V)",
            "COM9: writing 14 words at VDD 5.8 V, VPP 8.5 V",
            "COM9: written and verified (14 words)",
            "COM9: calibrating the IHRC for a system clock of 2000000 Hz at 5.0 V",
            "COM9: IHRC calibrated: 2000120 Hz for 2000000 Hz at 5.0 V (IHRCR 0x84)",
            "COM9: written, verified and read back (its clock calibrated: IHRCR 0x84); the pfs154-bare runs it out of the " +
            "programmer's socket (in it: chipsharp start -t pfs154-bare)",
        ], stages.Select(stage => stage.Stage));
        Assert.Equal([0, 0.05, 0.1, 0.3, 0.6, 0.7, 0.85, 1], stages.Select(stage => stage.Fraction));
        // no first read (a flash chip holds nothing worth keeping), the erase, then as an OTP chip's write; the read back
        // whole (2048 words, 8 frames of 512 bytes); no 'Q' after a flash that worked
        Assert.Equal("IPEZSWVCSWRGGGGGGGG", programmer.Commands);
        Assert.True(programmer.Disposed);
        var words = Program14();
        var marker = PdkCalibrationLoop.Marker(words, 1);
        ushort[] expected = [words[0], .. PdkCalibrationLoop.Trimmed(14, marker.Register, 0x84), .. words[11..]];
        Assert.Equal(expected, chip.Words[..expected.Length]);
        Assert.All(chip.Words[expected.Length..], word => Assert.Equal(0x3FFF, word));
    }

    [Fact]
    public void Each_refusal_of_a_flash_chips_flash_says_what_happened_and_Q_switches_everything_off()
    {
        // the erase refused: nothing was written
        var (refused, error) = Failure(Pfs154(), programmer => programmer.EraseResult = 0xFFFE);
        Assert.Equal("The programmer on COM9 could not erase the PFS154: the programmer could not set the voltages that enter " +
            "programming mode (VPP, then VDD). Nothing was written.", error);
        Assert.Equal("IPEQ", refused.Commands);

        // a word the erase left: the chip is worn, or sits badly
        var (stuck, worn) = Failure(Pfs154(), programmer => programmer.StuckWords[100] = 0x0000);
        Assert.Equal("The PFS154 in the programmer on COM9 is not blank after its erase. Check that it sits well in the socket and " +
            "flash again; a chip that stays so is worn out. Nothing was written.", worn);
        Assert.Equal("IPEZQ", stuck.Commands);

        // a write that does not verify: a flash chip is flashed again, which erases it first
        var (_, verify) = Failure(Pfs154(), programmer => programmer.Refuse.Add('V'));
        Assert.Equal("The programmer on COM9 refused 'V' (it answered with an error frame): its firmware may be older than the " +
            "command, or the command's payload was cut short on the way.", verify);

        // the empty socket, and another chip in it
        var (_, empty) = Failure(null);
        Assert.Equal("Nothing answered in the programmer's socket on COM9: put the PFS154 in it, the right way round (its pin 1 " +
            "where the socket marks it), with every LED dark, and flash again. Nothing was written.", empty);
        var (_, other) = Failure(new FakeSocketChip(0xEA2, 0xF1, 15, 3072));
        Assert.Equal("The programmer's socket on COM9 holds a flash chip with id 0xea2, a PFS173, not the PFS154 (FLASH_1, id 0xaa1) " +
            "the target 'pfs154-bare' is for. Check the chip, and that it sits the right way round. Nothing was written.", other);
        var (_, pfs172) = Failure(new FakeSocketChip(0x653, 0xF2, 14, 2048));
        Assert.Contains("holds a flash chip with id 0xca6, a PFS172 or PFS122, not the PFS154", pfs172, StringComparison.Ordinal);
    }

    // ---- run mode ----

    [Fact]
    public void Run_mode_is_X_with_the_VDD_then_D_frames_both_ways_and_Q_at_the_end()
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = Pfs154() };
        var session = new EasyPdkSession(programmer);

        Assert.True(session.StartRunning(3300));
        Assert.Equal(('X', "E40C0000"), (programmer.Sent[^1].Command, Convert.ToHexString(programmer.Sent[^1].Payload)));
        Assert.True(programmer.Running);

        programmer.FromChip("Hello"u8.ToArray());
        Assert.Equal("Hello"u8.ToArray(), session.ReceiveRunning(TimeSpan.FromMilliseconds(50)));
        Assert.Empty(session.ReceiveRunning(TimeSpan.FromMilliseconds(50)));

        var long300 = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        session.SendRunning(long300);
        Assert.Equal(long300, programmer.ChipReceived);
        Assert.Equal([255, 45], programmer.Sent.Where(sent => sent.Command == 'D').Select(sent => sent.Payload.Length));

        // a 'D' frame left from before a command is not its answer
        programmer.FromChip([1, 2, 3]);
        Assert.Equal("FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3", session.Version().Text);

        Assert.True(session.Stop());
        Assert.False(programmer.Running);
        programmer.Refuse.Add('X');
        Assert.False(session.StartRunning(5000));
    }

    [Fact]
    public async Task Chipsharp_start_runs_the_chip_shows_its_serial_port_sends_what_is_typed_and_switches_everything_off()
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = Pfs154() };
        var said = new List<string>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        programmer.ChipGot = _ => cancel.Cancel();      // the run ends once what was typed reached the chip
        var output = new MemoryStream();
        var input = new MemoryStream("U?\n"u8.ToArray());
        var chip = PdkProgramming.Of(Shipped.Load("pfs154-bare"));
        var queued = false;
        var watched = new WatchedLink(programmer, () =>
        {
            if (programmer.Running && !queued)
            {
                queued = true;
                programmer.FromChip("count 1\n"u8.ToArray());
            }
        });

        await Task.Run(() => PdkStart.Run(watched, chip, 5000, output, input, said.Add, cancel.Token));

        Assert.Equal("count 1\n", Encoding.ASCII.GetString(output.ToArray()));
        Assert.Equal("U?\n"u8.ToArray(), programmer.ChipReceived);
        Assert.Equal('Q', programmer.Sent[^1].Command);
        Assert.False(programmer.Running);
        Assert.Equal([
            "COM9: PdkSharp programmer (FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3)",
            "COM9: the PFS154 runs in the programmer's socket at VDD 5.0 V; its serial port follows (the programmer finds its " +
            "speed from the chip's first 'U'), and what you type goes to it. Ctrl+C stops it and switches the supplies off.",
            "COM9: the PFS154 stopped; the supplies are off",
        ], said);

        // a programmer that refuses to run the chip: the failure, and 'Q' after it all the same
        var refusing = new FakeEasyPdkProgrammer { Chip = Pfs154() };
        refusing.Refuse.Add('X');
        said.Clear();
        Assert.Equal("The programmer on COM9 refused to run the chip at 4.5 V (it answered 'X' with an error frame): is a chip in " +
            "its socket, and its +15 V there?", Assert.Throws<ChipSharpException>(() =>
                PdkStart.Run(refusing, chip, 4500, new MemoryStream(), null, said.Add, CancellationToken.None)).Message);
        Assert.Equal("IXQ", refusing.Commands);
        Assert.Equal("COM9: the PFS154 stopped; the supplies are off", said[^1]);

        // one that does not answer 'Q': it says to unplug it
        said.Clear();
        Assert.Throws<ChipSharpException>(() => PdkStart.Run(new Mute(), chip, 4500, new MemoryStream(), null, said.Add,
            CancellationToken.None));
        Assert.Equal(["mute: the programmer did not answer 'Q' (everything off): unplug it before you take the chip out"], said);
    }

    [Theory]
    [InlineData("pfs154-bare", null, 5000)]
    [InlineData("pfs154-bare", "3.3", 3300)]
    [InlineData("pfs154-bare", " 2.0V ", 2000)]
    [InlineData("pfs154-bare", "5.5", 5500)]
    [InlineData("pfs172-bare", null, 5000)]
    [InlineData("pfs172-bare", "1.2", 1200)]   // no datasheet minimum known: easypdkprog's range alone
    [InlineData("pms150g-bare", "1.8", 1800)]
    public void The_run_VDD_is_5_V_or_vdd_within_the_chips_operating_voltage(string board, string? vdd, int millivolts)
    {
        Assert.Equal(millivolts, PdkStart.Millivolts(PdkProgramming.Of(Shipped.Load(board)), vdd, board));
    }

    [Fact]
    public void A_run_VDD_outside_the_chips_range_or_not_volts_is_refused_saying_the_range()
    {
        var pfs154 = PdkProgramming.Of(Shipped.Load("pfs154-bare"));
        Assert.Equal("--vdd 6: the PFS154 runs at 2.0 V to 5.5 V (its datasheet's operating voltage, the target's " +
            "\"programming.run\"); outside it the chip may be damaged or not run. Nothing was started.", Refusal(pfs154, "6"));
        Assert.Equal("--vdd 1.5: the PFS154 runs at 2.0 V to 5.5 V (its datasheet's operating voltage, the target's " +
            "\"programming.run\"); outside it the chip may be damaged or not run. Nothing was started.", Refusal(pfs154, "1.5"));
        Assert.Equal("--vdd three: the supply the PFS154 runs at, in volts, e.g. --vdd 3.3 (2.0 V to 5.5 V).", Refusal(pfs154, "three"));
        Assert.Equal("--vdd 25: the supply the PFS154 runs at, in volts, e.g. --vdd 3.3 (2.0 V to 5.5 V).", Refusal(pfs154, "25"));
        var pfs172 = PdkProgramming.Of(Shipped.Load("pfs172-bare"));
        Assert.Equal("--vdd 5.5: the PFS172 runs at up to 5.0 V (no datasheet range is known here: easypdkprog's own run VDD, " +
            "the target's \"programming.run\"); outside it the chip may be damaged or not run. Nothing was started.",
            Refusal(pfs172, "5.5"));
        Assert.Equal("Target 'my-board': its chip's \"programming\" says no VDD to run at (\"run\": { \"maxVdd\": volts }, its " +
            "datasheet's operating voltage), so chipsharp start cannot run it.",
            Refusal(pfs154 with { RunMinMillivolts = 0, RunMaxMillivolts = 0 }, null));

        static string Refusal(PdkProgramming chip, string? vdd) =>
            Assert.Throws<ChipSharpException>(() => PdkStart.Millivolts(chip, vdd, "my-board")).Message;
    }

    [Fact]
    public async Task Chipsharp_start_needs_a_Padauk_board_and_says_so_to_any_other()
    {
        Assert.False(PdkStart.IsPadaukBoard(Shipped.Load("uno")));
        Assert.False(PdkStart.IsPadaukBoard(Shipped.Load("pico")));

        var (code, _, error) = await ChipSharpCli.RunAsync("start", "-t", "uno");
        Assert.Equal(1, code);
        Assert.Equal("error: chipsharp start runs a chip in a programmer's socket; a uno runs its program after chipsharp flash: " +
            "open its port in a serial terminal.", error.Trim());

        (code, _, error) = await ChipSharpCli.RunAsync("start");
        Assert.Equal(1, code);
        Assert.Equal("error: chipsharp start needs the Padauk board whose chip is in the programmer's socket, with -t (e.g. -t " +
            "pfs154-bare).", error.Trim());

        (code, _, error) = await ChipSharpCli.RunAsync("start", "-t", "pfs154-bare", "--vdd", "7");
        Assert.Equal(1, code);
        Assert.StartsWith("error: --vdd 7: the PFS154 runs at 2.0 V to 5.5 V", error.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_socket_programmer_is_a_TCP_link_and_a_serial_one_a_port()
    {
        using var port = new LoopbackSerialPort(new EchoVersion());
        using var link = EasyPdkClientFlasher.OpenLink(port.Name, linesOn: true);

        Assert.IsType<SerialLinkEasyPdkLink>(link);
        Assert.Equal(port.Name, link.Name);
        Assert.Equal("FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3", new EasyPdkSession(link).Version().Text);
    }

    // ---- helpers ----

    /// <summary>A PFS154 in the socket, blank: FLASH_1, 14-bit words, 2048 of them.</summary>
    private static FakeSocketChip Pfs154() => new(0xAA1, 0xF1, 14, 2048);

    /// <summary>A PDK14 program: <c>nop</c>, the IHRC marker for 2 MHz at 5.0 V (words 1-10), three words more.</summary>
    private static ushort[] Program14() =>
        [0x0000, .. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk14), 0x1234, 0x0ABC, 0x2F05];

    private (FakeEasyPdkProgrammer Programmer, List<FlashProgress> Stages) Flash(FakeSocketChip? chip,
        Action<FakeEasyPdkProgrammer>? change = null)
    {
        var programmer = new FakeEasyPdkProgrammer { Chip = chip };
        change?.Invoke(programmer);
        var stages = new List<FlashProgress>();
        var flasher = new EasyPdkClientFlasher(() => [], (_, _) => new SerialReply([]), (_, _) => programmer);
        flasher.Flash(Hex(), Shipped.Load("pfs154-bare"), new FlashOptions("COM9"), new Stages(stages));
        return (programmer, stages);
    }

    private (FakeEasyPdkProgrammer Programmer, string Message) Failure(FakeSocketChip? chip,
        Action<FakeEasyPdkProgrammer>? change = null)
    {
        FakeEasyPdkProgrammer? used = null;
        var error = Assert.Throws<ChipSharpException>(() => Flash(chip, programmer =>
        {
            used = programmer;
            change?.Invoke(programmer);
        }));
        Assert.Equal('Q', used!.Sent[^1].Command);
        return (used, error.Message);
    }

    private string Hex()
    {
        var words = Program14();
        using var stream = new MemoryStream();
        IntelHexImageFormat.Write([(0u, words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) }).ToArray())], 0, stream);
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "Blink.hex");
        File.WriteAllBytes(path, stream.ToArray());
        return path;
    }

    /// <summary>A link that calls <paramref name="before"/> before each read: the test's hook into a running conversation.</summary>
    private sealed class WatchedLink(IEasyPdkLink link, Action before) : IEasyPdkLink
    {
        public string Name => link.Name;

        public void Write(ReadOnlySpan<byte> bytes) => link.Write(bytes);

        public int Read(Span<byte> buffer, TimeSpan timeout)
        {
            before();
            return link.Read(buffer, timeout);
        }

        public void Dispose() => link.Dispose();
    }

    /// <summary>A programmer that never answers.</summary>
    private sealed class Mute : IEasyPdkLink
    {
        public string Name => "mute";

        public void Write(ReadOnlySpan<byte> bytes)
        {
        }

        public int Read(Span<byte> buffer, TimeSpan timeout) => 0;

        public void Dispose()
        {
        }
    }

    /// <summary>A programmer on a TCP serial port that answers 'I' with PdkSharp's version.</summary>
    private sealed class EchoVersion : ISerialDevice
    {
        public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
        {
            if (bytes.Length >= 2 && bytes[0] == (byte)'I')
            {
                var text = "FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3\n"u8.ToArray();
                send([(byte)'A', (byte)text.Length, 0, .. text]);
            }
        }
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
