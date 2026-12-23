using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The example projects for the Blue Pill (examples/bluepill-*), built the way their READMEs say (dotnet build of the
/// project, then <c>chipsharp build -t bluepill</c> of its .dll, or <c>-t bluepill-usb</c> for the one whose console is
/// the board's USB port, bluepill-usb-serial), and what each takes of the chip's 64 KB of flash and 20 KB of SRAM, in
/// the test's output. They use the portable API alone (Pin, Timing, [Interrupt], Console, Pwm, I2c, Clock, Stopwatch and
/// ChipSharp.Components' Lcd and Ds1307): no Registers, nothing of the STM32F103's own.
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
                "bluepill-adc-pwm", "bluepill-blink", "bluepill-button", "bluepill-classes", "bluepill-lcd-clock",
                "bluepill-serial", "bluepill-servo", "bluepill-spi-shift-register", "bluepill-storage", "bluepill-timer-blink",
                "bluepill-traffic-light", "bluepill-usb-serial",
            ],
            Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains($"-t {Target(example)}", readme, StringComparison.Ordinal);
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
    /// area (the flash's pages the program leaves) only for the one that keeps values, as its README says.
    /// </summary>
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
        // the prompt on the USB console: the CDC function and the USB peripheral's driver (BluePillUsbConsoleTests has
        // their own sizes), no heap
        Assert.InRange(built.Single(e => e.Name == "bluepill-usb-serial").Flash, 4 * 1024, 16 * 1024);
        // the boot count's area: the 1 KB pages above the program, to the end of the 64 KB
        Assert.All(built, example => Assert.Equal(example.Name == "bluepill-storage", example.Storage is not null));
        var storage = built.Single(e => e.Name == "bluepill-storage");
        Assert.Matches(@"^storage \d+ KB: flash 0x80[0-9a-f]{5}-0x800ffff, erased 1024 bytes at a time$", storage.Storage);
        Assert.Contains(storage.Storage!, File.ReadAllText(Path.Combine(Repository.Examples, "bluepill-storage", "README.md")),
            StringComparison.Ordinal);
    }

    /// <summary>What a build of an example printed: the .elf, what it takes of the chip, and its storage area if it has one.</summary>
    internal sealed record BuiltExample(string Name, string Elf, string Size, double Flash, string? Storage = null)
    {
        public override string ToString() => $"{Name}: {Size}";
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t bluepill (or
    /// <paramref name="target"/>; by default the example's own, <see cref="Target"/>) into <paramref name="scratch"/>;
    /// returns its .elf and the memory report, and the line after it, where a program that keeps values keeps them
    /// ("storage ...").
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch, string? target = null)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));

        target ??= Target(example);
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o",
            Path.Combine(scratch, example, target));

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

    private Task<BuiltExample> BuildAsync(string example) => BuildAsync(example, _scratch);

    /// <summary>The board an example is for: "bluepill-usb" for the one on the USB console, else "bluepill".</summary>
    internal static string Target(string example) => example == "bluepill-usb-serial" ? "bluepill-usb" : "bluepill";

    internal static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "bluepill-*").Select(folder => Path.GetFileName(folder)).Order(),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 64 KB \(\d+\.\d%\), SRAM \d+(\.\d)? (bytes|KB)( \+ heap 12 KB)? of 20 KB \(stack 4 KB reserved\)$")]
    private static partial Regex MemoryReport();
}
