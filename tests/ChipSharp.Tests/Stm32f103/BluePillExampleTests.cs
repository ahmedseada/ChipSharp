using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The example projects for the Blue Pill (examples/bluepill-*), built the way their READMEs say (dotnet build of the
/// project, then <c>chipsharp build -t bluepill</c> of its .dll), and what each takes of the chip's 64 KB of flash and
/// 20 KB of SRAM, in the test's output. They use the portable API alone (Pin, Timing, [Interrupt], Console, Pwm, I2c,
/// Clock, Stopwatch and ChipSharp.Components' Lcd and Ds1307): no Registers, nothing of the STM32F103's own.
/// </summary>
public sealed partial class BluePillExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_examples_for_the_Blue_Pill_each_with_a_README_and_the_portable_API_alone()
    {
        Assert.Equal(
            [
                "bluepill-blink", "bluepill-button", "bluepill-classes", "bluepill-lcd-clock", "bluepill-serial",
                "bluepill-servo", "bluepill-timer-blink", "bluepill-traffic-light",
            ],
            Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t bluepill", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp flash", readme, StringComparison.Ordinal);
            Assert.Contains("not yet tried on a real board", readme, StringComparison.OrdinalIgnoreCase);

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Contains(@"..\..\src\ChipSharp.Hardware\ChipSharp.Hardware.csproj",
                File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
        }
    }

    /// <summary>Every example builds for the board, in the chip's memory; the heap only for those that make objects.</summary>
    [PicoFact]
    [RunsLong]
    public async Task Every_example_builds_for_the_Blue_Pill_in_the_chips_memory()
    {
        // one after another: each is a dotnet build, and the PC is shared
        var built = new List<BuiltExample>();
        foreach (var example in Examples())
        {
            built.Add(await BuildAsync(example));
        }

        foreach (var example in built)
        {
            output.WriteLine(example.ToString());
            Assert.InRange(example.Flash, 1024, 40 * 1024);
        }

        // the programs with objects (strings, lists, records) have the heap; the others none, and the smallest
        string[] withHeap = ["bluepill-classes", "bluepill-lcd-clock", "bluepill-serial", "bluepill-timer-blink"];
        Assert.All(built, example => Assert.Equal(withHeap.Contains(example.Name), example.Size.Contains("+ heap 12 KB",
            StringComparison.Ordinal)));
        Assert.InRange(built.Single(e => e.Name == "bluepill-blink").Flash, 1024, 4 * 1024);
    }

    /// <summary>What a build of an example printed: the .elf, and what it takes of the chip.</summary>
    internal sealed record BuiltExample(string Name, string Elf, string Size, double Flash)
    {
        public override string ToString() => $"{Name}: {Size}";
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t bluepill into
    /// <paramref name="scratch"/>; returns its .elf and the memory report.
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "bluepill", "-o",
            Path.Combine(scratch, example, "bluepill"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("note:", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".elf", Path.GetFileName(lines[0]));
        var size = MemoryReport().Match(lines[1]);
        Assert.True(size.Success, lines[1]);
        var flash = double.Parse(size.Groups["flash"].Value, CultureInfo.InvariantCulture)
            * (size.Groups["unit"].Value == "KB" ? 1024 : 1);
        return new BuiltExample(example, lines[0], lines[1], flash);
    }

    private Task<BuiltExample> BuildAsync(string example) => BuildAsync(example, _scratch);

    internal static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "bluepill-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 64 KB \(\d+\.\d%\), SRAM \d+(\.\d)? (bytes|KB)( \+ heap 12 KB)? of 20 KB \(stack 4 KB reserved\)$")]
    private static partial Regex MemoryReport();
}
