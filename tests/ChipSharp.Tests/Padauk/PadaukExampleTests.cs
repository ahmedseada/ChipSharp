using System.Collections.Concurrent;
using ChipSharp.Abstractions;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk example projects (examples/padauk-*): one folder each, the same C# for every Padauk board
/// (<see cref="PadaukBoards"/>: pfs154-bare and the boards of the chips that came after it, each at 2 MHz and at 8 MHz,
/// pfs154-bare-8mhz, ...). Each is built for each board the way its README says (dotnet build of the project, then
/// <c>chipsharp build -t &lt;board&gt;</c> of its .dll), and its README's table, a row per chip with the chip's board at
/// the example's clock, must say what the build says: the words and the RAM it takes, or that it does not fit and by how
/// much, the build refusing it; the chip's board at the other clock takes the same (a clock changes constants, not
/// code), unless the table has a row for it too (padauk-hello's console, whose wait at 2 MHz is 2 words longer). Where
/// it fits, it runs in chipsim on the board's chip with what its circuit gives it (a button that the pin's pull-up holds
/// high, pressed; the console's PA7 read as the programmer reads it): each pin's timeline and the console's lines, at
/// either clock. They use the portable API alone (Pin, Timing, [Interrupt], Pwm, Console): no Registers, nothing of one
/// chip's own.
/// </summary>
public sealed partial class PadaukExampleTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 4;          // PA4
    private const int Button = 0;       // PA0
    private const int Pa3 = 3;          // the fade's PWM output, TM2's

    /// <summary>The examples, sorted.</summary>
    private static readonly string[] Names =
        ["padauk-blink", "padauk-button", "padauk-hello", "padauk-pwm-fade", "padauk-timer-blink", "padauk-traffic-light"];

    /// <summary>The segments each digit lights, bit 0 = A.</summary>
    private static readonly byte[] Digits = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    /// <summary>The Padauk chips' pin names by number (port * 8 + bit), as their target files give them.</summary>
    private static readonly string[] PinNames =
        ["PA0", "", "", "PA3", "PA4", "PA5", "PA6", "PA7", "PB0", "PB1", "PB2", "PB3", "PB4", "PB5", "PB6", "PB7"];

    /// <summary>Where the examples' .dll files are built, once each for every case: deleted when the test run ends.</summary>
    private static readonly string Built = BuildFolder();

    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Dlls = new(StringComparer.Ordinal);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Every example on every Padauk board.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var example in Names)
            {
                foreach (var board in PadaukBoards.Names)
                {
                    data.Add(example, board);
                }
            }

            return data;
        }
    }

    [Fact]
    public void There_are_six_Padauk_examples_for_every_Padauk_chip_each_with_a_README_and_the_portable_API_alone()
    {
        Assert.Equal(Names, Examples());

        // one folder an example, for every chip: no copy of one for a chip of its own
        var chips = PadaukBoards.Names.Select(PadaukBoards.Chip).Distinct().ToList();
        Assert.DoesNotContain(Directory.GetDirectories(Repository.Examples).Select(folder => Path.GetFileName(folder)),
            folder => chips.Any(chip => folder.StartsWith(chip + "-", StringComparison.Ordinal)));

        foreach (var example in Names)
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));

            // its table: a row per Padauk chip with the chip's board at the example's clock (every row's the same), or a
            // row per Padauk board, linked to the chip's page; its commands for the PFS154's board of its first row
            var rows = SizeTable(example);
            Assert.Equal(chips.Order(StringComparer.Ordinal),
                rows.Select(row => PadaukBoards.Chip(row.Board)).Distinct().Order(StringComparer.Ordinal));
            if (rows.Count == PadaukBoards.Names.Count)
            {
                Assert.Equal(PadaukBoards.Names, rows.Select(row => row.Board).Order(StringComparer.Ordinal));
            }
            else
            {
                Assert.Equal(chips.Count, rows.Count);
                Assert.Single(rows.Select(row => Clock(row.Board)).Distinct());
            }

            var pfs154 = rows.First(row => row.Page == "pfs154").Board;
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t {pfs154}", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t {pfs154}", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsim pfs154 chipsharp-output\{pfs154}\{project}.hex", readme, StringComparison.Ordinal);
            Assert.Contains("none has been tried on a real chip yet", Regex.Replace(readme, @"\s+", " "),
                StringComparison.Ordinal);
            if (example == "padauk-hello")
            {
                // the console in the programmer's socket: ChipSharp's own run mode, chipsharp start, not easypdkprog's
                Assert.Contains($"chipsharp start -t {pfs154} --port COM6", readme, StringComparison.Ordinal);
                Assert.DoesNotContain("easypdkprog -p COM6 -n PFS154 start", readme, StringComparison.Ordinal);
            }
            foreach (var row in rows)
            {
                var chip = PadaukBoards.Chip(row.Board);
                Assert.Equal((chip.ToUpperInvariant(), chip), (row.Chip, row.Page));
                Assert.True(File.Exists(Path.Combine(Repository.Root, "docs", "targets", chip + ".md")), $"{example}: {chip}.md");
                Assert.True(row.Fits || row.Status == "**does not fit**", $"{example}: {row}");
            }

            // nothing of one chip's own: no calls of Registers, only ChipSharp.Hardware
            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Equal(["ChipSharp.Hardware"], ProjectReferences(ExampleProjects.Project(example)));
        }
    }

    /// <summary>
    /// The example built for the board as its README says: where its table says it fits, the build prints the words and
    /// the RAM the row gives, and it runs in chipsim on the board's chip as it should (each example's own checks, below);
    /// where it says it does not fit, the build refuses it, by as much as the row says. A board the table has no row of
    /// (the chip's board at the other clock) is held to the chip's row.
    /// </summary>
    [SdccTheory]
    [RunsLong]
    [MemberData(nameof(Cases))]
    public async Task Each_example_builds_for_each_Padauk_board_as_its_README_says_and_runs_there_in_chipsim(string example,
        string board)
    {
        var rows = SizeTable(example);
        var row = rows.SingleOrDefault(row => row.Board == board)
            ?? Assert.Single(rows, row => PadaukBoards.Chip(row.Board) == PadaukBoards.Chip(board));
        var project = ExampleProjects.Project(example);
        var dll = await Dlls.GetOrAdd(example, name => new(() =>
            ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(name), Path.Combine(Built, name)))).Value;

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o",
            Path.Combine(_scratch, board));

        if (!row.Fits)
        {
            // refused, with SdccMemoryOverflow's numbers: the words, the RAM, or both, the row's
            Assert.True(exitCode != 0, $"{example} on {board}: the README says it does not fit, but it built:\n{printed}");
            Assert.Contains($"does not fit in target '{board}'", error, StringComparison.Ordinal);
            var words = WordsOverflow().Match(error);
            var ram = RamOverflow().Match(error);
            Assert.True(words.Success || ram.Success, error);
            Assert.Equal(words.Success
                ? $"{words.Groups["need"].Value} of {words.Groups["total"].Value} words, {words.Groups["over"].Value} too many"
                : "fits", row.Words);
            Assert.Equal(ram.Success
                ? $"{ram.Groups["variables"].Value} + {ram.Groups["stack"].Value} = {ram.Groups["need"].Value} of " +
                  $"{ram.Groups["total"].Value} bytes, {ram.Groups["over"].Value} too many"
                : "fits", row.Ram);
            output.WriteLine($"{example} on {board}: does not fit ({row.Words}; RAM {row.Ram})");
            return;
        }

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".hex", Path.GetFileName(lines[0]));
        var size = MemoryReport().Match(lines[1]);
        Assert.True(size.Success, lines[1]);
        // the stack: on the SDCC route (the OTP chips' default) what the board's file keeps (link.stack): 48 bytes on the
        // PDK14 and PDK15 chips, 36 of the PMS150C's 64; with the own back end (the flash chips') the build's bound, which
        // the RAM the variables leave must hold
        var target = PadaukBoards.Targets.Load(board);
        if (PadaukBackends.IsOwn(PadaukBackends.Apply(target, null)))
        {
            Assert.InRange(Number(size.Groups["stack"].Value), 2, Number(size.Groups["ramSize"].Value) - Number(size.Groups["ram"].Value));
        }
        else
        {
            Assert.Equal(target.Setting("link.stack"), size.Groups["stack"].Value);
        }
        var built = new BuiltExample(example, board, lines[0], lines[1], Number(size.Groups["words"].Value),
            Number(size.Groups["ram"].Value), Number(size.Groups["ramSize"].Value), Clock(board));
        output.WriteLine(built.ToString());
        Assert.Equal($"{size.Groups["words"].Value} of {size.Groups["wordsSize"].Value} words", row.Words);
        Assert.Equal($"{built.Ram} of {built.RamSize} bytes", row.Ram);

        await (example switch
        {
            "padauk-blink" => The_blink_toggles_PA4_every_half_second(built),
            "padauk-timer-blink" => The_timer_blink_toggles_PA4_from_the_timer_event_every_half_second(built),
            "padauk-button" => The_button_on_PA0_toggles_PA4_on_each_press_with_the_pins_own_pull_up(built),
            "padauk-traffic-light" => The_traffic_lights_signal_display_heartbeat_and_button_work_as_on_the_Uno(built),
            "padauk-pwm-fade" => The_fade_makes_PA3s_pulse_grow_to_the_whole_period_and_shrink_back(built),
            "padauk-hello" => The_hello_writes_Hello_World_on_PA7_every_half_second_after_the_U(built),
            _ => throw new InvalidOperationException($"No run for {example}."),
        });
    }

    private async Task The_blink_toggles_PA4_every_half_second(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(1600));

        var led = run.Levels(Led);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.1); // Pin.Output, then the first toggle at once
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.2);
        }
    }

    private async Task The_timer_blink_toggles_PA4_from_the_timer_event_every_half_second(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(1600));

        var led = run.Levels(Led);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high"]), $"{example}\n{run}");
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[0].Milliseconds, 500 * i, 500 * i + 0.3);
        }
    }

    /// <summary>
    /// The button on PA0, to GND, with the pin's own pull-up (Pull.Up) that holds it high (the simulator reads it high
    /// from the start, undriven): pressed at 200, 500 and 800 ms, let go 100 ms or 50 ms later.
    /// </summary>
    private async Task The_button_on_PA0_toggles_PA4_on_each_press_with_the_pins_own_pull_up(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(1000)
        {
            Inputs =
            [
                new(Button, false, 200), new(Button, true, 300), new(Button, false, 500),
                new(Button, true, 600), new(Button, false, 800), new(Button, true, 850),
            ],
        });

        // the program turns PA0's own pull-up on: Pin.Input(Button, Pull.Up)
        Assert.Contains(run.Pins, p => p.Pin == Button && p.State == "input pull-up");
        var led = run.Levels(Led);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high"]), $"{example}\n{run}");
        double[] presses = [200, 500, 800];
        for (var i = 0; i < presses.Length; i++)
        {
            Assert.InRange(led[i + 1].Milliseconds, presses[i], presses[i] + 0.15); // the pin event, at once
        }
    }

    /// <summary>
    /// The traffic light, its button pressed at 2.5 s, during the first green, for 16 s: which light is on and what the
    /// turn display shows at the times the Uno's test looks, the green the press ends, the heartbeat; and room in RAM
    /// for its stack.
    /// </summary>
    private async Task The_traffic_lights_signal_display_heartbeat_and_button_work_as_on_the_Uno(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(16000)
        {
            Inputs = [new(Button, false, 2500), new(Button, true, 2700)],
        });
        var pins = run.Pins;

        // which light is on (red PA3, yellow PA6, green PA7) and what the turn display (PB1-PB7) shows: the Uno's turn,
        // its seconds counted with 10 ms delays, a few ms later each second
        (double At, string Light, int Turn)[] expected =
        [
            (500, "PA7", 8), (2400, "PA7", 6), (2600, "PA6", 4), (4000, "PA3", 3), (6000, "PA3", 1),
            (7000, "PA7", 8), (11000, "PA6", 4), (13000, "PA3", 2), (15000, "PA7", 8),
        ];
        foreach (var (at, light, turn) in expected)
        {
            var on = string.Join(' ', new[] { 3, 6, 7 }.Where(pin => IsHigh(pins, pin, at)).Select(pin => PinNames[pin]));
            Assert.Equal((at, light, turn), (at, on, Shown(pins, at)));
        }

        // the press ends the green within one 10 ms wait; each light's changes as the steps say, a second a few ms long
        var greenOff = pins.First(p => p.Pin == 7 && p.State == "low" && p.Milliseconds > 1000).Milliseconds;
        Assert.InRange(greenOff, 2500, 2511);
        double Green(string state, double after) =>
            pins.First(p => p.Pin == 7 && p.State == state && p.Milliseconds > after).Milliseconds;
        Assert.InRange(Green("high", 3000), 6500, 6560);
        Assert.InRange(Green("low", 7000), 10500, 10600);

        // the button's pin with its pull-up on (no resistor); PA4 changes every 500 ms from the timer
        Assert.Contains(pins, p => p.Pin == Button && p.State == "input pull-up");
        var heartbeat = run.Levels(Led).Skip(1).ToList();
        Assert.InRange(heartbeat.Count, 30, 32);
        for (var i = 1; i < heartbeat.Count; i++)
        {
            Assert.InRange(heartbeat[i].Milliseconds - heartbeat[i - 1].Milliseconds, 499.9, 500.1);
        }

        // the stack grows up from the variables' end to the end of RAM: at its deepest (the timer event while
        // TurnDisplay writes a pin) it takes about 48 bytes, which chipsim sees only when the two meet
        Assert.True(example.RamSize - example.Ram >= 48, $"{example}: too little RAM left for the stack");
    }

    /// <summary>
    /// The fade: PA3 a PWM output at 1008 Hz (the nearest TM2 makes to 1000), its pulse 20 us longer every 20 ms up to
    /// the whole period, then shorter down to none (steady low), and again. At 2 MHz TM2 counts the system clock / 31 in
    /// 64 steps (6-bit PWM, 15.5 us a count), whose last is the whole period (steady high); at 8 MHz the system clock / 4 /
    /// 31 in 256 steps (3.875 us a count), whose last is 255 of them: the pulse 988 us long at the top, never steady.
    /// </summary>
    private async Task The_fade_makes_PA3s_pulse_grow_to_the_whole_period_and_shrink_back(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(2100));

        var periods = run.Pwm.Where(period => period.Pin == Pa3).ToList();
        Assert.All(periods.Where(period => period.Hertz > 0), period => Assert.InRange(period.Hertz, 1007, 1009));
        var count = example.ClockHz == 8_000_000 ? 3.875 : 15.5;
        // the top at about 1 s (steady high at 2 MHz, the longest pulse at 8 MHz), the steady low at about 2 s
        var top = example.ClockHz == 8_000_000
            ? periods.FindIndex(period => period.HighMicroseconds > 985)
            : periods.FindIndex(period => period.Hertz == 0 && period.Milliseconds > 900);
        var bottom = periods.FindIndex(period => period.Hertz == 0 && period.Milliseconds > 1900);
        Assert.True(top > 40 && bottom > top + 40, $"{example}\n{run}");
        Assert.InRange(periods[top].Milliseconds, 1000, 1040);
        Assert.InRange(periods[bottom].Milliseconds, 2000, 2080);
        if (example.ClockHz == 8_000_000)
        {
            Assert.DoesNotContain("PA3 PWM steady high", run.Output, StringComparison.Ordinal);
            Assert.InRange(periods[top].HighMicroseconds, 255 * count - 0.5, 255 * count + 0.5);
        }
        else
        {
            Assert.Contains("PA3 PWM steady high", run.Output, StringComparison.Ordinal);
        }

        var up = periods.Take(top).Where(period => period.Hertz > 0).Select(period => period.HighMicroseconds).ToList();
        var down = periods.Take(bottom).Skip(top + 1).Select(period => period.HighMicroseconds).ToList();
        Assert.Equal(up.Order(), up);
        Assert.Equal(down.OrderDescending(), down);
        // the first pulse, 20 us, the nearest number of counts; the last before the top, 980 us
        Assert.InRange(up[0], Math.Round(20 / count) * count - 0.5, Math.Round(20 / count) * count + 0.5);
        Assert.InRange(up[^1], Math.Round(980 / count) * count - 3, Math.Round(980 / count) * count + 0.5);
        Assert.InRange(down[^1], Math.Round(20 / count) * count - 0.5, Math.Round(20 / count) * count + 0.5);
    }

    /// <summary>
    /// The hello-world: the console on PA7 read as the programmer's run mode reads it, its speed from the first 'U' (115942
    /// baud at 8 MHz, 57143 at 2 MHz), then "Hello World!" every 500 ms, the first after the first pause.
    /// </summary>
    private async Task The_hello_writes_Hello_World_on_PA7_every_half_second_after_the_U(BuiltExample example)
    {
        var run = await RunAsync(example, new ChipStimulus(1600));

        Assert.Equal("Hello World!\r\nHello World!\r\nHello World!\r\n", Encoding.ASCII.GetString(run.SerialOf(0)));
        Assert.Contains(example.ClockHz == 8_000_000 ? "CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us, 0.6% fast of 115200)"
            : "CONSOLE 57143 baud, 8N1 on PA7 (bit 17.500 us, 0.8% slow of 57600)", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        var lines = ConsoleLine().Matches(run.Output)
            .Select(match => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        // each line a pause after the one before has gone: 14 bytes, 1.3 ms at 115200 baud, 2.5 ms at 57600; the first
        // after the 'U' and the line idle around it too (4.2 ms in all at 57600)
        Assert.Equal(3, lines.Count);
        Assert.All(lines.Select((at, i) => (at, i)), line =>
            Assert.InRange(line.at, 500 * (line.i + 1), 500 * (line.i + 1) + 5 * (line.i + 1)));
    }

    /// <summary>What a build of an example printed: the .hex, and what it takes of the chip; and the board's clock.</summary>
    private sealed record BuiltExample(string Name, string Board, string Hex, string Size, int Words, int Ram, int RamSize,
        int ClockHz)
    {
        public override string ToString() => $"{Name} on {Board}: {Size}";
    }

    /// <summary>The system clock of <paramref name="board"/>, its target's "clockHz": 2 MHz, or 8 MHz on the -8mhz boards.</summary>
    private static int Clock(string board) =>
        int.Parse(PadaukBoards.Targets.Load(board).Setting("clockHz")!, CultureInfo.InvariantCulture);

    /// <summary>A row of an example's README table: a chip, its board, and what the example takes of it.</summary>
    private sealed record SizeRow(string Chip, string Page, string Board, string Words, string Ram, string Status)
    {
        public bool Fits => Status == "runs in chipsim";
    }

    /// <summary>
    /// Runs the example in chipsim, on the board's chip; it must still be running when the time is up (each loops
    /// forever), never stopped by a failure or a stack grown past the end of RAM.
    /// </summary>
    private static async Task<ChipRun> RunAsync(BuiltExample example, ChipStimulus stimulus)
    {
        var run = await new Chipsim(example.Board, example.Name == "padauk-hello").RunAsync(example.Hex, stimulus);
        Assert.True(run.Stop == ChipStop.TimeUp, $"{example}\n{run}");
        return run;
    }

    /// <summary>
    /// chipsim's run of a Padauk board's chip, as the conformance suite runs its SDCC chips (pins by the target's names,
    /// PWM periods from chipsim's lines): only <see cref="RunAsync"/>, the examples name their own pins. PA7, the
    /// console's pin, is read as the console (port 0) for the example that writes to it, and is a pin like the others for
    /// the rest (the traffic light's green).
    /// </summary>
    private sealed class Chipsim(string board, bool console) : SdccChipSimulator(board, PadaukBoards.Chip(board), console)
    {
        public override ChipPins Pins => throw new NotSupportedException("The examples name their own pins.");

        public override ChipTolerances Tolerances => throw new NotSupportedException("The examples' tests give their own.");
    }

    /// <summary>The table of examples/<paramref name="example"/>/README.md: its rows, one per chip.</summary>
    private static List<SizeRow> SizeTable(string example) =>
    [
        .. File.ReadAllLines(Path.Combine(Repository.Examples, example, "README.md"))
            .Select(line => SizeLine().Match(line))
            .Where(match => match.Success)
            .Select(match => new SizeRow(match.Groups["chip"].Value, match.Groups["page"].Value, match.Groups["board"].Value,
                match.Groups["words"].Value.Trim(), match.Groups["ram"].Value.Trim(), match.Groups["status"].Value.Trim())),
    ];

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static bool IsHigh(IReadOnlyList<ChipPinChange> pins, int pin, double at) =>
        pins.LastOrDefault(p => p.Pin == pin && p.Milliseconds <= at && p.State is "low" or "high")?.State == "high";

    /// <summary>The digit the turn display shows at <paramref name="at"/> (A to G on PB1 to PB7), or -1.</summary>
    private static int Shown(IReadOnlyList<ChipPinChange> pins, double at)
    {
        var segments = Enumerable.Range(0, 7).Select(i => IsHigh(pins, 9 + i, at) ? 1 << i : 0).Sum();
        return Array.IndexOf(Digits, (byte)segments);
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "padauk-*").Select(folder => Path.GetFileName(folder))
            .Order(StringComparer.Ordinal),
    ];

    private static string[] ProjectReferences(string project) =>
    [
        .. ProjectReference().Matches(File.ReadAllText(project)).Select(match => match.Groups["name"].Value),
    ];

    /// <summary>A folder of its own for the run's dotnet builds of the examples, deleted when the run ends.</summary>
    private static string BuildFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "padauk-examples-" + Guid.NewGuid().ToString("N"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Scratch.Delete(folder);
        return folder;
    }

    [GeneratedRegex(@"^program (?<words>\d+) words of (?<wordsSize>\d+) words \(\d+\.\d%\), RAM (?<ram>\d+) bytes of (?<ramSize>\d+) bytes \(stack (?<stack>\d+) bytes reserved\)$")]
    private static partial Regex MemoryReport();

    [GeneratedRegex(@"need (?<need>\d+) words of program memory, (?<over>\d+) words more than the target's (?<total>\d+) words")]
    private static partial Regex WordsOverflow();

    [GeneratedRegex(@"its variables \((?<variables>\d+) bytes\) and the stack \((?<stack>\d+) bytes, link\.stack\) need (?<need>\d+) bytes of RAM, (?<over>\d+) bytes more than the target's (?<total>\d+) bytes")]
    private static partial Regex RamOverflow();

    /// <summary>A row of an example's table: | [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | words | RAM | packages | status |</summary>
    [GeneratedRegex(@"^\|\s*\[(?<chip>[A-Z0-9]+)\]\(\.\./\.\./docs/targets/(?<page>[a-z0-9]+)\.md\)\s*\|\s*`(?<board>[a-z0-9]+-bare(?:-8mhz)?)`\s*\|(?<words>[^|]*)\|(?<ram>[^|]*)\|[^|]*\|(?<status>[^|]*)\|\s*$")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();

    /// <summary>A line the console wrote, as chipsim prints it: "[  500.123 ms] CONSOLE: Hello World!".</summary>
    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] CONSOLE: Hello World!$", RegexOptions.Multiline)]
    private static partial Regex ConsoleLine();
}
