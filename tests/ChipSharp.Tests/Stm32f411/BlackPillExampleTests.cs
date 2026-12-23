using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32f411;

/// <summary>
/// The example projects for the Black Pill (examples/blackpill-*), the Blue Pill's eight on the STM32F411CE and the
/// command prompt on its own USB port, built the way their READMEs say (dotnet build of the project, then
/// <c>chipsharp build -t blackpill-f411</c> of its .dll, <c>-t blackpill-f411-usb</c> for blackpill-usb-serial), and what
/// each takes of the chip's 512 KB of flash and 128 KB of SRAM, in the test's output. They use the portable API alone
/// (Pin, Timing, [Interrupt], Console, Pwm, I2c, Clock, Stopwatch and ChipSharp.Components' Lcd and Ds1307): no
/// Registers, nothing of the STM32F411's own.
/// </summary>
public sealed partial class BlackPillExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_examples_for_the_Black_Pill_each_with_a_README_and_the_portable_API_alone()
    {
        Assert.Equal(
            [
                "blackpill-adc-pwm", "blackpill-blink", "blackpill-button", "blackpill-classes", "blackpill-lcd-clock",
                "blackpill-serial", "blackpill-servo", "blackpill-spi-shift-register", "blackpill-storage",
                "blackpill-timer-blink", "blackpill-traffic-light", "blackpill-usb-serial",
            ],
            Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t blackpill-f411", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp flash", readme, StringComparison.Ordinal);
            Assert.Contains("not yet tried on a real board", readme, StringComparison.OrdinalIgnoreCase);

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Contains(@"..\..\src\ChipSharp.Hardware\ChipSharp.Hardware.csproj",
                File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Every example builds for the board, in the chip's memory; the heap only for those that make objects; the storage
    /// area (the flash's 128 KB sectors 5 to 7) only for the one that keeps values, as its README says.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task Every_example_builds_for_the_Black_Pill_in_the_chips_memory()
    {
        // one after another: each is a dotnet build, and the PC is shared
        var built = new List<BuiltExample>();
        foreach (var example in Examples())
        {
            built.Add(await BuildAsync(example, _scratch));
        }

        foreach (var example in built)
        {
            output.WriteLine(example.ToString());
            Assert.InRange(example.Flash, 1024, 48 * 1024);
        }

        // the programs with objects (strings, lists, records) have the heap; the others none, and the smallest
        string[] withHeap = ["blackpill-classes", "blackpill-lcd-clock", "blackpill-serial", "blackpill-timer-blink"];
        Assert.All(built, example => Assert.Equal(withHeap.Contains(example.Name), example.Size.Contains("+ heap 96 KB",
            StringComparison.Ordinal)));
        Assert.InRange(built.Single(e => e.Name == "blackpill-blink").Flash, 1024, 4 * 1024);
        Assert.All(built, example => Assert.Equal(example.Name == "blackpill-storage", example.Storage is not null));
        var storage = built.Single(e => e.Name == "blackpill-storage").Storage!;
        Assert.Equal("storage 384 KB: flash 0x8020000-0x807ffff, erased 131072 bytes at a time", storage);
        Assert.Contains(storage, File.ReadAllText(Path.Combine(Repository.Examples, "blackpill-storage", "README.md")),
            StringComparison.Ordinal);
    }

    /// <summary>What a build of an example printed: the .elf, what it takes of the chip, and its storage area if it has one.</summary>
    internal sealed record BuiltExample(string Name, string Elf, string Size, double Flash, string? Storage = null)
    {
        public override string ToString() => $"{Name}: {Size}";
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t blackpill-f411 (the USB
    /// console's example -t blackpill-f411-usb, as its README says) into <paramref name="scratch"/>; returns its .elf and
    /// the memory report, and the line after it, where a program that keeps values keeps them ("storage ...").
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));
        var board = example == "blackpill-usb-serial" ? "blackpill-f411-usb" : "blackpill-f411";

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o",
            Path.Combine(scratch, example, board));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("note:", StringComparison.Ordinal)).ToList();
        Assert.Equal(lines.Count == 3 && lines[2].StartsWith("storage ", StringComparison.Ordinal) ? 3 : 2, lines.Count);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".elf", Path.GetFileName(lines[0]));
        var size = MemoryReport().Match(lines[1]);
        Assert.True(size.Success, lines[1]);
        var flash = double.Parse(size.Groups["flash"].Value, CultureInfo.InvariantCulture)
            * (size.Groups["unit"].Value == "KB" ? 1024 : 1);
        return new BuiltExample(example, lines[0], lines[1], flash, lines.Count == 3 ? lines[2] : null);
    }

    internal static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "blackpill-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 512 KB \(\d+\.\d%\), SRAM \d+(\.\d)? (bytes|KB)( \+ heap 96 KB)? of 128 KB \(stack 8 KB reserved\)$")]
    private static partial Regex MemoryReport();
}
