using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// The black CH32V003F4P6 core board with a USB-C port (<c>ch32v003-core</c>; not yet tried on a real board): the chip's
/// file flashed with wlink through a WCH-LinkE as the evaluation board is, all 18 of the chip's pins on its headers and
/// no crystal, so PA1 and PA2 are a program's there (the evaluation board wires them to its crystal); PD1 (SWIO, the red
/// LED's pin) and PD7 (NRST) refused with what they are on the board; its button from PC0 to VDD, read without a warning
/// and warned of as an output. And the CH32V003 examples, each built for it, the same bytes as for the evaluation board,
/// and its blink run in chipsim's ch32v003.
/// </summary>
public sealed class Ch32v003CoreBoardTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static TargetDescription Board => Shipped.Load("ch32v003-core");

    private static TargetDescription Evaluation => Shipped.Load("ch32v003-evt");

    [Fact]
    public void The_board_is_the_chip_flashed_with_wlink_through_a_WCH_LinkE_with_its_button_on_PC0()
    {
        var board = Board;
        var tools = TargetTools.Read(board);

        Assert.Equal(["ch32v003-core", "ch32v003", "riscv32e", "riscv32"], board.InheritanceChain);
        Assert.Equal(("ch32v003", "bin", "wch-link", "CH32V003", "48000000"),   // ChipSharp's own (wave 6); wlink its fallback
            (board.Runtime, board.Image, board.Flasher, board.Setting("wlink.chip"), board.Setting("clockHz")));
        Assert.Equal(Evaluation.Memory, board.Memory);
        Assert.Equal("16", board.Pins["BUTTON"]);
        Assert.Empty(tools.Flash);
        Assert.Equal(["wlink"], tools.Fallback);
        Assert.Equal([("1A86", "8010")], tools.Drivers.Select(hint => DriverCheck.UsbIds(hint).Single()));
    }

    /// <summary>
    /// The board has no crystal: PA1 and PA2 are a program's as plain pins, watched, as analog inputs (A1, A0) and PA1
    /// as TIM1's channel 2, where the evaluation board refuses them all.
    /// </summary>
    [Fact]
    public void PA1_and_PA2_are_a_programs_where_the_evaluation_board_wires_them_to_its_crystal()
    {
        var assembly = CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Hardware;

            Pin.Output(1);
            Pin.Input(2, Pull.Up);
            Pin.Watch(2);
            Adc.Input(1);
            Adc.Input(2);
            Console.WriteLine(Adc.Read(2));
            Pwm.Output(1, 1000);
            Pin.Output(24);
            Pin.Input(16, Pull.Down);

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(24);
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "CrystalPins");

        var core = Ch32v003Build.Check(assembly, "CrystalPins", Board);
        var evaluation = Ch32v003Build.Check(assembly, "CrystalPins", Evaluation);

        Assert.True(core.IsSupported, string.Join("\n", core.Groups.Select(group => group.Line)));
        Assert.Empty(core.Warnings);
        var problems = string.Join("\n", evaluation.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
        Assert.Contains("pin 1 (PA1) cannot be a pin a program uses on the target 'ch32v003-evt'", problems);
        Assert.Contains("pin 2 (PA2) cannot be watched", problems);
        Assert.Contains("pin 1 (PA1) cannot be an analog input", problems);
        Assert.Contains("pin 1 (PA1) cannot be a PWM output", problems);
    }

    [Fact]
    public void SWIO_and_NRST_are_refused_saying_what_they_are_on_the_board()
    {
        var analysis = PinUseCheckTests.Check(Board, """
            Pin.Output(25);
            Pin.Input(31, Pull.Up);
            """);

        Assert.False(analysis.IsSupported);
        var problems = string.Join("\n", analysis.Problems.Select(problem => problem.Line));
        Assert.Contains("pin 25 (PD1) cannot be a pin a program uses on the target 'ch32v003-core'", problems);
        Assert.Contains("pin 25 (PD1) is SWIO, the one wire a WCH-LinkE programs the chip through (the header's SWD), and the " +
            "board's red LED, lit while it is low.", problems);
        Assert.Contains("pin 31 (PD7) cannot be a pin a program uses on the target 'ch32v003-core'", problems);
        Assert.Contains("pin 31 (PD7) is NRST, the chip's reset pin (the option bytes' RST_MODE).", problems);
    }

    /// <summary>
    /// PC0's button joins it to VDD while held: read (Pull.Down, watched) it gets no warning; driven, as a plain output or
    /// TIM2's channel 3, it does, as a low output would short VDD while the button is held. The evaluation board's PC0 is
    /// a plain pin.
    /// </summary>
    [Fact]
    public void The_button_on_PC0_read_is_not_warned_of_and_driven_it_is()
    {
        var read = PinUseCheckTests.Check(Board, """
            Pin.Input(16, Pull.Down);
            Pin.WatchRising(16);
            var pressed = Pin.Read(16);

            [Interrupt(Event.Pin)]
            static void Pressed() { }
            """);
        const string Driven = """
            Pin.Output(16);
            Pwm.Output(16, 1000);
            """;
        var driven = PinUseCheckTests.Check(Board, Driven);

        Assert.True(read.IsSupported && driven.IsSupported, string.Join("\n", read.Problems.Concat(driven.Problems)));
        Assert.Empty(read.Warnings);
        var warning = Assert.Single(driven.WarningGroups);
        Assert.Equal("pin 16 (PC0)", warning.Api);
        Assert.StartsWith("pin 16 (PC0) has a caveat on the target 'ch32v003-core': 2 places in", warning.Line, StringComparison.Ordinal);
        Assert.EndsWith("pin 16 (PC0) is the board's button, which joins it to VDD while held (read it with Pull.Down: a press " +
            "reads high), so an output driving it low while the button is held shorts VDD to ground through the pin.",
            warning.Line);
        Assert.Empty(PinUseCheckTests.Check(Evaluation, Driven).Warnings);
    }

    /// <summary>
    /// Each CH32V003 example, built as its README says (dotnet build, then chipsharp build of its .dll) for the core board
    /// and for the evaluation board: the same .bin, byte for byte, as the two boards differ in what chipsharp check
    /// allows alone; the memory report the same, and the boot count's storage line (its area in the flash after the
    /// program); the traffic light, whose red light is PC0, warned of the button there.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task Every_CH32V003_example_builds_for_the_core_board_to_the_bytes_it_builds_to_for_the_evaluation_board()
    {
        var examples = Directory.GetDirectories(Repository.Examples, "ch32v003-*").Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ToList();
        Assert.Contains("ch32v003-blink", examples);

        foreach (var example in examples)
        {
            var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example!), Path.Combine(_scratch, example!));
            var evaluation = await BuildAsync(dll, "ch32v003-evt", example!);
            var core = await BuildAsync(dll, "ch32v003-core", example!);
            output.WriteLine($"{example}: {core.Report}");

            Assert.True(File.ReadAllBytes(evaluation.Bin).AsSpan().SequenceEqual(File.ReadAllBytes(core.Bin)), example);
            Assert.Equal(evaluation.Report, core.Report);
            Assert.Equal(evaluation.Storage, core.Storage);
            Assert.Equal(example == "ch32v003-storage", core.Storage is not null);
            Assert.Equal("", evaluation.Warnings);
            if (example == "ch32v003-traffic-light")
            {
                Assert.StartsWith("warning: pin 16 (PC0) has a caveat on the target 'ch32v003-core'", core.Warnings,
                    StringComparison.Ordinal);
            }
            else
            {
                Assert.True(core.Warnings.Length == 0, $"{example}: {core.Warnings}");
            }
        }
    }

    /// <summary>
    /// The blink, built for the core board as its README says and run in chipsim's ch32v003: PD0, where the LED stands
    /// in for LED1 (from V, lit while low), low at once, then high and low every 500 ms.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_blink_built_for_the_core_board_toggles_PD0_every_half_second_in_chipsim()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("ch32v003-blink"), _scratch);
        var built = await BuildAsync(dll, "ch32v003-core", "ch32v003-blink");

        var run = Simulation.Run(SimulationOptions.Parse("ch32v003", [built.Bin, "--ms", "1600"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith(" ms of simulated time have passed", run.Stopped, StringComparison.Ordinal);
        var led = run.Pins.Where(p => p.Pin == "PD0").ToList();
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.05);
        }
    }

    /// <summary>
    /// What chipsharp build made and printed: the .bin, the memory report, the storage line of a program that uses Storage
    /// (where its area is) or null, the warnings (standard error).
    /// </summary>
    private sealed record Built(string Bin, string Report, string? Storage, string Warnings);

    private async Task<Built> BuildAsync(string dll, string board, string example)
    {
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o",
            Path.Combine(_scratch, example, board));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        // the storage line comes after the memory report
        var storage = lines.Length == 3 && lines[2].StartsWith("storage ", StringComparison.Ordinal) ? lines[2] : null;
        Assert.True(lines.Length == (storage is null ? 2 : 3), printed);
        Assert.Equal(".bin", Path.GetExtension(lines[0]));
        return new Built(lines[0], lines[1], storage, error.Trim());
    }
}
