using System.Globalization;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Pro Micro's examples run in the ATmega32U4 simulator, each built as its README says (dotnet build, then
/// chipsharp build -t promicro) and run with its README's own command, which the program's header gives too: the blink
/// toggles the RX LED (D17, PB0), the button on D2 toggles it through INT1, the serial example answers over the USB
/// console. Each run goes on for the whole time with no USB error, the PC having enumerated the board.
/// </summary>
public sealed partial class ProMicroExampleTests
{
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blink_toggles_the_RX_LED_on_PB0_every_half_second()
    {
        var run = await RunReadmeAsync("promicro-blink");

        var led = Levels(run, "D17");
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 0, 2); // Pin.Output (the LED lit), then the first toggle at once
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_D2_toggles_the_RX_LED_through_INT1_with_the_pins_pull_up_on()
    {
        var run = await RunReadmeAsync("promicro-button");

        Assert.Equal("input pull-up", Assert.Single(run.Pins, p => p.Pin == "D2").State);
        var led = Levels(run, "D17");
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 200, 200.05);
        Assert.InRange(led[2].Milliseconds, 500, 500.05);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_example_answers_its_commands_over_the_USB_console()
    {
        var run = await RunReadmeAsync("promicro-serial");

        Assert.Equal(
            ["", "ChipSharp on a Pro Micro. Commands: on, off, status", "> on", "LED on", "> status", "LED on, 2 commands"],
            ProMicroSimulatorTests.ConsoleLines(run));
        var lit = Assert.Single(Levels(run, "D17"), p => p.State == "low" && p.Milliseconds > 100);
        Assert.InRange(lit.Milliseconds, 400, 402);
        Assert.Empty(run.Usart0); // USART1 is not the console
    }

    /// <summary>
    /// Builds the example as its README says and runs the README's simulator command on the .hex; the run must go on for
    /// the whole time, with the board enumerated and no USB error.
    /// </summary>
    private async Task<AvrSimulatorRun> RunReadmeAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(_scratch, example));
        var output = Path.Combine(_scratch, "promicro");
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "promicro", "-o", output);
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
        Assert.Contains("USB SET_CONFIGURATION 1", run.After("USB SET_CONFIGURATION"));
        Assert.Empty(run.After("USB error"));
        return run;
    }

    /// <summary>The README's simulator command: the line of a code block that runs tools\avr-sim\run.mjs on the .hex.</summary>
    private static string SimulatorCommand(string example)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        return Readme(example).Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith(
            $@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\{project}.hex --chip atmega32u4 ", StringComparison.Ordinal));
    }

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
