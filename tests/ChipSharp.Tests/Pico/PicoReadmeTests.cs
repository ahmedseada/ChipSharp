using System.Text.RegularExpressions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Every Pico example's README (examples/pico-*, wave 7 wrote the missing ones): its build for the Pico (or pico-usb, the
/// Pico with its console on its USB port), and chipsim's command for each of rp2040js's: chipsim is how a reader without
/// Node.js simulates it, so each <c>node ..\..\tools\rp2040-sim\run.mjs</c> (or two-chips.mjs) line comes after the same
/// run in <c>chipsim rp2040</c> (or <c>chipsim two-chips</c>), its options the same.
/// </summary>
public sealed partial class PicoReadmeTests
{
    public static TheoryData<string> Examples => new(Directory.GetDirectories(Repository.Examples, "pico-*")
        .Select(folder => Path.GetFileName(folder)!).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Examples))]
    public void Each_Pico_examples_README_builds_for_the_Pico_and_runs_in_chipsim_before_rp2040js(string example)
    {
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md")).ReplaceLineEndings("\n");
        var lines = readme.Split('\n');
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));

        Assert.Matches($@"chipsharp build bin\\Release\\net10\.0\\{project}\.dll -t pico(-usb)?\n", readme);
        var node = lines.Select((line, i) => (Line: line, At: i)).Where(pair => NodeRun().IsMatch(pair.Line)).ToList();
        Assert.NotEmpty(node);
        foreach (var (line, at) in node)
        {
            var run = NodeRun().Match(line);
            var chipsim = (run.Groups["script"].Value == "run" ? "chipsim rp2040 " : "chipsim two-chips ") + run.Groups["options"].Value;
            Assert.True(lines.Take(at).Contains(chipsim), $"{example}: no '{chipsim}' before '{line}'");
        }

        Assert.Contains(@"`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`", readme, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^node \.\.\\\.\.\\tools\\rp2040-sim\\(?<script>run|two-chips)\.mjs (?<options>.+)$")]
    private static partial Regex NodeRun();
}
