using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The Wi-Fi and networking examples of the RISC-V chips (Wi-Fi wave 2's D2): examples/esp32c3-wifi, esp32c6-wifi,
/// esp32c5-wifi and their -web-get, the S3's two (esp32s3-wifi, esp32s3-web-get) with each board's LED and console; and
/// their Bluetooth LE examples (Bluetooth LE step 8): esp32c3-ble-serial, esp32c6-ble-serial, esp32c5-ble-serial, the
/// S3's esp32s3-ble-serial with each board's LED and the free memory before and after the radio starts.
/// Programs that use Wifi, so <c>chipsharp build</c> builds them as ESP-IDF apps, which chipsim cannot run: their READMEs
/// are the owner's checklists for the first real join (the chips' freestanding example tests leave them out,
/// <see cref="Examples"/>). Each is built through the real CLI as its README says, its program keeps the placeholder
/// network, and the Wi-Fi example is booted in Espressif's QEMU over its OpenCores Ethernet MAC, its keys typed on UART0.
/// </summary>
public sealed partial class EspIdfRiscvExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The examples, which the chips' own example tests (Esp32c3ExampleTests, ...) leave out.</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        "esp32c3-ble-serial", "esp32c3-web-get", "esp32c3-wifi", "esp32c5-ble-serial", "esp32c5-web-get", "esp32c5-wifi",
        "esp32c6-ble-serial", "esp32c6-web-get", "esp32c6-wifi",
    ];

    /// <summary>What a build of an example says it uses: wifi, wifi and net, or ble.</summary>
    private static string Uses(string example) =>
        example.EndsWith("-wifi", StringComparison.Ordinal) ? "wifi"
        : example.EndsWith("-ble-serial", StringComparison.Ordinal) ? "ble"
        : "wifi and net";

    private static bool IsBle(string example) => example.EndsWith("-ble-serial", StringComparison.Ordinal);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string> Names => [.. Examples];

    /// <summary>The chip of an example ("esp32c3-wifi": esp32c3).</summary>
    private static string Chip(string example) => example[..example.IndexOf('-', StringComparison.Ordinal)];

    /// <summary>The board an example builds for.</summary>
    private static string Board(string example) => EspIdfRiscv.Parent(Chip(example));

    /// <summary>The example's project name ("Esp32c3Wifi", "Esp32c5WebGet").</summary>
    private static string Project(string example) =>
        Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));

    [Fact]
    public void Each_examples_README_is_the_checklist_and_its_program_keeps_the_placeholders()
    {
        Assert.Equal(Examples, Directory.GetDirectories(Repository.Examples, "esp32c*-*")
            .Select(folder => Path.GetFileName(folder)).Where(name => name.EndsWith("-wifi", StringComparison.Ordinal)
                || name.EndsWith("-web-get", StringComparison.Ordinal) || IsBle(name)).Order(StringComparer.Ordinal));
        foreach (var example in Examples)
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            var board = Board(example);
            foreach (var text in new[]
            {
                $"chipsharp setup -t {board} --with-wifi", $"chipsharp setup -t {board} --with-wifi --check",
                $@"chipsharp build bin\Release\net10.0\{Project(example)}.dll -t {board}",
                $@"chipsharp flash bin\Release\net10.0\{Project(example)}.dll -t {board}",
                $"{board}: an ESP-IDF 6.1.1 app, as the program uses {Uses(example)} (the CPU at 160 MHz)",
                "never commit", "not yet been tried on a real board",
                IsBle(example) ? "## With a phone: the checklist" : "## If something goes wrong",
            })
            {
                Assert.Contains(text, readme, StringComparison.Ordinal);
            }

            Assert.DoesNotContain("@", readme.Replace("@espressif", "", StringComparison.Ordinal), StringComparison.Ordinal);
            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.Contains($"-t {board}", program, StringComparison.Ordinal);
            if (IsBle(example))
            {
                // the radio's memory, which a board measures: ESP-IDF's free memory before and after BleSerial.Open
                Assert.Equal(2, Regex.Count(program, @"Memory\.SystemFree"));
                Assert.DoesNotContain("Wifi.", program, StringComparison.Ordinal);
                continue;
            }

            Assert.Contains("const string Network = \"your-network-name\";", program, StringComparison.Ordinal);
            Assert.Contains("const string Password = \"your-password\";", program, StringComparison.Ordinal);
            Assert.Equal(1, Regex.Count(program, @"Wifi\.Connect\(Network, Password, "));
        }

        // the bootloader where each chip's ROM looks for it
        Assert.Contains("the bootloader at `0x2000`", File.ReadAllText(Path.Combine(Repository.Examples, "esp32c5-wifi", "README.md")),
            StringComparison.Ordinal);
        Assert.Contains("the bootloader at `0x0`", File.ReadAllText(Path.Combine(Repository.Examples, "esp32c3-wifi", "README.md")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Name.dll -t board</c>, as each README's step 3
    /// says: the four images, the line that says it is an ESP-IDF app at 160 MHz, and the README's size that of this build
    /// within 5%.
    /// </summary>
    [EspIdfRiscvTheory]
    [RunsLong]
    [MemberData(nameof(Names))]
    public async Task Each_example_builds_through_the_CLI_as_an_ESP_IDF_app_at_160_MHz_as_its_README_says(string example)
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

        Assert.Contains($"{board}: an ESP-IDF 6.1.1 app, as the program uses {Uses(example)} (the CPU at 160 MHz)", lines);
        var size = Assert.Single(lines, line => line.StartsWith("ESP-IDF app ", StringComparison.Ordinal));
        output.WriteLine(size);
        var built = double.Parse(SizeLine().Match(size).Groups["app"].Value, CultureInfo.InvariantCulture);
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));
        // the Wi-Fi examples quote the build's line; the Bluetooth LE ones say "the app **428.2 KB** of its 1536 KB partition"
        var quoted = IsBle(example) ? BleSizeLine().Match(readme) : SizeLine().Match(readme);
        Assert.True(quoted.Success, "the README quotes no size of the app in its 1536 KB partition");
        var said = double.Parse(quoted.Groups["app"].Value, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB:\n{size}");
    }

    /// <summary>
    /// The Wi-Fi example as it is (its placeholder network: QEMU's MAC joins whatever the name), built for its board's
    /// test board with QEMU's OpenCores MAC and booted on the chip's machine: it prints what its README says, answers the
    /// keys typed on UART0 (s, d, c, c, x, then spaces, which it skips: QEMU's C6 and C5 UARTs interrupt at 16 bytes), then
    /// prints the status from the timer event every 10 s. QEMU runs on the PC's clock, as the S3's example test does
    /// (Esp32s3ExampleTests.Wifi.cs says why).
    /// </summary>
    [EspIdfRiscvTheory]
    [RunsLong]
    [InlineData("esp32c3")]
    [InlineData("esp32c6")]
    [InlineData("esp32c5")]
    public async Task The_Wi_Fi_example_joins_QEMUs_network_answers_its_keys_and_prints_its_status(string chip)
    {
        var example = $"{chip}-wifi";
        var source = File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
        var build = EspIdfRiscv.Build(source, Path.Combine(_scratch, "openeth"), chip, name: Project(example));

        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, chip, milliseconds: 60_000) with
        {
            IcountShift = null,
            Sends = [new QemuSend(0, "sdccx           "u8.ToArray(), 3_000)],
            Until = ["[20 s] IsConnected"],
        });

        Assert.True(run.Stop == QemuStop.Said, run.ToString());
        var name = chip switch { "esp32c3" => "ESP32-C3", "esp32c6" => "ESP32-C6", _ => "ESP32-C5" };
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf($"ChipSharp on an {name}: Wi-Fi", StringComparison.Ordinal);
        Assert.True(start >= 0, run.ToString());
        var printed = IdfLogLine().Replace(all[start..], "");
        output.WriteLine(printed);
        var lines = printed.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var keys = "Keys: c connects again, d disconnects, s prints the status";
        string[] expected =
        [
            $"ChipSharp on an {name}: Wi-Fi", keys,
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            "IsConnected True, Address 10.0.2.15",
            "Wifi.Disconnect: after #, IsConnected False, Address 0.0.0.0",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            keys, "",
        ];
        Assert.Equal(expected, lines.Where(line => !line.StartsWith('[')).Select(line => Milliseconds().Replace(line, "#")));
        var status = lines.Where(line => line.StartsWith('[')).ToList();
        Assert.Equal("[20 s] IsConnected True, Address 10.0.2.15", status[^1]);
        Assert.DoesNotContain("Guru Meditation", all, StringComparison.Ordinal);
    }

    // "ESP-IDF app 807.7 KB of its 1536 KB partition (52.6%): code ..."
    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition \(\d+\.\d%\): code \d+(\.\d)? KB and constants \d+(\.\d)? KB in flash, internal RAM \d+(\.\d)? KB of \d+(\.\d)? KB \(\d+\.\d%\)")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"the app \*\*(?<app>\d+(\.\d)?) KB\*\* of its 1536 KB partition")]
    private static partial Regex BleSizeLine();

    [GeneratedRegex(@"(\d+) ms")]
    private static partial Regex Milliseconds();

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] (\(\d+\) )?[\w.\-]+: [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();
}
