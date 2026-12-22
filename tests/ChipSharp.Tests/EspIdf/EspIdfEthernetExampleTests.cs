using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Native Ethernet A's examples: on each Ethernet board (the WT32-ETH01, the Olimex ESP32-POE) a web page over Ethernet with
/// an address from DHCP (examples/*-web-get) and with a fixed one (examples/*-fixed-address). Their READMEs are the first
/// run's checklist; each builds through the CLI as an ESP-IDF app of Net and Ethernet, the size its README quotes. Their
/// code's Ethernet and Net run in QEMU in EspIdfEthernetTests, on a test board of QEMU's MAC.
/// </summary>
public sealed partial class EspIdfEthernetExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The examples, by board.</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        "olimex-esp32-poe-fixed-address", "olimex-esp32-poe-web-get", "wt32-eth01-fixed-address", "wt32-eth01-web-get",
    ];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string> Names => [.. Examples];

    /// <summary>The board an example builds for ("wt32-eth01-web-get": wt32-eth01).</summary>
    private static string Board(string example) =>
        example.StartsWith("wt32-eth01-", StringComparison.Ordinal) ? "wt32-eth01" : "olimex-esp32-poe";

    private static bool IsFixed(string example) => example.EndsWith("-fixed-address", StringComparison.Ordinal);

    /// <summary>The example's project name ("Wt32Eth01WebGet").</summary>
    private static string Project(string example) => Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));

    [Fact]
    public void Each_examples_README_is_the_checklist_and_its_program_names_no_pin_of_the_port()
    {
        Assert.Equal(Examples, ((string[])["wt32-eth01-*", "olimex-esp32-poe-*"])
            .SelectMany(pattern => Directory.GetDirectories(Repository.Examples, pattern)).Select(Path.GetFileName)
            .Order(StringComparer.Ordinal));
        foreach (var example in Examples)
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            var words = Whitespace().Replace(readme, " ");                // the README's lines wrap anywhere
            var board = Board(example);
            foreach (var text in new[]
            {
                $"chipsharp setup -t {board} --with-wifi",
                $@"chipsharp build bin\Release\net10.0\{Project(example)}.dll -t {board}",
                $@"chipsharp flash bin\Release\net10.0\{Project(example)}.dll -t {board}",
                $"{board}: an ESP-IDF 6.1.1 app, as the program uses net and ethernet (the CPU at 160 MHz)",
                "not yet been tried on a real board", "## The checklist", "## When it does not work",
                "The cable is out", "The cable is back: address",
            })
            {
                Assert.Contains(text, words, StringComparison.Ordinal);
            }

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.Contains($"-t {board}", program, StringComparison.Ordinal);
            var code = string.Join('\n', program.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotContain("Wifi.", code, StringComparison.Ordinal);         // Ethernet alone (comments may compare)
            Assert.DoesNotContain("0x", code, StringComparison.Ordinal);
            if (IsFixed(example))
            {
                // the fixed address's four, W5500.UseAddress's order, and the README's section on choosing them
                Assert.Equal(1, Regex.Count(program, @"Ethernet\.Connect\(address, subnetMask, gateway, nameServer\)"));
                Assert.Contains("## Your addresses", readme, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(1, Regex.Count(program, @"Ethernet\.Connect\(30_000\)"));
            }
        }

        // the board without isolation says so, and the clock's errata
        var poe = File.ReadAllText(Path.Combine(Repository.Examples, "olimex-esp32-poe-web-get", "README.md"));
        Assert.Contains("**The board is not isolated**", poe, StringComparison.Ordinal);
        Assert.Contains("Espressif's errata", poe, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Name.dll -t board</c>, as each README says: the four
    /// images, the line that says it is an ESP-IDF app of Net and Ethernet at 160 MHz, and the README's size that of this
    /// build within 5%.
    /// </summary>
    [EspIdfTheory]
    [RunsLong]
    [MemberData(nameof(Names))]
    public async Task Each_example_builds_through_the_CLI_as_an_ESP_IDF_app_of_Net_and_Ethernet_as_its_README_says(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var board = Board(example);
        var folder = Path.Combine(_scratch, board);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", folder);

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        foreach (var image in new[] { ".bin", ".bootloader.bin", ".partitions.bin", ".merged.bin" })
        {
            Assert.Contains(lines, line => line.EndsWith(Project(example) + image, StringComparison.Ordinal) && File.Exists(line));
        }

        Assert.Contains($"{board}: an ESP-IDF 6.1.1 app, as the program uses net and ethernet (the CPU at 160 MHz)", lines);
        var size = Assert.Single(lines, line => line.StartsWith("ESP-IDF app ", StringComparison.Ordinal));
        output.WriteLine(size);
        var built = double.Parse(BuildSize().Match(size).Groups["app"].Value, CultureInfo.InvariantCulture);
        var quoted = ReadmeSize().Match(File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md")));
        Assert.True(quoted.Success, "the README quotes no size of the app in its 1536 KB partition");
        var said = double.Parse(quoted.Groups["app"].Value, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB:\n{size}");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition")]
    private static partial Regex BuildSize();

    [GeneratedRegex(@"the app \*\*(?<app>\d+(\.\d)?) KB\*\* of its 1536 KB partition")]
    private static partial Regex ReadmeSize();
}
