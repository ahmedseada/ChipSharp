using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The D1 Mini's example projects (examples/d1mini-*) as their READMEs build them: <c>dotnet build</c> of the project and
/// <c>chipsharp build -t d1-mini</c> of its .dll, which writes Name.bin, the flash image; and that image byte for byte what
/// esptool's own <c>elf2image --chip esp8266</c> writes from the same .elf (its two files, <c>-0x00000.bin</c> and
/// <c>-0x10000.bin</c>, at their offsets, 0xff between). Each example's folder has a README with the build, flash and
/// chipsim commands, the chipsim one the same as the program's header comment. The test's output shows the sizes.
/// </summary>
public sealed partial class Esp8266ExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The examples' folders' names, in order.</summary>
    private static string[] Names() =>
        [.. Directory.GetDirectories(Repository.Examples, "d1mini-*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal)];

    public static TheoryData<string> Examples => new(Names());

    [Fact]
    public void There_are_the_nine_examples_and_each_has_a_README_with_its_commands_and_says_it_is_not_yet_tried()
    {
        Assert.Equal(
            [
                "d1mini-blink", "d1mini-button", "d1mini-classes", "d1mini-lcd-clock", "d1mini-pwm-fade", "d1mini-serial",
                "d1mini-spi-shift-register", "d1mini-storage", "d1mini-timer-blink",
            ],
            Names());
        foreach (var example in Names())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            var name = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains($"chipsharp build bin\\Release\\net10.0\\{name}.dll -t d1-mini", readme);
            Assert.Contains($"chipsharp flash bin\\Release\\net10.0\\{name}.dll -t d1-mini", readme);
            Assert.Contains("not yet tried on a real board", readme, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Not yet tried on a real board", program);
            var chipsim = Assert.Single(ChipsimLine().Matches(program)).Groups[1].Value;
            Assert.Contains("chipsim " + chipsim, readme);
        }
    }

    /// <summary>
    /// The example builds to the flash image, its entry in IRAM, and its README quotes what the build says: the memory
    /// line, and for a program that uses Storage (Settings) the line that says where its area is, from the first sector
    /// after the image to the end of the module's 4 MB.
    /// </summary>
    [XtensaTheory]
    [MemberData(nameof(Examples))]
    public async Task An_example_builds_as_its_README_says(string example)
    {
        var (bin, size, storage) = await BuildAsync(example);

        Assert.Matches(MemoryLine(), size);
        var image = Esp8266Image.Read(File.ReadAllBytes(bin));
        Assert.InRange(image.Entry, 0x40100000u, 0x40107FFFu);
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));
        Assert.Contains($"`{size}`", readme, StringComparison.Ordinal);
        Assert.Equal(example == "d1mini-storage", storage is not null);
        if (storage is not null)
        {
            var start = (new FileInfo(bin).Length + 4095) / 4096 * 4096;
            Assert.Equal(string.Create(CultureInfo.InvariantCulture,
                $"storage {(0x400000 - start) / 1024} KB: SPI flash 0x{start:x}-0x3fffff, erased 4096 bytes at a time"), storage);
            Assert.Contains($"`{storage}`", readme, StringComparison.Ordinal);
        }

        output.WriteLine($"{example}: {size}, {new FileInfo(bin).Length} bytes from flash offset 0");
    }

    [Esp8266EsptoolTheory]
    [MemberData(nameof(Examples))]
    public async Task An_examples_image_is_esptools_elf2image_byte_for_byte(string example)
    {
        var (bin, _, _) = await BuildAsync(example);
        var elf = Path.Combine(Path.GetDirectoryName(bin)!, Path.GetFileNameWithoutExtension(bin) + ".elf");
        Assert.True(File.Exists(elf), elf);

        var tool = Esp8266EsptoolTheoryAttribute.Tool!;
        var prefix = Path.Combine(_scratch, "esptool", example + "-");
        Directory.CreateDirectory(Path.GetDirectoryName(prefix)!);
        Run(tool, "--chip", "esp8266", "elf2image", "--flash-mode", "dio", "--flash-freq", "40m", "--flash-size", "4MB", "-o", prefix, elf);

        var mine = File.ReadAllBytes(bin);
        var rom = File.ReadAllBytes(prefix + "0x00000.bin");
        var irom = File.ReadAllBytes(prefix + "0x10000.bin");
        Assert.Equal(rom, mine[..rom.Length]);
        Assert.All(mine[rom.Length..0x10000], b => Assert.Equal(0xFF, b));
        Assert.Equal(irom, mine[0x10000..]);
        Assert.Equal(ElfFile.Read(elf).Entry, Esp8266Image.Read(rom).Entry);
    }

    /// <summary>
    /// examples/<paramref name="example"/> built as its README does; the flash image, the memory line ("irom ..."), and
    /// Storage's line after it ("storage ..."), null for a program that does not use Storage.
    /// </summary>
    private async Task<(string Bin, string Size, string? Storage)> BuildAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "d1-mini", "-o", Path.Combine(_scratch, "d1-mini"),
            "--keep");

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var name = Path.GetFileNameWithoutExtension(project);
        var bin = Assert.Single(lines, line => Path.GetFileName(line) == name + ".bin");
        var size = Assert.Single(lines, line => line.StartsWith("irom ", StringComparison.Ordinal));
        var storage = lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal));
        return (bin, size, storage);
    }

    private static void Run(EsptoolTool tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool.Path)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in tool.Prefix.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var printed = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"esptool {string.Join(' ', arguments)}: {printed}{errors.Result}");
    }

    // "irom 4.1 KB of 960 KB (0.4%), dram 672 bytes of 96 KB (stack 8 KB reserved)", with "+ heap 56 KB" for a heap
    [GeneratedRegex(@"^irom [\d.]+ (KB|bytes) of 960 KB \([\d.]+%\), dram [\d.]+ (KB|bytes)( \+ heap 56 KB)? of 96 KB \(stack 8 KB reserved\)$")]
    private static partial Regex MemoryLine();

    [GeneratedRegex(@"chipsim (esp8266 [^\r\n]+)")]
    private static partial Regex ChipsimLine();
}

/// <summary>A theory that builds a D1 Mini program and checks it with the real esptool; skipped without esp-clang or esptool.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class Esp8266EsptoolTheoryAttribute : TheoryAttribute
{
    private static readonly Lazy<EsptoolTool?> Found = new(() =>
    {
        try
        {
            return new EsptoolFlasher().FindEsptool();
        }
        catch (ChipSharp.Abstractions.ChipSharpException)
        {
            return null;
        }
    });

    /// <summary>esptool as found on this machine; null when there is none.</summary>
    public static EsptoolTool? Tool => Found.Value;

    public Esp8266EsptoolTheoryAttribute()
    {
        if (XtensaBuild.MissingEspClang.Value is { } reason)
        {
            Skip = reason;
        }
        else if (Found.Value is null)
        {
            Skip = "esptool was not found (CHIPSHARP_ESPTOOL, the PATH, " + EsptoolFlasher.ToolsFolder + ", " +
                EsptoolFlasher.StandaloneFolder + ", py -m esptool).";
        }
    }
}
