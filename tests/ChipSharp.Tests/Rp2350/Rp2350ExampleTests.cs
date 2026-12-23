using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The example projects for the Waveshare RP2350-Zero (examples/rp2350zero-*), the Pico's set (examples/pico-*) on the
/// RP2350-Zero's pins, built the way their READMEs say (dotnet build of the project, then <c>chipsharp build -t
/// rp2350-zero</c> of its .dll), and what each takes of the board's 4 MB of flash and 520 KB of SRAM, in the test's
/// output. They use the portable API alone (Pin, Timing, [Interrupt], Console, Adc, Pwm, I2c, Spi, Clock and
/// ChipSharp.Components' parts): nothing of the RP2350's own. The board's only LED is a WS2812 on GPIO 16, which a plain
/// pin cannot light, so the LED of an example is one of the reader's own, on GPIO 15; rp2350zero-rgb-led lights the
/// WS2812 itself, through Ws2812Pin (a bit stream on PIO), and has no Pico twin, as pico-ws2812 has no RP2350-Zero one.
/// </summary>
public sealed partial class Rp2350ExampleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The examples of WS2812 RGB LEDs on a pin timed by PIO, which have no twin: the Pico's strip on a GPIO of its own,
    /// and the RP2350-Zero's own LED on GPIO 16.
    /// </summary>
    private static readonly string[] Ws2812Examples = ["pico-ws2812", "rp2350zero-rgb-led"];

    /// <summary>
    /// The Pico's examples that are the Pico's alone, with no twin on the RP2350 Zero: the USB classes' (on pico-usb), and
    /// the parts' of packs A, B and C (one board each, the parts' drivers being the same on every chip).
    /// </summary>
    private static readonly string[] PicoOnlyExamples =
    [
        "pico-usb-drive", "pico-usb-keyboard", "pico-usb-midi",
        "pico-battery-clock", "pico-compass", "pico-distance-light", "pico-environment", "pico-pulse", "pico-touch-pads",
        "pico-displays", "pico-thermocouple", "pico-touch-paint",
        "pico-lora-button", "pico-modbus-can", "pico-music-box",
        // the networking's and packs D and E's
        "pico-air-quality", "pico-apa102", "pico-dmx-sender", "pico-espat-web", "pico-ethernet-page", "pico-hc12-radio",
        "pico-large-tft", "pico-led-keys", "pico-light-heat", "pico-lin", "pico-lora-sx1262", "pico-nfc-reader", "pico-oleds",
        "pico-orientation", "pico-tft-3wire",
    ];

    /// <summary>The start of a README's line that runs the example in rp2350js.</summary>
    private const string NodeRun = @"node ..\..\tools\rp2350-sim\run.mjs ";

    [Fact]
    public void The_RP2350_Zero_has_the_Picos_examples_each_with_a_README_and_the_portable_API_alone()
    {
        // every Pico example has its twin, by name (but the WS2812 ones, each its board's own, and the Pico's alone)
        var pico = Directory.GetDirectories(Repository.Examples, "pico-*").Select(folder => Path.GetFileName(folder))
            .Where(example => !Ws2812Examples.Contains(example) && !PicoOnlyExamples.Contains(example))
            .Select(example => example![5..]).Order(StringComparer.Ordinal);
        Assert.All(PicoOnlyExamples, example => Assert.True(Directory.Exists(Path.Combine(Repository.Examples, example)), example));
        Assert.Equal(pico, Examples().Where(example => !Ws2812Examples.Contains(example))
            .Select(example => example["rp2350zero-".Length..]).Order(StringComparer.Ordinal));
        Assert.All(Ws2812Examples, example => Assert.True(Directory.Exists(Path.Combine(Repository.Examples, example)), example));
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t rp2350-zero", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp flash", readme, StringComparison.Ordinal);
            Assert.Contains("not yet tried on a real board", readme, StringComparison.OrdinalIgnoreCase);
            // chipsim's RP2350 runs it, with the boot ROM setup's emulators bring; rp2350js's run (Node.js) is the same
            // run, after chipsim's
            Assert.Contains("chipsim rp2350 ", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp setup -t rp2350-zero --with-emulators", readme.ReplaceLineEndings(" "), StringComparison.Ordinal);
            var lines = readme.ReplaceLineEndings("\n").Split('\n');
            foreach (var (line, at) in lines.Select((line, i) => (line, i)).Where(pair => pair.line.StartsWith(NodeRun, StringComparison.Ordinal)))
            {
                var chipsim = "chipsim rp2350 " + line[NodeRun.Length..];
                Assert.True(lines.Take(at).Contains(chipsim), $"{example}: no '{chipsim}' before '{line}'");
            }

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Contains("rp2350-zero", program, StringComparison.Ordinal);
            // GPIO 16 is the WS2812's, and not on the board's pins: no pin of an example is 16, but the LED's own example's,
            // which drives the WS2812 through Ws2812Pin
            if (example == "rp2350zero-rgb-led")
            {
                Assert.Contains("const int LedPin = 16;", program, StringComparison.Ordinal);
                Assert.Contains("new Ws2812Pin(LedPin, colour)", program, StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotMatch(@"Pin\.\w+\(16\b|const int \w+ = 16\b|(red|yellow|green|sck|tx|rx|chipSelect|sda|scl): 16\b",
                    program);
            }
            Assert.Contains(@"..\..\src\ChipSharp.Hardware\ChipSharp.Hardware.csproj",
                File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
        }
    }

    /// <summary>Every example builds for the board, in the chip's memory; the heap only for those that make objects.</summary>
    [PicoFact]
    [RunsLong]
    public async Task Every_example_builds_for_the_RP2350_Zero_in_the_chips_memory()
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
            Assert.InRange(example.Flash, 1024, 40 * 1024);
        }

        // the programs with objects (strings, lists, classes) have the heap; the others none
        string[] withHeap = ["rp2350zero-traffic-light-m3", "rp2350zero-uart-echo"];
        Assert.All(built, example => Assert.Equal(withHeap.Contains(example.Name), example.Size.Contains("+ heap 480 KB",
            StringComparison.Ordinal)));
        Assert.InRange(built.Single(e => e.Name == "rp2350zero-blink").Flash, 1024, 4 * 1024);

        // the boot count alone uses Storage: its area from the first 4 KB sector after the program to the end of the 4 MB,
        // as its README says
        Assert.All(built, example => Assert.Equal(example.Name == "rp2350zero-storage", example.Storage is not null));
        var storage = built.Single(e => e.Name == "rp2350zero-storage").Storage!;
        Assert.Matches(@"^storage \d+ KB: flash 0x10[0-9a-f]{6}-0x103fffff, erased 4096 bytes at a time$", storage);
        Assert.Contains("\n" + storage + "\n", File.ReadAllText(Path.Combine(Repository.Examples, "rp2350zero-storage", "README.md"))
            .ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a build of an example printed: the .uf2, what it takes of the chip, and the storage line of a program that uses
    /// Storage (where its area is), or null.
    /// </summary>
    internal sealed record BuiltExample(string Name, string Uf2, string Size, double Flash, string? Storage)
    {
        public override string ToString() => $"{Name}: {Size}" + (Storage is null ? "" : $"; {Storage}");
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t rp2350-zero into
    /// <paramref name="scratch"/>; returns its .uf2 and the memory report.
    /// </summary>
    internal static async Task<BuiltExample> BuildAsync(string example, string scratch)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(scratch, example));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "rp2350-zero", "-o",
            Path.Combine(scratch, example, "rp2350-zero"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("note:", StringComparison.Ordinal)).ToList();
        // a program that uses Storage: the line after the memory report says where its area is
        var storage = lines.Count == 3 && lines[2].StartsWith("storage ", StringComparison.Ordinal) ? lines[2] : null;
        Assert.True(lines.Count == (storage is null ? 2 : 3), printed);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".uf2", Path.GetFileName(lines[0]));
        var size = MemoryReport().Match(lines[1]);
        Assert.True(size.Success, lines[1]);
        var flash = double.Parse(size.Groups["flash"].Value, CultureInfo.InvariantCulture)
            * (size.Groups["unit"].Value == "KB" ? 1024 : 1);
        return new BuiltExample(example, lines[0], lines[1], flash, storage);
    }

    internal static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "rp2350zero-*").Select(folder => Path.GetFileName(folder))
            .Order(StringComparer.Ordinal),
    ];

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) (?<unit>bytes|KB) of 4096 KB \(\d+\.\d%\), RAM \d+(\.\d)? (bytes|KB)( \+ heap 480 KB)? of 520 KB \(stack 8 KB reserved\)$")]
    private static partial Regex MemoryReport();
}
