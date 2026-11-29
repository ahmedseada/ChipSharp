using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the Arduino Uno (examples/uno-*), built the way the README says (dotnet build of the
/// project, then <c>chipsharp build -t uno</c> of its .dll) and run in the avr8js simulator with what their Wokwi
/// circuit would give them (a button pressed, a knob turned, an LCD and a real-time clock on the I2C bus); and their
/// circuits (diagram.json): the Uno's own pins wired directly to the parts, on the pins the program uses, with no wire
/// across a part. The projects that show whole circuits (the traffic light, the clock, the servo) are in
/// UnoExampleTests.Projects.cs.
/// </summary>
public sealed partial class UnoExampleTests : IDisposable
{
    private const int Milliseconds = 1600;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blink_toggles_D13_every_half_second()
    {
        var hex = await BuildAsync("uno-blink");

        var run = await AvrSimulator.RunAsync(hex, Milliseconds);

        var led = Led(run);
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 0, 0.1); // Pin.Output, then the first toggle at once
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_D13_from_the_timer_event_every_half_second()
    {
        var hex = await BuildAsync("uno-timer-blink");

        var run = await AvrSimulator.RunAsync(hex, Milliseconds);

        var led = Led(run);
        Assert.Equal(["low", "high", "low", "high"], led.Select(p => p.State));
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500 * i, 500 * i + 0.1);
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_D2_toggles_D13_on_each_press_with_the_pins_pull_up_on()
    {
        var hex = await BuildAsync("uno-button");

        // pressed (D2 to GND) at 200, 500 and 800 ms, let go 100 ms or 50 ms later
        var run = await AvrSimulator.RunAsync(hex, 1000,
            "--input", "D2=low@200ms", "--input", "D2=high@300ms", "--input", "D2=low@500ms", "--input", "D2=high@600ms",
            "--input", "D2=low@800ms", "--input", "D2=high@850ms");

        var d2 = Assert.Single(run.Pins, p => p.Pin == "D2"); // the program's own change: input, pull-up on
        Assert.Equal("input pull-up", d2.State);
        var led = Led(run);
        Assert.Equal(["low", "high", "low", "high"], led.Select(p => p.State));
        double[] presses = [200, 500, 800];
        for (var i = 0; i < presses.Length; i++)
        {
            Assert.InRange(led[i + 1].Milliseconds, presses[i], presses[i] + 0.05); // INT0, at once
        }
    }

    /// <summary>
    /// The serial example: its first line and a count each second on USART0 at 115200 baud (U2X: 117647 really), and
    /// what is typed (sent to D0) comes straight back, between two counts.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_example_counts_every_second_and_sends_back_what_is_typed()
    {
        var hex = await BuildAsync("uno-serial");

        var run = await AvrSimulator.RunAsync(hex, 2500, "--send", @"hi Uno\r\n@1300ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("ChipSharp on an Arduino Uno: a count every second; type, and it comes back\r\n" +
            "count 0\r\ncount 1\r\nhi Uno\r\ncount 2\r\n", System.Text.Encoding.ASCII.GetString(run.Usart0));
        Assert.InRange(run.Usart0BaudRates[^1], 115_200 * 0.97, 115_200 * 1.03);
        var counts = run.Usart0Lines.Where(line => line.StartsWith("count", StringComparison.Ordinal)).ToList();
        Assert.Equal(["count 0", "count 1", "count 2"], counts);
    }

    [Fact]
    public void There_are_examples_for_the_Uno_each_with_a_Wokwi_circuit()
    {
        Assert.Equal(
            ["uno-blink", "uno-button", "uno-lcd-clock", "uno-serial", "uno-servo", "uno-timer-blink", "uno-traffic-light"],
            Examples());
        Assert.All(Examples(), example => Assert.True(File.Exists(Path.Combine(Repository.Examples, example, "diagram.json"))));
    }

    [Fact]
    public void Each_circuit_wires_the_pins_its_program_uses_directly_and_no_wire_crosses_a_part()
    {
        foreach (var example in Examples())
        {
            var diagram = WokwiCircuit.Read(Path.Combine(Repository.Examples, example, "diagram.json"));

            // the Uno at the top left; parts whose pins this test knows, not turned; no resistors (Wokwi needs none)
            var uno = Assert.Single(diagram.Parts, part => part.Type == "wokwi-arduino-uno");
            Assert.Equal(("uno", 0.0, 0.0), (uno.Id, uno.Left, uno.Top));
            Assert.All(diagram.Parts, part => Assert.True(WokwiCircuit.Geometry.ContainsKey(part.Type), $"{example}: {part.Type}"));
            Assert.All(diagram.Parts, part => Assert.Equal(0, part.Rotate));

            // the Uno's pins the program uses are wired, and only those (its LED "L", D13, is on the board)
            var used = PinsUsed(example);
            var wired = diagram.Wires.SelectMany(wire => new[] { wire.From, wire.To })
                .Where(end => end.StartsWith("uno:", StringComparison.Ordinal) && UnoSignal().IsMatch(end[4..]))
                .Select(end => end[4..]).ToHashSet();
            Assert.Subset(used, wired);
            Assert.Subset(wired.Union(["13"]).ToHashSet(), used.Union(["13"]).ToHashSet());

            foreach (var wire in diagram.Wires)
            {
                diagram.CheckWire(example, wire);
            }
        }

        var blink = WokwiCircuit.Read(Path.Combine(Repository.Examples, "uno-blink", "diagram.json"));
        Assert.True(blink.Joined("led:A", "uno:13"));
        Assert.True(blink.Joined("led:C", "uno:GND.1"));
        Assert.Equal(File.ReadAllText(Path.Combine(Repository.Examples, "uno-blink", "diagram.json")),
            File.ReadAllText(Path.Combine(Repository.Examples, "uno-timer-blink", "diagram.json")));

        // the button: one side (contact 2) on D2, the other (contact 1) on GND; pressing joins them; no bounce
        var button = WokwiCircuit.Read(Path.Combine(Repository.Examples, "uno-button", "diagram.json"));
        Assert.True(button.Joined("btn:2.r", "uno:2"));
        Assert.True(button.Joined("btn:1.l", "uno:GND.1"));
        Assert.Equal("0", button.Parts.Single(part => part.Id == "btn").Attributes["bounce"]);
    }

    /// <summary>
    /// The Uno's pins each example's program uses, by their header names (13, A0, ...), but D0 and D1, the serial port's,
    /// which Wokwi joins to its serial monitor itself.
    /// </summary>
    private static readonly Dictionary<string, string[]> UsedPins = new()
    {
        ["uno-blink"] = ["13"],
        ["uno-button"] = ["2", "13"],
        ["uno-lcd-clock"] = ["A4", "A5"],
        ["uno-serial"] = [],
        ["uno-servo"] = ["9", "A0"],
        ["uno-timer-blink"] = ["13"],
        ["uno-traffic-light"] = ["2", "3", "4", "7", "8", "9", "10", "11", "13", "A0", "A1", "A2", "A4", "A5"],
    };

    /// <summary>
    /// The pins <see cref="UsedPins"/> says the example uses, after checking that its program has each pin's number
    /// (A0 to A5 are 14 to 19), and that each constant it gives Pin's methods is one of them.
    /// </summary>
    private static HashSet<string> PinsUsed(string example)
    {
        var program = File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
        var used = UsedPins[example].ToHashSet();
        foreach (var pin in used)
        {
            var number = pin.StartsWith('A') ? 14 + (pin[1] - '0') : int.Parse(pin, CultureInfo.InvariantCulture);
            Assert.Matches($@"\b{number}\b", program);
        }

        Assert.Subset(used, PinCall().Matches(program).Select(match => match.Groups[1].Value).ToHashSet());
        return used;
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "uno-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t uno; returns the .hex, after
    /// checking what build printed: the file, and a few KB of the flash the bootloader leaves.
    /// </summary>
    private async Task<string> BuildAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "uno", "-o", Path.Combine(_scratch, "uno"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".hex", Path.GetFileName(lines[0]));
        Assert.Matches(@"^flash [1-9]\d?\.\d KB of 31\.5 KB \(\d+\.\d%\), RAM \d{2,3} bytes of 2 KB \(stack 512 bytes reserved\)$",
            lines[1]);
        return lines[0];
    }

    /// <summary>D13's changes in a run that went on for the whole time, as each example does (it loops forever).</summary>
    private static List<AvrPinChange> Led(AvrSimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith(" ms of simulated time have passed", run.Stopped);
        return [.. run.Pins.Where(p => p.Pin == "D13")];
    }

    [GeneratedRegex(@"\bPin\.(?:Output|Input|Write|Toggle|Read|Watch|WatchRising|WatchFalling|Unwatch)\((\d+)")]
    private static partial Regex PinCall();

    [GeneratedRegex(@"^(\d+|A[0-5])$")]
    private static partial Regex UnoSignal();
}
