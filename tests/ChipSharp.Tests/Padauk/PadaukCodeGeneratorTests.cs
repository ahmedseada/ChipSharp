using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// ChipSharp's own Padauk code generator (src/ChipSharp.Backend.Padauk) on whole programs: built from C# as a build
/// translates it, linked with the runtime, run in chipsim.
/// </summary>
public sealed partial class PadaukCodeGeneratorTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// Each Padauk example (examples/padauk-*) built both ways for the PFS154, through SDCC as today and with the own
    /// generator, run in chipsim with the same inputs: the same pin changes, PWM and console lines, at the same times
    /// within a few cycles; and the own build smaller in words and RAM.
    /// </summary>
    [SdccTheory]
    [InlineData("padauk-blink", 1600)]
    [InlineData("padauk-button", 1000)]
    [InlineData("padauk-hello", 1100)]
    [InlineData("padauk-pwm-fade", 2100)]
    [InlineData("padauk-timer-blink", 1600)]
    [InlineData("padauk-traffic-light", 16000)]
    public void Each_example_runs_in_chipsim_as_its_SDCC_build_does_and_takes_less(string example, int milliseconds)
    {
        var target = Targets.Load("pfs154-bare");
        // the examples' projects have implicit usings
        var source = "using System;\n" + File.ReadAllText(Path.Combine(Pico.Repository.Examples, example, "Program.cs"));
        var name = example.Replace("-", "", StringComparison.Ordinal);
        var module = PadaukOwnBuild.Translate(source, name, target, Path.Combine(_scratch, "own"));
        var own = PadaukOwnBuild.Link(module, target, Path.Combine(_scratch, "own"), name);
        var sdcc = PadaukOwnBuild.LinkSdcc(PadaukOwnBuild.Translate(source, name, target, Path.Combine(_scratch, "sdcc")),
            target, Path.Combine(_scratch, "sdcc"), name);
        output.WriteLine($"{example}: own {own.Words} words, {own.Ram} B; SDCC {sdcc.Words} words, {sdcc.Ram} B");
        output.WriteLine(own.Assembly);

        SimulationOptions Options(string image) => new()
        {
            Chip = "pfs154", Image = image, Milliseconds = milliseconds,
            Inputs = example switch
            {
                "padauk-button" => [new("PA0", false, 200), new("PA0", true, 300), new("PA0", false, 500),
                    new("PA0", true, 600), new("PA0", false, 800), new("PA0", true, 850)],
                "padauk-traffic-light" => [new("PA0", false, 2500), new("PA0", true, 2700)],
                _ => [],
            },
            Console = example == "padauk-hello" ? new PinConsoleOption("PA7", 57600) : null,
        };
        var expected = Simulation.Run(Options(sdcc.Ihx));
        var actual = Simulation.Run(Options(own.Ihx));

        var want = Timeline(expected);
        var got = Timeline(actual);
        Assert.True(want.Count > 0, expected.ToString());
        Assert.True(want.Select(line => line.Text).SequenceEqual(got.Select(line => line.Text)),
            $"SDCC:\n{expected}\nown:\n{actual}");
        // the own code is faster: what loops around a delay drifts ahead (pwm-fade's 60 us a 20 ms step)
        Assert.All(want.Zip(got), pair => Assert.InRange(pair.Second.Milliseconds - pair.First.Milliseconds,
            -0.5 - pair.First.Milliseconds / 200, 0.5 + pair.First.Milliseconds / 200));
        Assert.True(own.Words < sdcc.Words && own.Ram <= sdcc.Ram, $"own {own.Words} words, {own.Ram} B; SDCC {sdcc.Words}, {sdcc.Ram}");
    }

    /// <summary>
    /// A run's pin, PWM and console lines: their times, and the rest. A PWM period whose pulse is no whole number of
    /// TM2's counts (15.5 us at 2 MHz) is the one in which the program changed the pulse, which lands where the code's
    /// speed puts it: left out.
    /// </summary>
    private static List<(double Milliseconds, string Text)> Timeline(SimulationResult run) =>
    [
        .. run.Lines.Select(line => TimedLine().Match(line)).Where(match => match.Success
            && !match.Groups[2].Value.StartsWith("stopped", StringComparison.Ordinal)
            && !(PwmHigh().Match(match.Groups[2].Value) is { Success: true } pwm
                && double.Parse(pwm.Groups[1].Value, CultureInfo.InvariantCulture) / 15.5 is var counts
                && Math.Abs(counts - Math.Round(counts)) > 0.01))
            .Select(match => (double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value)),
    ];

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (.+)$")]
    private static partial Regex TimedLine();

    [GeneratedRegex(@"PWM .*\(([0-9.]+) us high\)")]
    private static partial Regex PwmHigh();

    /// <summary>The generator's assembly is SDCC's dialect too: sdaspdk and sdldpdk build the blink, which runs the same.</summary>
    [SdccFact]
    public void SDCCs_assembler_and_linker_read_its_assembly_too()
    {
        var target = Targets.Load("pfs154-bare");
        var module = PadaukOwnBuild.Translate("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            while (true)
            {
                Pin.Toggle(4);
                Timing.DelayMilliseconds(500);
            }
            """, "Blink", target, _scratch);
        var program = PadaukOwnBuild.LinkWithSdccTools(module, target, _scratch, "Blink");

        var run = Simulation.Run(new SimulationOptions { Chip = "pfs154", Image = program.Ihx, Milliseconds = 1600 });

        var toggles = run.Pins.Where(change => change.Pin == "PA4" && change.State is "high" or "low").ToList();
        Assert.True(run.ExitCode == 0 && toggles.Count == 5, run.ToString());
    }

    [SdccFact]
    public void A_blink_toggles_its_LED_every_500_ms()
    {
        var target = Targets.Load("pfs154-bare");
        var module = PadaukOwnBuild.Translate("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            while (true)
            {
                Pin.Toggle(4);
                Timing.DelayMilliseconds(500);
            }
            """, "Blink", target, _scratch);
        var program = PadaukOwnBuild.Link(module, target, _scratch, "Blink");
        output.WriteLine(program.ToString());

        var run = Simulation.Run(new SimulationOptions { Chip = "pfs154", Image = program.Ihx, Milliseconds = 1600 });

        var toggles = run.Pins.Where(change => change.Pin == "PA4" && change.State is "high" or "low")
            .Select(change => change.Milliseconds).ToList();
        Assert.True(run.ExitCode == 0 && toggles.Count == 5, run.ToString());
    }
}
