using ChipSharp.Abstractions;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Cli;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Programs built with SDCC for the Padauk cores and run in chipsim: how deep their stack goes (chipsim's --stack, on the
/// PFS154's examples), and runs on the PDK13's PMS150C and the PDK15's PFS173 (wave 2's C2 and C3: their boards'
/// targets/board/pms150c-bare.json and pfs173-bare.json). The examples' own runs on every board, these two chips'
/// included, are <see cref="PadaukExampleTests"/>'s.
/// </summary>
public sealed partial class PadaukCoreRunTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// --stack on the PFS154's button (pressed at 200 ms: the pin event's handler on top of Main) and blink (no
    /// interrupt): the line chipsim prints just before its last, at the same time, as C1b measured it.
    /// </summary>
    [SdccFact]
    [RunsLong]
    public async Task Chipsims_stack_line_says_how_deep_the_PFS154s_button_and_blink_went()
    {
        // the SDCC route's builds, whose stack "link.stack" reserves room for (the own back end's has the build's bound)
        var (button, _) = await PadaukCoreBuild.Example("padauk-button", "pfs154-bare", _scratch, PadaukBackends.Sdcc);
        var (blink, _) = await PadaukCoreBuild.Example("padauk-blink", "pfs154-bare", _scratch, PadaukBackends.Sdcc);

        var pressed = Simulation.Run(SimulationOptions.Parse("pfs154", [button, "--ms", "1000", "--input", "PA0=low@200ms", "--stack"]));
        var blinking = Simulation.Run(SimulationOptions.Parse("pfs154", [blink, "--ms", "1600", "--stack"]));

        output.WriteLine(pressed.Output + "\n" + blinking.Output);
        AssertStackLine(pressed, "stack: 28 bytes at its deepest (SP 0x0c to 0x28), 40 at worst (18 for the interrupt on 0x22, " +
            "the deepest with interrupts on), 76 of 128 bytes of RAM left at worst; 1 interrupt");
        AssertStackLine(blinking, "stack: 18 bytes at its deepest (SP 0x0a to 0x1c), 100 of 128 bytes of RAM left; no interrupt came");
        var chip = Assert.IsType<Pdk14Chip>(pressed.Chip);
        Assert.Equal((0x0c, 0x28, 0x22, 18, 1), (chip.Stack.Start, chip.Stack.Deepest, chip.Stack.DeepestWithInterruptsOn,
            chip.Stack.DeepestInterrupt, chip.Stack.Interrupts));
        Assert.InRange(chip.Stack.WorstCase, 0, chip.Model.RamBytes);
    }

    // ---- the PMS150C (PDK13): wave 2's C2 ----

    [SdccFact]
    public void A_blink_on_the_PMS150C_toggles_PA4_every_500_ms_and_a_pin_past_port_A_is_no_pin()
    {
        var target = PadaukBoards.Targets.Load("pms150c-bare");
        var (blink, _) = PadaukCoreBuild.Build("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            while (true)
            {
                Pin.Toggle(4);
                Timing.DelayMilliseconds(500);
            }
            """, "Blink", target, _scratch);
        // pin 8 (PB0 on the chips with port B) by a number known only as it runs: the runtime's table has no pin there
        var (past, _) = PadaukCoreBuild.Build("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            for (var pin = 4; pin <= 8; pin += 4)
            {
                Pin.Toggle(pin);
            }

            Timing.DelayMilliseconds(5);
            """, "PastPortA", target, _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "pms150c", Image = blink, Milliseconds = 1600 });
        var after = Simulation.Run(new SimulationOptions { Chip = "pms150c", Image = past, Milliseconds = 100 });

        var toggles = Levels(run, "PA4");
        Assert.True(run.ExitCode == 0 && toggles.Count == 5, run.Output);
        Assert.All(toggles.Skip(2).Zip(toggles.Skip(1)), pair => Assert.InRange(pair.First - pair.Second, 500, 500.2));
        Assert.True(after.ExitCode == 0, after.Output);
        Assert.StartsWith("stopped: the program has finished", after.Stopped, StringComparison.Ordinal);
        Assert.Equal(2, Levels(after, "PA4").Count); // Pin.Output's low, the toggle's high; pin 8 nothing
    }

    [SdccFact]
    public void The_PMS150Cs_console_sends_ints_uints_and_bools_at_57600_baud_at_2_MHz_and_115200_at_8_MHz()
    {
        const string Numbers = """
            using System;

            Console.WriteLine(-1234);
            Console.WriteLine(4000000000u);
            Console.WriteLine(true);
            Console.WriteLine(false);
            """;
        foreach (var (board, line) in new[]
        {
            ("pms150c-bare", "CONSOLE 57143 baud, 8N1 on PA7 (bit 17.500 us)"),
            ("pms150c-bare-8mhz", "CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)"),
        })
        {
            var (ihx, _) = PadaukCoreBuild.Build(Numbers, "Numbers", PadaukBoards.Targets.Load(board), _scratch);

            var run = Simulation.Run(SimulationOptions.Parse("pms150c", [ihx, "--ms", "50", "--console", "PA7"]));

            output.WriteLine(run.Output);
            Assert.Contains(run.Lines, printed => printed.EndsWith("] " + line, StringComparison.Ordinal));
            Assert.Equal(["-1234", "4000000000", "True", "False"], ConsoleLines(run));
        }
    }

    [SdccFact]
    public void A_button_on_the_PMS150Cs_PA0_toggles_PA4_through_the_pin_event()
    {
        var (ihx, _) = PadaukCoreBuild.Build("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Input(0, Pull.Up);
            Pin.WatchFalling(0);
            while (true)
            {
            }

            static partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Pressed() => Pin.Toggle(4);
            }
            """, "Button", PadaukBoards.Targets.Load("pms150c-bare"), _scratch);

        var run = Simulation.Run(SimulationOptions.Parse("pms150c", [ihx, "--ms", "70", "--input", "PA0=low@10ms",
            "--input", "PA0=high@20ms", "--input", "PA0=low@30ms", "--input", "PA0=high@40ms", "--input", "PA0=low@50ms"]));

        var toggles = Levels(run, "PA4").Skip(1).ToList();
        Assert.True(toggles.Count == 3, run.Output);
        Assert.All(toggles.Zip([10.0, 30.0, 50.0]), pair => Assert.InRange(pair.First, pair.Second, pair.Second + 0.15));
    }

    /// <summary>The PMS150C's 64 bytes: the timer blink's stack at worst, the timer's handler on top, leaves 2 (C1a's measure).</summary>
    [SdccFact]
    public async Task The_timer_blinks_stack_on_the_PMS150C_leaves_2_of_its_64_bytes_at_worst()
    {
        var (hex, _) = await PadaukCoreBuild.Example("padauk-timer-blink", "pms150c-bare", _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "pms150c", Image = hex, Milliseconds = 1600, Stack = true });

        output.WriteLine(run.Output);
        var chip = Assert.IsType<Pdk14Chip>(run.Chip);
        Assert.Equal((38, 2), (chip.Stack.WorstCaseBytes, chip.Model.RamBytes - chip.Stack.WorstCase));
    }

    [SdccFact]
    public async Task The_examples_that_fit_the_PMS150C_pass_flashs_one_time_programmable_run_check()
    {
        var target = PadaukBoards.Targets.Load("pms150c-bare");
        foreach (var example in new[] { "padauk-blink", "padauk-button", "padauk-timer-blink", "padauk-hello" })
        {
            var (hex, _) = await PadaukCoreBuild.Example(example, "pms150c-bare", _scratch);

            var said = OtpRunCheck.Run(hex, target);

            Assert.StartsWith("pms150c-bare: one-time programmable, so the program ran in ChipSharp's simulator first (chipsim " +
                "pms150c): ", said, StringComparison.Ordinal);
            Assert.EndsWith("without going wrong", said, StringComparison.Ordinal);
        }
    }

    // ---- the PFS173 (PDK15): wave 2's C3 ----

    [SdccFact]
    public void PWM_on_the_PFS173s_PB5_and_PA3_makes_the_frequencies_asked_for()
    {
        var (ihx, _) = PadaukCoreBuild.Build("""
            using ChipSharp.Hardware;

            Pwm.Output(13, 1000);
            Pwm.PulseMicroseconds(13, 300);
            Pwm.Output(3, 500);
            Pwm.PulseMicroseconds(3, 1000);
            Timing.DelayMilliseconds(100);
            """, "Pwm", PadaukBoards.Targets.Load("pfs173-bare"), _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "pfs173", Image = ihx, Milliseconds = 300 });

        output.WriteLine(run.Output);
        var pb5 = Pwm(run, "PB5").Last(period => period.Hertz > 0);
        var pa3 = Pwm(run, "PA3").Last(period => period.Hertz > 0);
        Assert.InRange(pb5.Hertz, 1007, 1009);
        Assert.InRange(pb5.HighMicroseconds, 292, 308);
        Assert.InRange(pa3.Hertz, 503, 505);
    }

    [SdccFact]
    public void Registers_reach_the_PFS173s_whole_IO_space_its_ROP_at_0x67()
    {
        var (ihx, _) = PadaukCoreBuild.Build("""
            using ChipSharp.Hardware;

            Registers.Write(103, 5);
            """, "Rop", PadaukBoards.Targets.Load("pfs173-bare"), _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "pfs173", Image = ihx, Milliseconds = 10 });

        Assert.Equal(3, run.ExitCode);
        Assert.StartsWith("stopped: the program wrote 0x05 to ROP (I/O 0x67)", run.Stopped, StringComparison.Ordinal);
    }

    [SdccFact]
    public async Task The_PFS173s_console_says_hello_at_57600_baud_at_2_MHz_and_115200_at_8_MHz()
    {
        foreach (var (board, line) in new[]
        {
            ("pfs173-bare", "CONSOLE 57143 baud, 8N1 on PA7 (bit 17.500 us)"),
            ("pfs173-bare-8mhz", "CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)"),
        })
        {
            var (hex, _) = await PadaukCoreBuild.Example("padauk-hello", board, _scratch);

            var run = Simulation.Run(SimulationOptions.Parse("pfs173", [hex, "--ms", "1600", "--console", "PA7"]));

            Assert.Contains(run.Lines, printed => printed.EndsWith("] " + line, StringComparison.Ordinal));
            Assert.Equal(["Hello World!", "Hello World!", "Hello World!"], ConsoleLines(run));
        }
    }

    /// <summary>
    /// The PDK15 runs what the PDK14 runs: the PFS173's blink on the PFS173's model with the PFS172's ILRC and every
    /// instruction allowed prints the PFS172's blink's pin lines on the PFS172, the same pins' changes in the same order,
    /// Pin.Output's at the same time and each toggle a few cycles later: the PDK15's Pin.Toggle has no xor io, a (it turns
    /// the interrupts off, reads the port, xors and writes it, and turns them back on), the same few cycles more each time
    /// round the loop. With its own ILRC, each line 0.100 ms earlier.
    /// </summary>
    [SdccFact]
    public async Task The_PFS173s_blink_runs_as_the_PFS172s()
    {
        // the SDCC route's images, which these models' timing is compared on (the own back end's run on every core in
        // PadaukBackendParityTests)
        var (pfs173, _) = await PadaukCoreBuild.Example("padauk-blink", "pfs173-bare", _scratch, PadaukBackends.Sdcc);
        var (pfs172, _) = await PadaukCoreBuild.Example("padauk-blink", "pfs172-bare", _scratch, PadaukBackends.Sdcc);
        var ticks = SimulatedChip.TicksPerSecond * 1600 / 1000;

        var reference = Pdk14Chip.Load(Pdk14Models.Pfs172, pfs172);
        var alike = Pdk14Chip.Load(Pdk14Models.Pfs173 with { TicksPerIlrc = 286, Unsupported = new Dictionary<PdkOp, string>() }, pfs173);
        var own = Pdk14Chip.Load(Pdk14Models.Pfs173, pfs173);
        List<string> referenceLines = [], alikeLines = [], ownLines = [];
        reference.Log = referenceLines.Add;
        alike.Log = alikeLines.Add;
        own.Log = ownLines.Add;
        foreach (var chip in new[] { reference, alike, own })
        {
            chip.Run(ticks);
        }

        var (referencePins, alikePins, ownPins) = (PinLines(referenceLines), PinLines(alikeLines), PinLines(ownLines));
        output.WriteLine(string.Join("\n", referencePins.Zip(alikePins, ownPins)));
        Assert.Equal(referencePins.Select(line => line.Text), alikePins.Select(line => line.Text));
        Assert.Equal(5, referencePins.Count); // Pin.Output's low, then 4 toggles
        var later = alikePins.Zip(referencePins, (alike, reference) => alike.At - reference.At).ToList();
        Assert.Equal(0, later[0], 0.0005);
        Assert.All(later.Skip(1), late => Assert.InRange(late, 0.001, 0.025));
        var more = later.Skip(1).Zip(later.Skip(2), (before, after) => after - before).ToList();
        Assert.All(more, step => Assert.Equal(more[0], step, 0.0005));
        Assert.InRange(more[0], 0.001, 0.01);
        // to a cycle at 2 MHz (0.5 us) and chipsim's microseconds
        Assert.Equal(alikePins.Select(line => line.At - 0.1), ownPins.Select(line => line.At), new Tolerance(0.0015));
        Assert.Equal(alikePins.Select(line => line.Text), ownPins.Select(line => line.Text));
    }

    private static void AssertStackLine(SimulationResult run, string line)
    {
        // the line before the last, "stopped:", at the same time
        Assert.True(run.Lines.Count >= 2, run.Output);
        Assert.Equal(run.Lines[^1][..15], run.Lines[^2][..15]);
        Assert.Equal(line, run.Lines[^2][16..]);
    }

    private static List<double> Levels(SimulationResult run, string pin) =>
        [.. run.Pins.Where(change => change.Pin == pin && change.State is "high" or "low").Select(change => change.Milliseconds)];

    private static List<string> ConsoleLines(SimulationResult run) =>
        [.. run.Lines.Select(line => ConsoleLine().Match(line)).Where(match => match.Success).Select(match => match.Groups[1].Value)];

    private static List<(double At, double Hertz, double HighMicroseconds)> Pwm(SimulationResult run, string pin) =>
    [
        .. run.Lines.Select(line => PwmLine().Match(line)).Where(match => match.Success && match.Groups["pin"].Value == pin)
            .Select(match => (Number(match.Groups["ms"].Value), Number(match.Groups["hz"].Value), Number(match.Groups["high"].Value))),
    ];

    private static List<(double At, string Text)> PinLines(IEnumerable<string> lines) =>
    [
        .. lines.Select(line => PinChange().Match(line)).Where(match => match.Success)
            .Select(match => (Number(match.Groups[1].Value), match.Groups[2].Value)),
    ];

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>Compares the times to within a tolerance.</summary>
    private sealed class Tolerance(double within) : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) <= within;

        public int GetHashCode(double value) => 0;
    }

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] CONSOLE: (.*)$")]
    private static partial Regex ConsoleLine();

    [GeneratedRegex(@"^\[\s*(?<ms>[0-9.]+) ms\] (?<pin>P[AB][0-7]) PWM (?<hz>[0-9.]+) Hz, duty [0-9.]+% \((?<high>[0-9.]+) us high\)$")]
    private static partial Regex PwmLine();

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (P[AB][0-7] (?:low|high|input.*))$")]
    private static partial Regex PinChange();
}
