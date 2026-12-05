using System.Globalization;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The ATtiny85's and the Digispark's examples run in the ATtiny85's model (run.mjs --chip attiny85), each built as its
/// README says (dotnet build, then chipsharp build) and run with its README's own command: the blinks toggle their LED
/// (PB4, P1) every half second, the button on PB2 toggles PB4 through INT0, the serial examples print their count on the
/// console's pin (PB3, P0) at the bit width the runtime times, read with no console error. Each run goes on for the whole
/// time.
/// </summary>
public sealed partial class Attiny85ExampleTests
{
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blinks_toggle_their_LED_every_half_second()
    {
        foreach (var (example, pin) in new[] { ("attiny85-blink", "PB4"), ("digispark-blink", "PB1") })
        {
            var run = await RunReadmeAsync(example);

            var led = Levels(run, pin);
            Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
            Assert.InRange(led[1].Milliseconds, 0, 1); // Pin.Output (off), then the first toggle at once
            for (var i = 2; i < led.Count; i++)
            {
                Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
            }
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_PB2_toggles_the_LED_through_INT0_with_the_pins_pull_up_on()
    {
        var run = await RunReadmeAsync("attiny85-button");

        Assert.Equal("input pull-up", Assert.Single(run.Pins, p => p.Pin == "PB2").State);
        var led = Levels(run, "PB4");
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 200, 200.05);
        Assert.InRange(led[2].Milliseconds, 500, 500.05);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_examples_print_their_count_on_the_consoles_pin()
    {
        var chip = await RunReadmeAsync("attiny85-serial");

        Assert.Equal(["CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00 cycles, 0.6% fast)"],
            chip.After("CONSOLE 1"));
        Assert.Equal(
            ["ChipSharp on an ATtiny85: a count every second", "count 0, 25 C", "count 1, 25 C", "count 2, 25 C"],
            ConsoleLines(chip));
        var counts = chip.Times("CONSOLE: count");
        Assert.InRange(counts[1] - counts[0], 1000, 1005); // a second, and the line's own time

        var digispark = await RunReadmeAsync("digispark-serial");

        Assert.Equal(["CONSOLE 115385 baud, 8N1 on PB0 (bit 8.667 us = 143.00 cycles, 0.2% fast)"],
            digispark.After("CONSOLE 1"));
        var lines = ConsoleLines(digispark);
        Assert.Equal("ChipSharp on a Digispark: a count every second", lines[0]);
        Assert.Equal(["count 0", "count 1", "count 2"], lines.Skip(1).Select(line => line.Split(',')[0]));
        var up = lines.Skip(1).Select(line => int.Parse(line.Split(' ')[^2], CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(up[1] - up[0], 1000, 1005);
        Assert.Equal(["low", "high", "low", "high"], Levels(digispark, "PB1").Select(p => p.State));
    }

    /// <summary>
    /// Builds the example as its README says and runs the README's simulator command on the .hex, which the program's
    /// header gives too; the run must go on for the whole time, with no console error.
    /// </summary>
    private async Task<AvrSimulatorRun> RunReadmeAsync(string example)
    {
        var target = Target(example);
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(_scratch, example));
        var output = Path.Combine(_scratch, target);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output);
        Assert.True(exitCode == 0, error);
        var hex = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");

        var command = SimulatorCommand(example);
        Assert.Contains(command, Program(example), StringComparison.Ordinal);
        var words = Words(command)[3..];
        var ms = Array.IndexOf(words, "--ms");
        Assert.True(ms >= 0, $"{example}: the simulator's command has no --ms");
        var milliseconds = int.Parse(words[ms + 1], CultureInfo.InvariantCulture);

        var run = await AvrSimulator.RunAsync(hex, milliseconds, [.. words[..ms], .. words[(ms + 2)..]]);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{milliseconds} ms of simulated time have passed", run.Stopped);
        Assert.Empty(run.After("CONSOLE error"));
        return run;
    }

    /// <summary>The README's simulator command: the line of a code block that runs tools\avr-sim\run.mjs on the .hex.</summary>
    private static string SimulatorCommand(string example)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        return Readme(example).Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith(
            $@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\{Target(example)}\{project}.hex --chip attiny85 ",
            StringComparison.Ordinal));
    }

    /// <summary>The lines the console sent.</summary>
    private static List<string> ConsoleLines(AvrSimulatorRun run) =>
        [.. run.After("CONSOLE: ").Select(line => line["CONSOLE: ".Length..])];

    /// <summary>The pin's highs and lows.</summary>
    private static List<AvrPinChange> Levels(AvrSimulatorRun run, string pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low")];

    /// <summary>A command line's words: split at the spaces outside double quotes, the quotes taken away.</summary>
    private static string[] Words(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var (quoted, any) = (false, false);
        foreach (var c in line)
        {
            if (c == '"')
            {
                (quoted, any) = (!quoted, true);
            }
            else if (c == ' ' && !quoted)
            {
                if (any)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }
}
