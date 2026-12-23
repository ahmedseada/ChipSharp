using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the Arduino Nano (examples/nano-*): the Uno's nine (the fade and the boot count among them),
/// their C# the Uno's line for line (the Nano numbers D0 to D13 and A0 to A5 as the Uno does), and nano-analog, which
/// reads A6 and A7, the two analog inputs the Uno does not have. What each folder must have: a README with the build and flash commands for the target "nano"
/// (and "nano-old-bootloader"), the simulator's command, which the program's header gives too, and a wiring table; a
/// Wokwi circuit on wokwi-arduino-nano, wired directly, no wire across a part; the README's table, the circuit's wires
/// and the program's pins naming the same pins. The runs, each the README's own command on what the README's build
/// makes, are in NanoExampleTests.Runs.cs.
/// </summary>
public sealed partial class NanoExampleTests : IDisposable
{
    /// <summary>The Uno's examples the Nano has, by the name after "uno-" and "nano-".</summary>
    private static readonly string[] Ported =
        ["blink", "button", "lcd-clock", "pwm-fade", "serial", "servo", "storage", "timer-blink", "traffic-light"];

    /// <summary>
    /// The Nano's header pins each example's program uses (D13, A6, ...), but D0 and D1, the serial port's, which Wokwi
    /// joins to its serial monitor itself; the README's wiring table and the circuit name them all, but D13 where the
    /// program uses only the LED "L" on the board.
    /// </summary>
    private static readonly Dictionary<string, string[]> UsedPins = new()
    {
        ["nano-analog"] = ["A6", "A7"],
        ["nano-blink"] = ["D13"],
        ["nano-button"] = ["D2", "D13"],
        ["nano-lcd-clock"] = ["A4", "A5"],
        ["nano-pwm-fade"] = ["D9"],
        ["nano-serial"] = [],
        ["nano-servo"] = ["D9", "A0"],
        ["nano-storage"] = [],
        ["nano-timer-blink"] = ["D13"],
        ["nano-traffic-light"] = ["D2", "D3", "D4", "D7", "D8", "D9", "D10", "D11", "D13", "A0", "A1", "A2", "A4", "A5"],
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_the_Unos_nine_examples_and_nano_analog_each_with_a_README_and_a_Wokwi_circuit()
    {
        Assert.Equal([.. Ported.Select(name => "nano-" + name).Append("nano-analog").Order(StringComparer.Ordinal)], Examples());
        Assert.Equal(UsedPins.Keys.Order(StringComparer.Ordinal), Examples());
        foreach (var example in Examples())
        {
            foreach (var file in new[] { "Program.cs", "README.md", "diagram.json" })
            {
                Assert.True(File.Exists(Path.Combine(Repository.Examples, example, file)), $"{example}: {file}");
            }
        }
    }

    /// <summary>
    /// Each of the Uno's examples is the Uno's C# on the Nano: after the header comment the two programs are the same
    /// line for line, their comments left out, but for the board's name in the serial example's first line; and the two
    /// projects reference the same libraries.
    /// </summary>
    [Fact]
    public void The_Unos_examples_are_the_same_CSharp_line_for_line_but_for_the_boards_name()
    {
        foreach (var name in Ported)
        {
            var (uno, nano) = (Code("uno-" + name), Code("nano-" + name));
            Assert.Equal(uno.Length, nano.Length);
            var differ = uno.Zip(nano).Where(pair => pair.First != pair.Second).ToList();
            Assert.All(differ, pair => Assert.Equal(pair.First, pair.Second.Replace("Arduino Nano", "Arduino Uno", StringComparison.Ordinal)));
            Assert.Equal(name == "serial" ? 1 : 0, differ.Count);
            Assert.Equal(References("uno-" + name), References("nano-" + name));
        }
    }

    /// <summary>
    /// Each README builds and flashes the program for the Nano, says what to do when the upload fails at 115200 baud (the
    /// old bootloader), runs it in the simulator with the command the program's header gives too, and says its Wokwi
    /// circuit has not been tried; the program needs ChipSharp.Hardware (and ChipSharp.Components) alone.
    /// </summary>
    [Fact]
    public void Each_README_builds_flashes_and_simulates_the_program_for_the_Nano()
    {
        foreach (var example in Examples())
        {
            var readme = Readme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t nano" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t nano" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t nano-old-bootloader" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains("`wokwi-arduino-nano`", readme, StringComparison.Ordinal);
            Assert.Contains("not been tried in Wokwi", readme, StringComparison.Ordinal);
            Assert.Contains($"`{project}.hex`", readme, StringComparison.Ordinal);
            Assert.Contains(SimulatorCommand(example), Program(example), StringComparison.Ordinal);
            _ = SimulatorOptions(example);
            Assert.DoesNotMatch(@"Registers\.\w+\(", Program(example));
            Assert.Subset(new HashSet<string> { "ChipSharp.Hardware", "ChipSharp.Components" }, References(example));
        }
    }

    /// <summary>
    /// Each circuit is on the Nano's Wokwi part, at the top left, with parts this test knows, none turned, no resistors
    /// (Wokwi needs none); it wires the pins the program uses and the README's wiring table names, and only those (the
    /// LED "L", D13, is on the board); each wire leaves and reaches its pins as they point, and crosses no part.
    /// </summary>
    [Fact]
    public void Each_circuit_wires_the_pins_its_README_and_its_program_name_directly_and_no_wire_crosses_a_part()
    {
        foreach (var example in Examples())
        {
            var diagram = Circuit(example);
            var nano = diagram.Parts[0];
            Assert.Equal(("wokwi-arduino-nano", "nano", 0.0, 0.0), (nano.Type, nano.Id, nano.Left, nano.Top));
            Assert.Single(diagram.Parts, part => part.Type == "wokwi-arduino-nano");
            Assert.All(diagram.Parts, part => Assert.True(WokwiCircuit.Geometry.ContainsKey(part.Type), $"{example}: {part.Type}"));
            Assert.All(diagram.Parts, part => Assert.Equal(0, part.Rotate));

            var used = ProgramPins(example);
            var wired = WiredPins(diagram);
            Assert.Equal(ReadmePins(example).Order(StringComparer.Ordinal), wired.Order(StringComparer.Ordinal));
            Assert.Equal(used.Union(["D13"]).Order(StringComparer.Ordinal), wired.Union(["D13"]).Order(StringComparer.Ordinal));

            foreach (var wire in diagram.Wires)
            {
                diagram.CheckWire(example, wire);
            }
        }
    }

    [Fact]
    public void The_circuits_wire_their_parts_as_the_programs_use_them()
    {
        // the blinks: an LED from D13 to GND, the same circuit for both
        var blink = Circuit("nano-blink");
        Assert.True(blink.Joined("led:A", "nano:13") && blink.Grounded("led:C"));
        Assert.Equal(File.ReadAllText(Path.Combine(Repository.Examples, "nano-blink", "diagram.json")),
            File.ReadAllText(Path.Combine(Repository.Examples, "nano-timer-blink", "diagram.json")));

        // the button: one side (contact 1) on D2, the other (contact 2) on GND; pressing joins them; no bounce
        var button = Circuit("nano-button");
        Assert.True(button.Joined("btn:1.l", "nano:2") && button.Grounded("btn:2.l") && !button.Grounded("btn:1.l"));
        Assert.Equal("0", button.Parts.Single(part => part.Id == "btn").Attributes["bounce"]);

        // the serial example and the boot count: the Nano alone (Wokwi's serial monitor is its USART0)
        Assert.Equal(["nano"], Circuit("nano-serial").Parts.Select(part => part.Id));
        Assert.Equal(["nano"], Circuit("nano-storage").Parts.Select(part => part.Id));

        // the fade: an LED from D9, Timer1's PWM output, to GND
        var fade = Circuit("nano-pwm-fade");
        Assert.True(fade.Joined("led:A", "nano:9") && fade.Grounded("led:C"));

        // the servo on D9 and 5 V, the knob between 5 V and GND with its wiper on A0
        var servo = Circuit("nano-servo");
        Assert.True(servo.Joined("servo:PWM", "nano:9") && servo.Connected("servo:V+", "nano:5V") && servo.Grounded("servo:GND"));
        Assert.True(servo.Joined("knob:SIG", "nano:A0") && servo.Connected("knob:VCC", "nano:5V") && servo.Grounded("knob:GND"));

        // the clock: the LCD and the DS1307 on the I2C bus and 5 V
        var clock = Circuit("nano-lcd-clock");
        AssertLcd(clock);
        Assert.True(clock.Joined("rtc:SDA", "nano:A4") && clock.Joined("rtc:SCL", "nano:A5"));
        Assert.True(clock.Connected("rtc:5V", "nano:5V") && clock.Grounded("rtc:GND"));

        // the two knobs: their wipers on A6 and A7, their ends on 5 V and GND
        var analog = Circuit("nano-analog");
        foreach (var (knob, pin) in new[] { ("knob6", "A6"), ("knob7", "A7") })
        {
            Assert.True(analog.Joined($"{knob}:SIG", $"nano:{pin}"), knob);
            Assert.True(analog.Connected($"{knob}:VCC", "nano:5V") && analog.Grounded($"{knob}:GND"), knob);
        }

        // the traffic light: the turn display's segments A to G on D3, D4, D7, D8, D9, D11 and D10 (the program's
        // SevenSegment), common cathode, its common pin on GND; the signal red on A0, yellow on A1, green on A2, each
        // LED's cathode on GND; the button between D2 and GND; the LCD
        var traffic = Circuit("nano-traffic-light");
        string? Attribute(string id, string name) => traffic.Parts.Single(part => part.Id == id).Attributes.GetValueOrDefault(name);
        Assert.Equal("cathode", Attribute("turn", "common"));
        string[] segments = ["A", "B", "C", "D", "E", "F", "G"];
        string[] segmentPins = ["3", "4", "7", "8", "9", "11", "10"];
        for (var i = 0; i < segments.Length; i++)
        {
            Assert.True(traffic.Joined($"turn:{segments[i]}", $"nano:{segmentPins[i]}"), $"segment {segments[i]}");
        }

        Assert.True(traffic.Grounded("turn:COM.1") || traffic.Grounded("turn:COM.2"));
        foreach (var (light, pin) in new[] { ("red", "A0"), ("yellow", "A1"), ("green", "A2") })
        {
            Assert.True(traffic.Joined($"{light}:A", $"nano:{pin}"), light);
            Assert.Contains(light, Attribute(light, "color"));
            Assert.True(traffic.Grounded($"{light}:C"), light);
        }

        Assert.True(traffic.Connected("btn:1.l", "nano:2") && traffic.Grounded("btn:2.l") && !traffic.Grounded("btn:1.l"));
        Assert.Equal("0", Attribute("btn", "bounce"));
        AssertLcd(traffic);
    }

    /// <summary>A 16x2 LCD in I2C mode: SDA on A4, SCL on A5, VCC on 5V, GND on GND.</summary>
    private static void AssertLcd(WokwiCircuit diagram)
    {
        Assert.Equal("i2c", diagram.Parts.Single(part => part.Id == "lcd").Attributes["pins"]);
        Assert.True(diagram.Joined("lcd:SDA", "nano:A4") && diagram.Joined("lcd:SCL", "nano:A5"));
        Assert.True(diagram.Connected("lcd:VCC", "nano:5V") && diagram.Grounded("lcd:GND"));
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "nano-*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));

    private static WokwiCircuit Circuit(string example) => WokwiCircuit.Read(Path.Combine(Repository.Examples, example, "diagram.json"));

    /// <summary>The projects a project references, by name.</summary>
    private static HashSet<string> References(string example) =>
    [
        .. ProjectReference().Matches(File.ReadAllText(ExampleProjects.Project(example))).Select(match => match.Groups["name"].Value),
    ];

    /// <summary>
    /// The program after its header comment (from its first using on, every line before it a comment or empty), a
    /// line for each of its lines, the comments and the spaces at the ends left out.
    /// </summary>
    private static string[] Code(string example)
    {
        var program = Program(example).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = program.IndexOf("\nusing ", StringComparison.Ordinal) + 1;
        Assert.True(start > 0, $"{example}: no using");
        Assert.All(program[..start].Split('\n'), line => Assert.True(line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal), $"{example}: {line}"));
        return [.. program[start..].Split('\n').Select(line => Comment().Replace(line, ""))];
    }

    /// <summary>
    /// The README's simulator command, as written: the line of a code block that runs tools\avr-sim\run.mjs, from the
    /// example's folder, on the .hex the README's build writes.
    /// </summary>
    private static string SimulatorCommand(string example)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        return Readme(example).Split('\n').Select(line => line.Trim())
            .Single(line => line.StartsWith($@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\{project}.hex ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The README's simulator command's options after the .hex, as a shell passes them (split at the spaces outside
    /// double quotes, the quotes taken away), and the simulated time its --ms gives, taken out of them.
    /// </summary>
    private static (int Milliseconds, string[] Options) SimulatorOptions(string example)
    {
        var words = Words(SimulatorCommand(example))[3..];
        var ms = Array.IndexOf(words, "--ms");
        Assert.True(ms >= 0, $"{example}: the simulator's command has no --ms");
        return (int.Parse(words[ms + 1], CultureInfo.InvariantCulture), [.. words[..ms], .. words[(ms + 2)..]]);
    }

    /// <summary>The pins the README's wiring table names: the header names in back quotes in its rows' first cells (D13, A6).</summary>
    private static HashSet<string> ReadmePins(string example)
    {
        var readme = Readme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = readme.IndexOf("\n## Wiring", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{example}: the README has no Wiring section");
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = end < 0 ? readme[start..] : readme[start..end];
        return
        [
            .. section.Split('\n').Where(line => line.StartsWith('|') && !line.StartsWith("|---", StringComparison.Ordinal))
                .Select(line => line.Split('|')[1]).SelectMany(cell => HeaderPin().Matches(cell)).Select(match => match.Groups[1].Value),
        ];
    }

    /// <summary>The Nano's signal pins the circuit wires something to, by their header names ("nano:13" is D13).</summary>
    private static HashSet<string> WiredPins(WokwiCircuit diagram) =>
    [
        .. diagram.Wires.SelectMany(wire => new[] { wire.From, wire.To })
            .Where(end => end.StartsWith("nano:", StringComparison.Ordinal) && NanoSignal().IsMatch(end[5..]))
            .Select(end => char.IsAsciiDigit(end[5]) ? "D" + end[5..] : end[5..]),
    ];

    /// <summary>
    /// The pins <see cref="UsedPins"/> says the example uses, after checking that its program has each pin's number (A0
    /// to A7 are 14 to 21), and that each constant it gives Pin's methods is one of them.
    /// </summary>
    private static HashSet<string> ProgramPins(string example)
    {
        var program = Program(example);
        var used = UsedPins[example].ToHashSet();
        foreach (var pin in used)
        {
            Assert.Matches($@"\b{Number(pin)}\b", program);
        }

        Assert.Subset(used, PinCall().Matches(program).Select(match => Name(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))).ToHashSet());
        return used;
    }

    /// <summary>A header name's pin number: D13 is 13, A0 to A7 are 14 to 21.</summary>
    private static int Number(string pin) =>
        pin[0] == 'A' ? 14 + (pin[1] - '0') : int.Parse(pin[1..], CultureInfo.InvariantCulture);

    /// <summary>A pin number's header name: 13 is D13, 14 to 21 are A0 to A7.</summary>
    private static string Name(int pin) => pin < 14 ? $"D{pin}" : $"A{pin - 14}";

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

    [GeneratedRegex(@"\bPin\.(?:Output|Input|Write|Toggle|Read|Watch|WatchRising|WatchFalling|Unwatch)\((\d+)")]
    private static partial Regex PinCall();

    [GeneratedRegex(@"^(\d+|A[0-7])$")]
    private static partial Regex NanoSignal();

    [GeneratedRegex(@"`(D\d+|A[0-7])`")]
    private static partial Regex HeaderPin();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();

    // a comment to the end of the line, and the spaces before it and at the end
    [GeneratedRegex(@"\s*//.*$|\s+$")]
    private static partial Regex Comment();
}
