using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Cli;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flash of a one-time programmable (OTP) Padauk chip, which every write burns for good: the program must fit the
/// chip and run in its simulator first (<see cref="OtpRunCheck"/>), then easypdkprog reads the chip and it is compared
/// with the program (<see cref="OtpProgram"/>): a blank chip is written, one that holds this program already is left as
/// it is, one that holds anything else is refused, and nothing is written. The OTP board is a test one ("otp-bare": the
/// pfs154-bare with <c>"otp": true</c> and the IC "PMS154C", so chipsim's PFS154 runs its programs), the chip a stand-in
/// easypdkprog's (<see cref="FakeEasyPdkProg"/>), the programs a few PDK14 words. A flash chip (the PFS154) is written as
/// before, without a read.
/// </summary>
public sealed class EasyPdkProgOtpTests : IDisposable
{
    private const string Board = "otp-bare";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly EasyPdkProgSettings Pms154c = new("PMS154C", Otp: true);

    /// <summary>The IHRC calibration's marker for 2 MHz at 5.0 V, as the pfs154-bare's start-up has it.</summary>
    private static readonly ushort[] Marker = [.. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000)];

    /// <summary>
    /// A program that runs for good: <c>nop</c> (word 0, as SDCC's start-up has it), the marker (words 1-10), then
    /// <c>wdreset</c> (0x0070) and <c>goto 11</c> (0x300B) for ever.
    /// </summary>
    private static readonly ushort[] Runs = [0x0000, .. Marker, 0x0070, 0x300B];

    /// <summary>The marker's words after easypdkprog's calibration (fpdkiccalib.c): the trim 0x84, IHRCR (0x0b).</summary>
    private static readonly ushort[] Calibrated = [0x0000, 0x0000, 0x2F84, 0x0000, 0x0000, 0x018B, 0x0000, 0x0000, 0x0000, 0x0000];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
    private readonly string _targetsFolder;
    private readonly TargetDescription _otp;

    public EasyPdkProgOtpTests()
    {
        _targetsFolder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            (Board, """{ "inherits": "pfs154-bare", "memory": { "program": { "otp": true } }, "easypdkprog": { "ic": "PMS154C" } }"""),
            ("pms999-bare", """
                { "inherits": "pdk14", "memory": { "program": { "origin": "0x0", "size": "4032", "wordSize": 2, "otp": true } } }
                """));
        _otp = new TargetLoader(_targetsFolder).Load(Board);
    }

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void A_chip_is_one_time_programmable_when_its_program_memory_says_so()
    {
        var pfs154 = Shipped.Load("pfs154-bare");

        Assert.False(OtpProgram.IsOneTimeProgrammable(pfs154));
        Assert.True(OtpProgram.IsOneTimeProgrammable(_otp));
        Assert.Equal(new EasyPdkProgSettings("PFS154"), EasyPdkProgSettings.Read(pfs154));
        Assert.Equal(Pms154c, EasyPdkProgSettings.Read(_otp));
        Assert.Equal(["-n", "PMS154C", "-p", "COM7", "read", @"C:\Blink\chip.hex"],
            EasyPdkProgFlasher.ReadArguments(Pms154c, "COM7", @"C:\Blink\chip.hex"));
        Assert.Equal(["-n", "PMS154C", "read", @"C:\Blink\chip.hex"], EasyPdkProgFlasher.ReadArguments(Pms154c, null, @"C:\Blink\chip.hex"));

        // the words compared: the program memory's (2016 words on this board) but word 0, the system's on an OTP chip
        var program = OtpProgram.Read(Program("Blink.hex", Runs), _otp);
        Assert.Equal((1, 2016), (program.Start, program.End));
        Assert.Equal([1], program.Calibrations);
    }

    [Fact]
    public void The_chip_is_compared_word_by_word_with_the_program_as_easypdkprog_writes_it()
    {
        var program = OtpProgram.Read(Program("Blink.hex", Runs), _otp);

        // a new chip: word 0 and the factory's words past the program memory are not compared
        Assert.Equal(OtpChipState.Blank, program.Compare(BlankChip()).State);

        // written and calibrated, with any trim; word 0 as the write left it, a nop or not
        var chip = Holding(Runs);
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, "its clock calibrated: IHRCR 0x84"), program.Compare(chip));
        chip[0] = 0x0000;
        chip[3] = 0x2F3C;
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, "its clock calibrated: IHRCR 0x3c"), program.Compare(chip));

        // the marker as it is (written with --nocalibrate), or the loop easypdkprog puts in its place (a failed
        // calibration: fpdkiccalib.c's PDK14 loop, its last word a goto back to the loop's start)
        var uncalibrated = new OtpComparison(OtpChipState.ThisProgramUncalibrated,
            "the IHRC calibration's words, 0x001-0x00a, do not hold a trim as easypdkprog writes it after a calibration");
        Assert.Equal(uncalibrated, program.Compare(Holding(Runs, calibrated: null)));
        Assert.Equal(uncalibrated, program.Compare(Holding(Runs,
            calibrated: [0x1ED1, 0x1F0D, 0x2FFF, 0x2801, 0x1ED0, 0x018B, 0x1910, 0x2801, 0x1CD0, 0x3005])));

        // a word past the program that is not blank, a word that differs: another program
        chip = Holding(Runs);
        chip[0x7DF] = 0x0000;
        Assert.Equal(new OtpComparison(OtpChipState.AnotherProgram, "word 0x7df holds 0x0000 where this program has 0x3fff"),
            program.Compare(chip));
        chip[12] = 0x300C;
        chip[13] = 0x0070;
        Assert.Equal(new OtpComparison(OtpChipState.AnotherProgram,
            "word 0x00c holds 0x300c where this program has 0x300b, and 2 more words differ"), program.Compare(chip));

        // a word the program does not fill stays blank: the chip must have it blank too
        var gap = OtpProgram.Read(Program("Gap.hex", [0x0000, 0x0070, 0x3001], (0x100, [0x0070, 0x3101])), _otp);
        var written = BlankChip();
        (written[1], written[2], written[0x100], written[0x101]) = (0x0070, 0x3001, 0x0070, 0x3101);
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, ""), gap.Compare(written));
        written[0x80] = 0x0000;
        Assert.Equal(OtpChipState.AnotherProgram, gap.Compare(written).State);
    }

    [Fact]
    public async Task A_program_that_does_not_fit_the_OTP_chip_or_has_no_words_is_refused_before_easypdkprog_runs()
    {
        var easypdkprog = Fake(BlankChip());

        Assert.Equal(
            "'Big.hex' does not fit the otp-bare's program memory: it fills word 0x7e0, and a program has words " +
            "0x000-0x7df there (2016 words). It was not built for this board: flash the program's .dll, or the .hex " +
            "chipsharp build -t otp-bare wrote. Nothing was written.",
            await Refused(easypdkprog, Program("Big.hex", Runs, (0x7E0, [0x0000]))));
        Assert.Equal("'Empty.hex' holds no program words: there is nothing to write. Nothing was written.",
            await Refused(easypdkprog, Write("Empty.hex", ":00000001FF\r\n")));
        Assert.Empty(easypdkprog.Calls);
    }

    [Fact]
    public async Task An_OTP_chip_is_read_first_and_a_blank_one_is_written()
    {
        var easypdkprog = Fake(BlankChip());
        var hex = Program("Blink.hex", Runs);
        var stages = new List<FlashProgress>();

        await Flasher(easypdkprog).FlashAsync(hex, _otp, new FlashOptions("COM7"), new Stages(stages), CancellationToken.None);

        // the read into a file of its own, deleted after; then the write as for a flash chip
        Assert.Equal(2, easypdkprog.Calls.Count);
        var read = ReadFile(easypdkprog.Calls[0]);
        Assert.Equal(Path.Combine(Path.GetTempPath(), "chipsharp-easypdkprog"), Path.GetDirectoryName(read));
        Assert.Equal(ProgrammerTool.CommandLine(EasyPdkProgFlasher.ReadArguments(Pms154c, "COM7", read)), easypdkprog.Calls[0]);
        Assert.False(File.Exists(read));
        Assert.Equal(ProgrammerTool.CommandLine(EasyPdkProgFlasher.Arguments(Pms154c, "COM7", hex)), easypdkprog.Calls[1]);
        Assert.Equal(File.ReadAllText(hex), easypdkprog.Written);
        Assert.Equal(
            [
                new FlashProgress("COM7: the PMS154C is one-time programmable, so it is read first: easypdkprog " +
                    easypdkprog.Calls[0], 0),
                new FlashProgress("COM7: the PMS154C is blank: writing it, once and for good", 0),
                new FlashProgress($"COM7: easypdkprog {easypdkprog.Calls[1]}", 0),
                new FlashProgress("COM7: IHRC calibrated: 1998750 Hz for 2000000 Hz at 5.00 V (IHRCR 0x84)", 1),
                new FlashProgress("COM7: written and verified; the otp-bare runs it out of the programmer's socket (in it: " +
                    "easypdkprog -p COM7 start)", 1),
            ],
            stages);
    }

    [Fact]
    public async Task An_OTP_chip_that_holds_this_program_already_is_left_as_it_is()
    {
        var easypdkprog = Fake(Holding(Runs));
        var stages = new List<FlashProgress>();

        await Flasher(easypdkprog).FlashAsync(Program("Blink.hex", Runs), _otp, new FlashOptions("COM7"), new Stages(stages),
            CancellationToken.None);

        Assert.Single(easypdkprog.Calls);
        Assert.Null(easypdkprog.Written);
        Assert.Equal(
            new FlashProgress("COM7: the PMS154C already holds this program (its clock calibrated: IHRCR 0x84), so " +
                "nothing was written; the otp-bare runs it out of the programmer's socket (in it: easypdkprog -p COM7 start)", 1),
            Assert.Single(stages.Skip(1)));
    }

    [Fact]
    public async Task An_OTP_chip_that_holds_anything_else_is_refused_and_nothing_is_written()
    {
        var hex = Program("Blink.hex", Runs);
        var other = Holding(Runs);
        other[12] = 0x300C;
        var easypdkprog = Fake(other);

        Assert.Equal(
            "The PMS154C in the Easy PDK programmer on COM7 already holds a program, and not this one: word 0x00c holds " +
            "0x300c where this program has 0x300b. A one-time programmable chip is written once, for good: it cannot be " +
            "erased or written again. Put a new, blank PMS154C in the socket and flash again. Nothing was written.",
            await Refused(easypdkprog, hex));

        easypdkprog.Chip = Hex(Holding(Runs, calibrated: null));
        Assert.Equal(
            "The PMS154C in the Easy PDK programmer on COM7 already holds this program, but not its calibrated clock: the " +
            "IHRC calibration's words, 0x001-0x00a, do not hold a trim as easypdkprog writes it after a calibration (the " +
            "calibration failed, or the chip was written with --nocalibrate). A one-time programmable chip is written " +
            "once, for good: it cannot be erased or written again. Put a new, blank PMS154C in the socket and flash again. " +
            "Nothing was written.",
            await Refused(easypdkprog, hex));

        // only the reads ran
        Assert.Equal(2, easypdkprog.Calls.Count);
        Assert.All(easypdkprog.Calls, call => Assert.Contains(" read ", call));
        Assert.Null(easypdkprog.Written);
    }

    [Fact]
    public async Task A_failed_read_or_blank_check_says_why_and_nothing_is_written()
    {
        var hex = Program("Blink.hex", Runs);
        var easypdkprog = new FakeEasyPdkProg(Path.Combine(_scratch, "easypdkprog"));

        // no chip that answers: the read fails, and the write never runs
        Assert.Equal(
            "easypdkprog could not read the PMS154C in the Easy PDK programmer on COM7 (exit code -4). A one-time " +
            "programmable chip is read before it is written, so nothing was written. The chip in the programmer's socket " +
            "did not answer as a PMS154C does: check that it is one, seated the right way round (pin 1 where the socket " +
            "shows it); easypdkprog -p COM7 probe says which IC is there.\n" +
            "easypdkprog said:\n" +
            "  Reading IC (2048 words)...FPDK_ERROR: command ack failed / wrong icid",
            await Refused(easypdkprog, hex));
        Assert.Single(easypdkprog.Calls);

        // its program memory reads blank, but easypdkprog's blank check of the whole chip fails (easypdkprog.c: -10)
        easypdkprog.Chip = Hex(BlankChip());
        easypdkprog.WriteFails("ERROR: Blank check failed.");
        Assert.Equal(
            "easypdkprog could not write 'Blink.hex' into the PMS154C in the Easy PDK programmer on COM7 (exit code -10). " +
            "The PMS154C is not blank, though its program memory read blank: a word past it (the fuse, the chip's last " +
            "words) was written before. A one-time programmable chip cannot be written again: put a new, blank PMS154C in " +
            "the socket and flash again. easypdkprog wrote nothing.\n" +
            "easypdkprog said:\n" +
            "  ERROR: Blank check failed.",
            await Refused(easypdkprog, hex));
    }

    [Fact]
    public async Task A_flash_chip_is_written_as_before_without_a_read()
    {
        // no chip to read: a read would fail
        var easypdkprog = new FakeEasyPdkProg(Path.Combine(_scratch, "easypdkprog"));
        var hex = Program("Blink.hex", Runs);
        var stages = new List<FlashProgress>();

        await Flasher(easypdkprog).FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions("COM7"), new Stages(stages),
            CancellationToken.None);

        Assert.Equal([ProgrammerTool.CommandLine(EasyPdkProgFlasher.Arguments(new EasyPdkProgSettings("PFS154"), "COM7", hex))],
            easypdkprog.Calls);
        Assert.Equal($"COM7: easypdkprog {easypdkprog.Calls[0]}", stages[0].Stage);
        Assert.Equal(3, stages.Count);
        Assert.Null(OtpRunCheck.Run(hex, Shipped.Load("pfs154-bare")));
    }

    [Fact]
    public void A_program_for_an_OTP_chip_must_run_in_its_simulator_first()
    {
        Assert.Equal(
            "otp-bare: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim pfs154): 1000 ms " +
            "of the chip's time without going wrong",
            OtpRunCheck.Run(Program("Blink.hex", Runs), _otp));

        // a program that ends (stopsys) ran too
        var ends = OtpRunCheck.Run(Program("Ends.hex", [0x0000, 0x0076]), _otp);
        Assert.StartsWith("otp-bare: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim " +
            "pfs154): 0.", ends);
        Assert.EndsWith(" ms of the chip's time, to its end (the program has finished: stopsys stopped the clocks, and no " +
            "input is left to wake the chip), without going wrong", ends);

        // the runtime's failure stop (reset), a word the image does not fill: refused, with what chipsim printed
        var reset = Assert.Throws<ChipSharpException>(() => OtpRunCheck.Run(Program("Fails.hex", [0x0000, 0x0075]), _otp)).Message;
        Assert.StartsWith("'Fails.hex' did not run on ChipSharp's simulator of the pfs154: the program reset the chip (reset) " +
            "at pc 0x0002, as a runtime does on a fatal error, after 0.", reset);
        Assert.Contains(" ms of the chip's time (of 1000 ms). The otp-bare's chip is one-time programmable: it is written " +
            "once, for good, so chipsharp flash writes only a program that runs there. Nothing was written.\nchipsim said:\n  ",
            reset);
        Assert.EndsWith("stopped: the program reset the chip (reset) at pc 0x0002, as a runtime does on a fatal error", reset);
        Assert.StartsWith("'Short.hex' did not run on ChipSharp's simulator of the pfs154: the program ran into program " +
            "memory the image does not fill, at pc 0x0004 (word 0x002)",
            Assert.Throws<ChipSharpException>(() => OtpRunCheck.Run(Program("Short.hex", [0x0000, 0x0070]), _otp)).Message);

        // one that does not fit is refused before it runs; a chip chipsim does not have cannot be checked
        Assert.StartsWith("'Big.hex' does not fit the otp-bare's program memory: it fills word 0x7e0",
            Assert.Throws<ChipSharpException>(() => OtpRunCheck.Run(Program("Big.hex", Runs, (0x7E0, [0x0000])), _otp)).Message);
        var none = Assert.Throws<ChipSharpException>(() =>
            OtpRunCheck.Run(Program("Blink.hex", Runs), new TargetLoader(_targetsFolder).Load("pms999-bare"))).Message;
        Assert.StartsWith("ChipSharp's simulator has none of the chips of the pms999-bare (pms999-bare -> pdk14; chipsim has " +
            "pfs154, ", none);
        Assert.EndsWith("), so chipsharp flash cannot run 'Blink.hex' there first. The pms999-bare's chip is one-time " +
            "programmable: it is written once, for good, so chipsharp flash writes only a program that runs there. Nothing " +
            "was written.", none);

        // a file that is not there, or not the board's .hex: chipsharp flash's own checks say what is wrong
        Assert.Null(OtpRunCheck.Run(Path.Combine(_scratch, "Missing.hex"), _otp));
        Assert.Null(OtpRunCheck.Run(Write("Blink.uf2", "UF2"), _otp));
    }

    [Fact]
    public async Task Flash_of_an_OTP_board_runs_the_program_in_chipsim_then_reads_the_chip_then_writes_it()
    {
        var easypdkprog = Fake(BlankChip());
        var hex = Program("Blink.hex", Runs);

        var (exitCode, printed, error) = await Chipsharp(easypdkprog, hex);

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal(2, easypdkprog.Calls.Count);
        Assert.Equal(
            [
                "otp-bare: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim pfs154): " +
                    "1000 ms of the chip's time without going wrong",
                $"COM7: the PMS154C is one-time programmable, so it is read first: easypdkprog {easypdkprog.Calls[0]}",
                "COM7: the PMS154C is blank: writing it, once and for good",
                $"COM7: easypdkprog -n PMS154C -p COM7 write {ChipSharpCli.Quoted(hex)}",
                "COM7: IHRC calibrated: 1998750 Hz for 2000000 Hz at 5.00 V (IHRCR 0x84)",
                "COM7: written and verified; the otp-bare runs it out of the programmer's socket (in it: easypdkprog -p " +
                    "COM7 start)",
            ],
            Lines(printed));

        // a program that does not run there: nothing is read or written
        var (failed, said, refused) = await Chipsharp(easypdkprog, Program("Fails.hex", [0x0000, 0x0075]));
        Assert.Equal(1, failed);
        Assert.Equal("", said);
        Assert.StartsWith("error: 'Fails.hex' did not run on ChipSharp's simulator of the pfs154: the program reset the chip",
            refused);
        Assert.Equal(2, easypdkprog.Calls.Count);
    }

    /// <summary>
    /// chipsharp flash of <paramref name="hex"/> on the OTP board, on COM7, with <paramref name="easypdkprog"/>: through
    /// --flasher easypdkprog, since the board's own (the pfs154-bare's) is ChipSharp's client (W6c).
    /// </summary>
    private Task<(int ExitCode, string Output, string Error)> Chipsharp(FakeEasyPdkProg easypdkprog, string hex) =>
        ChipSharpCli.RunWithAsync(_scratch, new Dictionary<string, string> { [EasyPdkProgFlasher.EasyPdkProgVariable] = easypdkprog.Path },
            "flash", hex, "-t", Board, "--targets", _targetsFolder, "--port", "COM7", "--flasher", "easypdkprog");

    /// <summary>The error of a flash of <paramref name="hex"/> on the OTP board, on COM7.</summary>
    private async Task<string> Refused(FakeEasyPdkProg easypdkprog, string hex) =>
        (await Assert.ThrowsAsync<ChipSharpException>(() =>
            Flasher(easypdkprog).FlashAsync(hex, _otp, new FlashOptions("COM7"), null, CancellationToken.None))).Message;

    /// <summary>The flasher with <paramref name="easypdkprog"/>, the port always given: no port is listed or asked.</summary>
    private static EasyPdkProgFlasher Flasher(FakeEasyPdkProg easypdkprog) =>
        new(name => name == EasyPdkProgFlasher.EasyPdkProgVariable ? easypdkprog.Path : null,
            () => throw new InvalidOperationException("A port was given."),
            (port, _) => throw new InvalidOperationException($"{port} was asked for the programmer's version."));

    /// <summary>A stand-in easypdkprog with <paramref name="chip"/> in its socket.</summary>
    private FakeEasyPdkProg Fake(ushort[] chip) =>
        new(Path.Combine(_scratch, "easypdkprog")) { Chip = Hex(chip) };

    /// <summary>The file a read wrote into: the last argument of its command line, as cmd has it (in quotes with a space).</summary>
    private static string ReadFile(string call) => call[(call.IndexOf(" read ", StringComparison.Ordinal) + 6)..].Trim('"');

    /// <summary>
    /// A PMS154C's 2048 words as easypdkprog reads a new one: blank, but word 0 (the system's) and the factory's words
    /// (the bandgap trim at 0x7F6, the fuse at 0x7FF), which are not compared.
    /// </summary>
    private static ushort[] BlankChip()
    {
        var words = new ushort[2048];
        Array.Fill(words, OtpProgram.BlankWord);
        (words[0], words[0x7F6], words[0x7FF]) = (0x0F0F, 0x0280, 0x3FFD);
        return words;
    }

    /// <summary>A chip after easypdkprog wrote <paramref name="program"/> into it and calibrated its clock (<see cref="Calibrated"/>).</summary>
    private static ushort[] Holding(ushort[] program) => Holding(program, Calibrated);

    /// <summary>
    /// A chip after easypdkprog wrote <paramref name="program"/> into it: its words from word 1, the marker's (words 1-10)
    /// as <paramref name="calibrated"/> has them (null: the marker as it is, written with --nocalibrate).
    /// </summary>
    private static ushort[] Holding(ushort[] program, ushort[]? calibrated)
    {
        var chip = BlankChip();
        program.AsSpan(1).CopyTo(chip.AsSpan(1));
        calibrated?.CopyTo(chip.AsSpan(1));
        return chip;
    }

    /// <summary>Intel HEX of <paramref name="words"/> from word 0, two bytes a word, low byte first (as easypdkprog writes it).</summary>
    private static string Hex(ushort[] words, params (int Word, ushort[] Words)[] more)
    {
        using var stream = new MemoryStream();
        IntelHexImageFormat.Write(
            [.. new[] { (Word: 0, Words: words) }.Concat(more).Select(block =>
                ((uint)(2 * block.Word), block.Words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) }).ToArray()))],
            0, stream);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    /// <summary>A program's .hex: <paramref name="words"/> from word 0, and <paramref name="more"/> where each says.</summary>
    private string Program(string name, ushort[] words, params (int Word, ushort[] Words)[] more) =>
        Write(name, Hex(words, more));

    private string Write(string name, string content)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static List<string> Lines(string text) => [.. text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Keeps every stage reported, in order, as it comes.</summary>
    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
