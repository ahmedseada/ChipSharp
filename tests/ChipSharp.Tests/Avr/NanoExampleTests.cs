using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the Arduino Nano (examples/nano-*), read as files on the PC: the Uno's seven, their C# the
/// Uno's line for line (the Nano numbers D0 to D13 and A0 to A5 as the Uno does), and nano-analog, which reads A6 and
/// A7, the two analog inputs the Uno does not have. What each folder must have: a README with the build and flash
/// commands for the target "nano" and "nano-old-bootloader" and a wiring table that names the pins the program uses; a
/// program of ChipSharp.Hardware (and ChipSharp.Components) alone.
/// </summary>
public sealed partial class NanoExampleTests
{
    /// <summary>The Uno's examples the Nano has, by the name after "uno-" and "nano-".</summary>
    private static readonly string[] Ported = ["blink", "button", "lcd-clock", "serial", "servo", "timer-blink", "traffic-light"];

    /// <summary>
    /// The Nano's header pins each example's program uses (D13, A6, ...), but D0 and D1, the console's, which the USB
    /// serial chip takes; the README's wiring table names them all, but D13 where the program uses only the LED "L" on
    /// the board.
    /// </summary>
    private static readonly Dictionary<string, string[]> UsedPins = new()
    {
        ["nano-analog"] = ["A6", "A7"],
        ["nano-blink"] = ["D13"],
        ["nano-button"] = ["D2", "D13"],
        ["nano-lcd-clock"] = ["A4", "A5"],
        ["nano-serial"] = [],
        ["nano-servo"] = ["D9", "A0"],
        ["nano-timer-blink"] = ["D13"],
        ["nano-traffic-light"] = ["D2", "D3", "D4", "D7", "D8", "D9", "D10", "D11", "D13", "A0", "A1", "A2", "A4", "A5"],
    };

    [Fact]
    public void There_are_the_Unos_seven_examples_and_nano_analog_each_with_a_README()
    {
        Assert.Equal([.. Ported.Select(name => "nano-" + name).Append("nano-analog").Order(StringComparer.Ordinal)], Examples());
        Assert.Equal(UsedPins.Keys.Order(StringComparer.Ordinal), Examples());
        foreach (var example in Examples())
        {
            foreach (var file in new[] { "Program.cs", "README.md" })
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
    /// Each README builds and flashes the program for the Nano, and says how to flash a Nano whose upload fails at 115200
    /// baud (the old bootloader); the program needs ChipSharp.Hardware (and ChipSharp.Components) alone.
    /// </summary>
    [Fact]
    public void Each_README_builds_and_flashes_the_program_for_the_Nano_with_either_bootloader()
    {
        foreach (var example in Examples())
        {
            var readme = Readme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t nano" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t nano" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t nano-old-bootloader" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($"`{project}.hex`", readme, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"Registers\.\w+\(", Program(example));
            Assert.Subset(new HashSet<string> { "ChipSharp.Hardware", "ChipSharp.Components" }, References(example));
        }
    }

    /// <summary>
    /// Each README's wiring table names the pins the program uses, and only those (the LED "L", D13, is on the board);
    /// the program has each pin's number, and each constant it gives Pin's methods is one of them.
    /// </summary>
    [Fact]
    public void Each_READMEs_wiring_table_names_the_pins_its_program_uses()
    {
        foreach (var example in Examples())
        {
            var used = ProgramPins(example);
            var wired = ReadmePins(example);
            Assert.True(used.Union(["D13"]).ToHashSet().SetEquals(wired.Union(["D13"])),
                $"{example}: the program uses {string.Join(", ", used.Order())}, the README wires {string.Join(", ", wired.Order())}");
        }
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "nano-*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));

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

    [GeneratedRegex(@"\bPin\.(?:Output|Input|Write|Toggle|Read|Watch|WatchRising|WatchFalling|Unwatch)\((\d+)")]
    private static partial Regex PinCall();

    [GeneratedRegex(@"`(D\d+|A[0-7])`")]
    private static partial Regex HeaderPin();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();

    // a comment to the end of the line, and the spaces before it and at the end
    [GeneratedRegex(@"\s*//.*$|\s+$")]
    private static partial Regex Comment();
}
