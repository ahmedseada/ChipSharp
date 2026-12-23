using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Image.Esp;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// The example projects for the ESP32-C3 SuperMini (examples/esp32c3-*), the C6's eight on the SuperMini's pins, built the
/// way their READMEs say (dotnet build of the project, then <c>chipsharp build -t esp32c3-supermini</c> of its .dll): both
/// images, the app that ESP-IDF's bootloader accepts and the ROM-direct one, what each takes of the chip's SRAM (in the
/// test's output), and that each uses the portable API alone on pins the board leaves a program.
/// </summary>
public sealed partial class Esp32c3ExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The pins the examples use: what <c>chipsharp check</c> accepts on the board (its "pinFunctions.pin").</summary>
    private static readonly int[] FreePins = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 21];

    /// <summary>
    /// The GPIOs Wokwi's board-esp32-c3-devkitm-1 (the C3 board Wokwi has: it has no SuperMini) names otherwise than by
    /// their number (wokwi-boards, boards/esp32-c6-devkitc-1/board.json: "TX" is GPIO16 and "RX" GPIO17).
    /// </summary>
    private static readonly Dictionary<string, int> WokwiPinNames = new(StringComparer.Ordinal) { ["TX"] = 21, ["RX"] = 20 };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string> Names => [.. Examples()];

    /// <summary>Each example builds to both images, which fit the chip, with nothing mapped from flash in the ROM one.</summary>
    [PicoTheory]
    [MemberData(nameof(Names))]
    public async Task Each_example_builds_for_the_board(string example)
    {
        var built = await BuildAsync(example);

        Assert.True(built.Bytes > 0, built.ToString());
    }

    /// <summary>
    /// Each example has a README with the build and flash commands and the board's "not yet tried" warning, a Wokwi
    /// circuit that wires only the pins the program uses, and a program of the portable API alone.
    /// </summary>
    [Fact]
    public void Each_example_has_a_README_a_circuit_and_a_program_of_the_portable_API_on_free_pins()
    {
        Assert.Equal(["esp32c3-adc-pwm", "esp32c3-blink", "esp32c3-button", "esp32c3-classes", "esp32c3-lcd-clock",
            "esp32c3-lcd-traffic-light", "esp32c3-serial", "esp32c3-servo", "esp32c3-spi-shift-register", "esp32c3-storage",
            "esp32c3-timer-blink"], Examples());
        foreach (var example in Examples())
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            Assert.Contains("chipsharp build", readme, StringComparison.Ordinal);
            Assert.Contains("-t esp32c3-supermini", readme, StringComparison.Ordinal);
            Assert.Contains("chipsharp flash", readme, StringComparison.Ordinal);
            Assert.Contains("not yet been tried on a real board", readme, StringComparison.Ordinal);
            Assert.Contains("not been tried in Wokwi", readme, StringComparison.Ordinal);

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.DoesNotMatch(@"Registers\.\w+\(", program);
            Assert.Contains("Not yet tried on a real board", program, StringComparison.Ordinal);
            Assert.Subset(new HashSet<string> { "ChipSharp.Hardware", "ChipSharp.Components" },
                ProjectReferences(ExampleProjects.Project(example)).ToHashSet());

            var diagram = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "diagram.json")))!.AsObject();
            Assert.Equal("board-esp32-c3-devkitm-1", (string?)diagram["parts"]![0]!["type"]);
            if (program.Contains("Console.", StringComparison.Ordinal))
            {
                Assert.True((string?)diagram["parts"]![0]!["attrs"]?["serialInterface"] == "USB_SERIAL_JTAG",
                    $"{example}: the board part has no \"serialInterface\": \"USB_SERIAL_JTAG\"");
            }

            var wires = diagram["connections"]!.AsArray().Select(wire => (From: (string)wire![0]!, To: (string)wire[1]!)).ToList();
            foreach (var (from, to) in wires)
            {
                foreach (var end in new[] { from, to }.Where(end => end.StartsWith("esp:", StringComparison.Ordinal)))
                {
                    var name = end["esp:".Length..];
                    Assert.DoesNotContain(name, new[] { "20", "21", "11", "12", "17" }); // Wokwi's RX and TX; its board has no 11-17
                    Assert.True(name.StartsWith("GND.", StringComparison.Ordinal) || name.StartsWith("5V.", StringComparison.Ordinal) ||
                        name.StartsWith("3V3.", StringComparison.Ordinal) ||
                        FreePins.Contains(WokwiPinNames.TryGetValue(name, out var gpio)
                            ? gpio
                            : int.Parse(name, CultureInfo.InvariantCulture)), $"{example}: {end}");
                }
            }

            foreach (var led in diagram["parts"]!.AsArray().Where(part => (string?)part!["type"] == "wokwi-led"))
            {
                var id = (string)led!["id"]!;
                var label = (string)led["attrs"]!["label"]!;
                if (label == "8")
                {
                    // the SuperMini's own LED, lit when GPIO 8 is low: its anode to 3V3, its cathode to the pin
                    Assert.Contains(wires, wire => wire.From.StartsWith("esp:3V3.", StringComparison.Ordinal) && wire.To == $"{id}:A");
                    Assert.Contains(wires, wire => wire.From == $"{id}:C" && wire.To == "esp:8");
                    continue;
                }

                Assert.Contains(wires, wire => wire.From == $"{id}:C" && wire.To.StartsWith("esp:GND.", StringComparison.Ordinal));
                Assert.Contains(wires, wire => wire.From == $"esp:{label}" && wire.To == $"{id}:A");
            }
        }
    }

    /// <summary>What a build of an example printed: the .bin, and what it takes of the chip.</summary>
    internal sealed record BuiltExample(string Name, string Bin, string Size, long Bytes)
    {
        /// <summary>The ROM-direct image, Name.rom.bin; <see cref="Bin"/> is the ESP-IDF app.</summary>
        public string Rom { get; init; } = "";

        /// <summary>Where Storage's area is ("storage 4084 KB: SPI flash ..."), for a program that uses it; null otherwise.</summary>
        public string? Storage { get; init; }

        public override string ToString() => $"{Name}: {Size}, {Bytes} bytes of flash" + (Storage is null ? "" : "; " + Storage);
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t esp32c3-supermini; returns its
    /// images and the memory report, which the test's output shows.
    /// </summary>
    private async Task<BuiltExample> BuildAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "esp32c3-supermini", "-o",
            Path.Combine(_scratch, "esp32c3-supermini"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        // the board's chip file has an "espIdf" block since Wi-Fi wave 2's D2, so the build says which build it picked
        // (a program that uses Wifi or Net is built with ESP-IDF; these use neither)
        Assert.Single(lines, line => line.Contains(": the freestanding build, as the program uses no ESP-IDF feature (the CPU at ",
            StringComparison.Ordinal));
        lines = [.. lines.Where(line => !line.Contains(": the freestanding build, as the program uses no ESP-IDF feature",
            StringComparison.Ordinal))];
        // a program that uses Storage (Settings) gets the line that says where its area is after the memory line
        var storage = lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal));
        lines = [.. lines.Where(line => line != storage)];
        Assert.Equal(4, lines.Length);
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".bin", Path.GetFileName(lines[0]));
        Assert.Equal(Path.GetFileNameWithoutExtension(project) + ".rom.bin", Path.GetFileName(lines[1]));
        Assert.True(MemoryReport().IsMatch(lines[2]), lines[2]);
        Assert.Contains("chipsharp flash writes it at 0x0", lines[3]);
        var rom = EspImage.Read(File.ReadAllBytes(lines[1]));
        Assert.Equal(5, rom.ChipId);
        Assert.DoesNotContain(rom.Segments, segment => EspChip.Esp32c3.IsMapped(segment.Address));
        Assert.True(EspAppDescription.IsPresent(rom.Segments[0].Data));
        Assert.Equal([], EspIdfBootloaderRules.Check(File.ReadAllBytes(lines[0]), EspChip.Esp32c3));
        var built = new BuiltExample(example, lines[0], lines[2], new FileInfo(lines[1]).Length) { Rom = lines[1], Storage = storage };
        output.WriteLine(built.ToString());
        return built;
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "esp32c3-*").Select(folder => Path.GetFileName(folder))
            .Where(name => !ChipSharp.Tests.EspIdf.EspIdfRiscvExampleTests.Examples.Contains(name)).Order(),
    ];

    private static string[] ProjectReferences(string project) =>
    [
        .. ProjectReference().Matches(File.ReadAllText(project)).Select(match => match.Groups["name"].Value),
    ];

    [GeneratedRegex(@"^iram \d+(\.\d)? (KB|bytes) of 369\.8 KB \(\d+\.\d%\), dram \d+(\.\d)? (KB|bytes)( \+ heap 266 KB)? of 379\.8 KB \(stack 16 KB reserved\)$")]
    private static partial Regex MemoryReport();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();
}
