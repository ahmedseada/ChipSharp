using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32h743;

/// <summary>
/// The example projects for the WeAct MiniSTM32H743 (examples/h743-*), built the way their READMEs say (dotnet build of
/// the project, then <c>chipsharp build -t weact-h743</c> of its .dll, <c>-t weact-h743-usb</c> for h743-usb-serial, the
/// command prompt on the board's own USB port), and what each takes of the chip's 2 MB of flash,
/// 128 KB of DTCM and 512 KB of AXI SRAM (the heap), in the test's output. They use the portable API alone (Pin, Timing,
/// [Interrupt], Console, Spi, Stopwatch and ChipSharp.Components' Tft, W25q, W25qBlocks and Fat): no Registers, nothing
/// of the STM32H743's own.
/// </summary>
public sealed partial class H743ExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_examples_for_the_WeAct_H743_each_with_a_README_and_the_portable_API_alone()
    {
        Assert.Equal(
            ["h743-blink", "h743-button", "h743-classes", "h743-external-flash", "h743-flash", "h743-lcd", "h743-serial",
                "h743-timer-blink", "h743-usb-serial"],
            Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t weact-h743", readme, StringComparison.Ordinal);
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
    public async Task Every_example_builds_for_the_WeAct_H743_in_the_chips_memory()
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
            Assert.InRange(example.Flash, 1024, 96 * 1024);
        }

        // the programs with objects (strings made at run time, lists, records) have the heap, in the AXI SRAM, SRAM1-SRAM3
        // and SRAM4; the others
        // none, and the smallest
        string[] withHeap = ["h743-classes", "h743-external-flash", "h743-flash", "h743-serial", "h743-timer-blink"];
        Assert.All(built, example => Assert.Equal(withHeap.Contains(example.Name),
            example.Size.EndsWith(", heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4: 864 KB in all",
                StringComparison.Ordinal)));
        Assert.InRange(built.Single(e => e.Name == "h743-blink").Flash, 1024, 8 * 1024);
    }

    /// <summary>What a build of an example printed: the .elf, and what it takes of the chip.</summary>
    internal sealed record BuiltExample(string Name, string Elf, string Size, double Flash)
    {
        public override string ToString() => $"{Name}: {Size}";
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t weact-h743 (the USB console's
    /// example -t weact-h743-usb, as its README says) into <paramref name="scratch"/>; returns its .elf and the memory
    /// report.
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));
        var board = example == "h743-usb-serial" ? "weact-h743-usb" : "weact-h743";

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o",
            Path.Combine(scratch, example, board));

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
        .. Directory.GetDirectories(Repository.Examples, "h743-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 2048 KB \(\d+\.\d%\), dtcm \d+(\.\d)? (bytes|KB) of 128 KB \(stack 16 KB reserved\)(, heap 512 KB in axisram \(512 KB\) \+ 288 KB in sram123 \+ 64 KB in sram4: 864 KB in all)?$")]
    private static partial Regex MemoryReport();
}
