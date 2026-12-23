using ChipSharp.Abstractions;
using ChipSharp.Cli;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Setup;
using ChipSharp.Simulators;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The PMS150C (PDK13, one-time programmable: wave 2's C2) and the PFS173 (PDK15: C3) as their boards ship them: what
/// their files say (OTP, easypdkprog's IC, the stack kept, the registers, the tools), what the runtime writes for them
/// that differs from the PFS154, how deep the examples' stack goes in chipsim on the PMS150C's 64 bytes (C2's measures,
/// word for word), and flash's one-time programmable check on the PMS150C: its run in chipsim, the read-backs of a real
/// program, an image built for another chip. The rules every Padauk board is held to are
/// <see cref="PadaukCoreTests"/>' and <see cref="PadaukRuntimeTests"/>'; the examples' own runs,
/// <see cref="PadaukExampleTests"/>'.
/// </summary>
public sealed class Pms150cPfs173Tests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The boards' facts: one-time programmable (the PMS150C) or not, easypdkprog's IC, the stack the variables leave (the
    /// PMS150C's 36 of its 64 bytes; the PFS173 the PDK14's 48, from targets/arch/pdk14.json), the chip's I/O registers
    /// (22 on the PMS150C, 53 on the PFS173), SDCC to build, nothing to flash with (ChipSharp's own Easy PDK client, W6c)
    /// and easypdkprog as the fallback (<c>--with-fallback</c>, for <c>--flasher easypdkprog</c>), no driver (a CDC port).
    /// </summary>
    [Theory]
    [InlineData("pms150c-bare", true, "PMS150C", "36", 22, 1008, 64)]
    [InlineData("pms150c-bare-8mhz", true, "PMS150C", "36", 22, 1008, 64)]
    [InlineData("pfs173-bare", false, "PFS173", "48", 53, 3008, 256)]
    [InlineData("pfs173-bare-8mhz", false, "PFS173", "48", 53, 3008, 256)]
    public void The_PMS150C_and_PFS173_boards_say_their_chips_facts(string board, bool otp, string ic, string stack, int registers,
        int words, int ram)
    {
        var target = PadaukBoards.Targets.Load(board);
        var tools = TargetTools.Read(target);

        Assert.Equal(otp, OtpProgram.IsOneTimeProgrammable(target));
        Assert.Equal(new EasyPdkProgSettings(ic, otp), EasyPdkProgSettings.Read(target));
        Assert.Equal(stack, target.Setting("link.stack"));
        Assert.Equal(registers, target.Settings["ioRegisters"]!.AsObject().Count);
        Assert.Equal(((ulong)words * 2, (ulong)ram), (target.Memory["program"].End, target.Memory["ram"].End));
        Assert.Equal(["sdcc"], tools.Build);
        Assert.Empty(tools.Flash);
        Assert.Equal(["easypdkprog"], tools.Fallback);
        Assert.Equal("easypdk-client", target.Setting("flasher"));
        Assert.Empty(tools.Drivers);
    }

    [Fact]
    public void The_runtimes_include_has_no_TM3_on_the_PMS150C_and_the_PFS173s_registers_above_0x3f()
    {
        var pms150c = PadaukRuntime.IoInclude(PadaukBoards.Targets.Load("pms150c-bare"));
        var pfs173 = PadaukRuntime.IoInclude(PadaukBoards.Targets.Load("pfs173-bare"));

        Assert.Contains("    PADAUK_HAS_TM3 = 0\n", pms150c, StringComparison.Ordinal);
        Assert.DoesNotContain("IO_TM3", pms150c, StringComparison.Ordinal);
        Assert.DoesNotContain("IO_ROP", pms150c, StringComparison.Ordinal);
        Assert.Contains("    IO_TM2C = 0x1c\n", pms150c, StringComparison.Ordinal);
        Assert.Contains("    PADAUK_HAS_TM3 = 1\n", pfs173, StringComparison.Ordinal);
        Assert.Contains("    IO_ROP = 0x67\n", pfs173, StringComparison.Ordinal);
        Assert.Contains("    IO_ILRCR = 0x60\n", pfs173, StringComparison.Ordinal);
        Assert.Contains("    IO_TM2C = 0x30\n", pfs173, StringComparison.Ordinal);
        Assert.Contains("    IO_PB = 0x13\n", pfs173, StringComparison.Ordinal);
    }

    /// <summary>
    /// chipsim's --stack line (the line before its last, at the same time) for the examples on the PMS150C, as C2 measured
    /// them: the timer blink leaves 2 of the 64 bytes at worst, the deepest Main with the timer's handler on top; and on the
    /// PFS173, the traffic light (its button pressed at 2.5 s).
    /// </summary>
    [SdccTheory]
    [RunsLong]
    [InlineData("pms150c-bare", "padauk-blink", 1600, "",
        "stack: 18 bytes at its deepest (SP 0x0a to 0x1c), 36 of 64 bytes of RAM left; no interrupt came")]
    [InlineData("pms150c-bare-8mhz", "padauk-blink", 1600, "",
        "stack: 18 bytes at its deepest (SP 0x0a to 0x1c), 36 of 64 bytes of RAM left; no interrupt came")]
    [InlineData("pms150c-bare", "padauk-button", 1000, "PA0=low@200ms PA0=high@300ms PA0=low@500ms PA0=high@600ms",
        "stack: 28 bytes at its deepest (SP 0x0c to 0x28), 40 at worst (18 for the interrupt on 0x22, the deepest with " +
        "interrupts on), 12 of 64 bytes of RAM left at worst; 2 interrupts")]
    [InlineData("pms150c-bare", "padauk-timer-blink", 3000, "",
        "stack: 30 bytes at its deepest (SP 0x18 to 0x36), 38 at worst (20 for the interrupt on 0x2a, the deepest with " +
        "interrupts on), 2 of 64 bytes of RAM left at worst; 145 interrupts")]
    [InlineData("pms150c-bare-8mhz", "padauk-timer-blink", 3000, "",
        "stack: 30 bytes at its deepest (SP 0x18 to 0x36), 38 at worst (20 for the interrupt on 0x2a, the deepest with " +
        "interrupts on), 2 of 64 bytes of RAM left at worst; 150 interrupts")]
    [InlineData("pms150c-bare-8mhz", "padauk-hello", 1600, "",
        "stack: 24 bytes at its deepest (SP 0x16 to 0x2e), 18 of 64 bytes of RAM left; no interrupt came")]
    [InlineData("pfs173-bare", "padauk-traffic-light", 6000, "PA0=low@2500ms PA0=high@2700ms",
        "stack: 38 bytes at its deepest (SP 0x48 to 0x6e), 48 at worst (20 for the interrupt on 0x64, the deepest with " +
        "interrupts on), 136 of 256 bytes of RAM left at worst; 294 interrupts")]
    public async Task Chipsims_stack_line_says_how_deep_each_example_went_on_the_new_chips(string board, string example,
        int milliseconds, string inputs, string line)
    {
        // the SDCC route's builds, whose stack "link.stack" reserves room for (the own back end's has the build's bound)
        var (hex, _) = await PadaukCoreBuild.Example(example, board, _scratch, PadaukBackends.Sdcc);
        List<string> arguments = [hex, "--ms", milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "--stack"];
        foreach (var input in inputs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            arguments.AddRange(["--input", input]);
        }

        var run = Simulation.Run(SimulationOptions.Parse(PadaukBoards.Chip(board), [.. arguments]));

        output.WriteLine(run.Output);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.True(run.Lines.Count >= 2, run.Output);
        Assert.Equal(run.Lines[^1][..15], run.Lines[^2][..15]);
        Assert.Equal(line, run.Lines[^2][16..]);
    }

    /// <summary>The blink on the PMS150C at 2 MHz, as C2 ran it: PA4's lines to the microsecond.</summary>
    [SdccFact]
    public async Task The_blink_on_the_PMS150C_toggles_PA4_at_the_times_C2_measured()
    {
        var (hex, report) = await PadaukCoreBuild.Example("padauk-blink", "pms150c-bare", _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "pms150c", Image = hex, Milliseconds = 1600 });

        Assert.Equal("program 247 words of 1008 words (24.5%), RAM 9 bytes of 64 bytes (stack 36 bytes reserved)", report);
        Assert.Equal([(0.237, "low"), (0.269, "high"), (500.338, "low"), (1000.407, "high"), (1500.476, "low")],
            run.Pins.Where(change => change.Pin == "PA4").Select(change => (Math.Round(change.Milliseconds, 3), change.State)));
    }

    /// <summary>
    /// flash's check on the PMS150C runs the program in chipsim first: an example for 1000 ms of the chip's time, an empty
    /// program to its stopsys at 0.198 ms (2 MHz) or 0.164 ms (8 MHz), the 8 MHz board's hello as well.
    /// </summary>
    [SdccFact]
    public async Task Flashs_check_on_the_PMS150C_runs_the_empty_program_to_its_end_and_the_8_MHz_examples_for_a_second()
    {
        var dll = PadaukCoreBuild.Compile("class Program { static void Main() { } }", "Empty", Path.Combine(_scratch, "compiled"));
        foreach (var (board, ends) in new[] { ("pms150c-bare", "0.198"), ("pms150c-bare-8mhz", "0.164") })
        {
            var target = PadaukBoards.Targets.Load(board);
            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(_scratch, board));
            Assert.True(exitCode == 0, error);
            var empty = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[0];

            Assert.Equal($"{board}: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim pms150c): " +
                $"{ends} ms of the chip's time, to its end (the program has finished: stopsys stopped the clocks, and no input is " +
                "left to wake the chip), without going wrong", OtpRunCheck.Run(empty, target));
        }

        var eight = PadaukBoards.Targets.Load("pms150c-bare-8mhz");
        foreach (var example in new[] { "padauk-hello", "padauk-timer-blink" })
        {
            var (hex, _) = await PadaukCoreBuild.Example(example, "pms150c-bare-8mhz", _scratch);
            Assert.Equal("pms150c-bare-8mhz: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim " +
                "pms150c): 1000 ms of the chip's time without going wrong", OtpRunCheck.Run(hex, eight));
        }
    }

    /// <summary>
    /// A real program's read-backs on the PMS150C's 13-bit words: easypdkprog's read of a blank chip, of the chip it wrote and
    /// calibrated (mov a, #0x84; mov io 0x0b, a in the marker's words), of one it wrote without calibrating, and of a chip
    /// holding another program.
    /// </summary>
    [SdccFact]
    public async Task The_PMS150Cs_read_backs_of_the_blink_are_compared_in_13_bit_words()
    {
        var target = PadaukBoards.Targets.Load("pms150c-bare");
        var (hex, _) = await PadaukCoreBuild.Example("padauk-blink", "pms150c-bare", _scratch);
        var words = Words(hex);

        var program = OtpProgram.Read(hex, target);

        Assert.Equal((13, (ushort)0x1FFF, 1, 1008), (program.Core, program.Blank, program.Start, program.End));
        var marker = Assert.Single(program.Calibrations);
        Assert.Equal(0x062, marker);
        Assert.Equal(new OtpComparison(OtpChipState.Blank, "every word of its program memory is blank"), program.Compare(Chip()));
        var calibrated = Holding(words);
        calibrated[marker + 2] = 0x1784;    // mov a, #0x84
        calibrated[marker + 5] = 0x008B;    // mov io 0x0b, a
        for (var i = 0; i < 10; i++)
        {
            if (i is not (2 or 5))
            {
                calibrated[marker + i] = 0x0000;
            }
        }

        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, "its clock calibrated: IHRCR 0x84"), program.Compare(calibrated));
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgramUncalibrated,
            $"the IHRC calibration's words, 0x{marker:x3}-0x{marker + 9:x3}, do not hold a trim as easypdkprog writes it after a calibration"),
            program.Compare(Holding(words)));
        var other = (ushort[])calibrated.Clone();
        Assert.Equal(0x1709, other[2]);
        other[2] = 0x1708;
        Assert.Equal(new OtpComparison(OtpChipState.AnotherProgram, "word 0x002 holds 0x1708 where this program has 0x1709"),
            program.Compare(other));
    }

    /// <summary>
    /// An image built for another chip fails the PMS150C's check: the PFS173's blink puts its stack past the 64 bytes at
    /// once; on the PFS173's own board, a flash chip, there is nothing to check.
    /// </summary>
    [SdccFact]
    public async Task The_PFS173s_blink_fails_the_PMS150Cs_check_and_the_PFS173_has_none()
    {
        // the SDCC route's image, whose failure the message below describes (the own back end's fails too, elsewhere)
        var (hex, _) = await PadaukCoreBuild.Example("padauk-blink", "pfs173-bare", _scratch, PadaukBackends.Sdcc);

        var refused = Assert.Throws<ChipSharpException>(() => OtpRunCheck.Run(hex, PadaukBoards.Targets.Load("pms150c-bare"))).Message;

        Assert.StartsWith("'PadaukBlink.hex' did not run on ChipSharp's simulator of the pms150c: the program used RAM address 0xfe, " +
            "past the end of the 64 bytes of RAM, at pc 0x006 (SP 0xfe: the stack has grown past the end of RAM), after 0.085 ms " +
            "of the chip's time (of 1000 ms). The pms150c-bare's chip is one-time programmable: it is written once, for good, " +
            "so chipsharp flash writes only a program that runs there. Nothing was written.", refused, StringComparison.Ordinal);
        Assert.Null(OtpRunCheck.Run(hex, PadaukBoards.Targets.Load("pfs173-bare")));
    }

    /// <summary>The program's words by word address, from its .hex (two bytes a word, low byte first).</summary>
    private static Dictionary<int, ushort> Words(string hex)
    {
        var bytes = IntelHexFile.Read(hex).Blocks
            .SelectMany(block => block.Data.Select((value, i) => (Address: (int)block.Address + i, Value: value)))
            .ToDictionary(b => b.Address, b => b.Value);
        return bytes.Keys.Where(address => address % 2 == 0)
            .ToDictionary(address => address / 2, address => (ushort)(bytes[address] | bytes.GetValueOrDefault(address + 1) << 8));
    }

    /// <summary>A new PMS150C as easypdkprog reads it: 1024 blank 13-bit words but word 0 (the system's, not compared).</summary>
    private static ushort[] Chip()
    {
        var chip = new ushort[1024];
        Array.Fill(chip, (ushort)0x1FFF);
        chip[0] = 0x0F0F;
        return chip;
    }

    /// <summary>A PMS150C holding <paramref name="words"/> from word 1 on, as easypdkprog writes them (no calibration).</summary>
    private static ushort[] Holding(Dictionary<int, ushort> words)
    {
        var chip = Chip();
        foreach (var (address, word) in words.Where(word => word.Key > 0))
        {
            chip[address] = word;
        }

        return chip;
    }
}
