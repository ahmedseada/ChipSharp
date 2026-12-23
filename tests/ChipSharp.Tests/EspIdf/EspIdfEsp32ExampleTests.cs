using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The ESP32-DevKitC's ESP-IDF examples (wave 7): examples/esp32-wifi, the S3's Wi-Fi example with the ESP32's LED pin
/// (GPIO 23) and console (UART0, the board's USB-to-UART bridge), and examples/esp32-ble-serial, the S3's Bluetooth LE
/// example with the free memory before and after the radio starts, as the RISC-V chips' print it. Programs that use Wifi
/// or BleSerial, so <c>chipsharp build</c> builds them as ESP-IDF apps, which chipsim cannot run: their READMEs are the
/// owner's checklists for the first real join and the first phone (the ESP32's freestanding example test leaves them out
/// of its folder check, <see cref="Examples"/>). Each is built through the real CLI as its README says and keeps the
/// placeholder network; the Wi-Fi example is booted in Espressif's QEMU over its OpenCores Ethernet MAC, its keys typed on
/// UART0. QEMU has no Bluetooth: the Bluetooth LE example is built, not run (as EspIdfRiscvExampleTests does the RISC-V
/// chips').
/// </summary>
public sealed partial class EspIdfEsp32ExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The examples, which the ESP32's own example test (Esp32ExampleTests) leaves out of its folder check.</summary>
    public static IReadOnlyList<string> Examples { get; } = ["esp32-ble-serial", "esp32-wifi"];

    public static TheoryData<string> Names => [.. Examples];

    /// <summary>The board both build for.</summary>
    private const string Board = EspIdfEsp32.DevKitC;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static bool IsBle(string example) => example.EndsWith("-ble-serial", StringComparison.Ordinal);

    /// <summary>What a build of an example says it uses: wifi, or ble.</summary>
    private static string Uses(string example) => IsBle(example) ? "ble" : "wifi";

    /// <summary>The example's project name ("Esp32Wifi", "Esp32BleSerial").</summary>
    private static string Project(string example) => Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));

    /// <summary>
    /// Each README is the checklist: setup with --with-wifi and its check, the build and flash commands, the line that says
    /// the build is an ESP-IDF app, "never commit", that it has not yet been tried on a real board, and what to do when
    /// something goes wrong (Wi-Fi) or the phone's checklist (Bluetooth LE); no address of anyone's. The Wi-Fi program keeps
    /// the placeholder network and calls Wifi.Connect once; the Bluetooth LE one prints ESP-IDF's free memory before and
    /// after the radio starts and calls no Wifi. The Wi-Fi README says where the ESP32's ROM looks for the bootloader.
    /// </summary>
    [Fact]
    public void Each_examples_README_is_the_checklist_and_its_program_keeps_the_placeholders()
    {
        Assert.Equal(Examples, Directory.GetDirectories(Repository.Examples, "esp32-*").Select(folder => Path.GetFileName(folder))
            .Where(name => name.EndsWith("-wifi", StringComparison.Ordinal) || IsBle(name)).Order(StringComparer.Ordinal));
        foreach (var example in Examples)
        {
            var readme = Readme(example);
            foreach (var text in new[]
            {
                $"chipsharp setup -t {Board} --with-wifi", $"chipsharp setup -t {Board} --with-wifi --check",
                $@"chipsharp build bin\Release\net10.0\{Project(example)}.dll -t {Board}",
                $@"chipsharp flash bin\Release\net10.0\{Project(example)}.dll -t {Board}",
                $"{Board}: an ESP-IDF 6.1.1 app, as the program uses {Uses(example)} (the CPU at 160 MHz)",
                "never commit", "not yet been tried on a real board",
                IsBle(example) ? "## With a phone: the checklist" : "## If something goes wrong",
            })
            {
                Assert.Contains(text, readme, StringComparison.Ordinal);
            }

            Assert.DoesNotContain("@", readme.Replace("@espressif", "", StringComparison.Ordinal), StringComparison.Ordinal);
            var program = Program(example);
            Assert.Contains($"-t {Board}", program, StringComparison.Ordinal);
            if (IsBle(example))
            {
                Assert.Equal(2, Regex.Count(program, @"Memory\.SystemFree"));
                Assert.DoesNotContain("Wifi.", program, StringComparison.Ordinal);
                continue;
            }

            Assert.Contains("const string Network = \"your-network-name\";", program, StringComparison.Ordinal);
            Assert.Contains("const string Password = \"your-password\";", program, StringComparison.Ordinal);
            Assert.Equal(1, Regex.Count(program, @"Wifi\.Connect\(Network, Password, "));
        }

        Assert.Contains("the bootloader at `0x1000`", Readme("esp32-wifi"), StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Name.dll -t esp32-devkitc</c>, as each README says:
    /// the four images, the line that says it is an ESP-IDF app at 160 MHz, and the README's size that of this build
    /// within 5%.
    /// </summary>
    [EspIdfTheory]
    [RunsLong]
    [MemberData(nameof(Names))]
    public async Task Each_example_builds_through_the_CLI_as_an_ESP_IDF_app_at_160_MHz_as_its_README_says(string example)
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), _scratch);
        var folder = Path.Combine(_scratch, Board);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Board, "-o", folder);

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        foreach (var image in new[] { ".bin", ".bootloader.bin", ".partitions.bin", ".merged.bin" })
        {
            Assert.Contains(lines, line => line.EndsWith(Project(example) + image, StringComparison.Ordinal) && File.Exists(line));
        }

        Assert.Contains($"{Board}: an ESP-IDF 6.1.1 app, as the program uses {Uses(example)} (the CPU at 160 MHz)", lines);
        var size = Assert.Single(lines, line => line.StartsWith("ESP-IDF app ", StringComparison.Ordinal));
        output.WriteLine(size);
        var match = SizeLine().Match(size);
        Assert.True(match.Success, size);
        var built = double.Parse(match.Groups["app"].Value, CultureInfo.InvariantCulture);

        // the Wi-Fi README quotes the build's line; the Bluetooth LE one says "the app **392.6 KB** of its 1536 KB partition"
        var quoted = IsBle(example) ? BleSizeLine().Match(Readme(example)) : SizeLine().Match(Readme(example));
        Assert.True(quoted.Success, "the README quotes no size of the app in its 1536 KB partition");
        var said = double.Parse(quoted.Groups["app"].Value, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB:\n{size}");
    }

    /// <summary>
    /// The Wi-Fi example as it is (its placeholder network: QEMU's MAC joins whatever the name), built for the DevKitC's
    /// test board with QEMU's OpenCores MAC (esp32-devkitc-openeth, as its README's QEMU section makes it) and booted on
    /// QEMU's esp32 machine with <c>-nic user,model=open_eth</c>: it prints what its README says (the join, true, slirp's
    /// 10.0.2.15), answers the keys typed on UART0 (s the status, d a disconnect, c a join, c again while connected: a
    /// Connect twice, x the list of keys), then prints the status from the timer event every 10 s, and never fails. QEMU
    /// runs on the PC's clock, as the S3's example test does (Esp32s3ExampleTests.Wifi.cs says why).
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public async Task The_Wi_Fi_example_joins_QEMUs_network_answers_its_keys_and_prints_its_status()
    {
        var build = EspIdfEsp32.Build(Program("esp32-wifi"), Path.Combine(_scratch, "openeth"), Board, "openeth", Project("esp32-wifi"));

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: true, milliseconds: 60_000) with
        {
            IcountShift = null,
            Sends = [new QemuSend(0, "sdccx"u8.ToArray(), 3_000)],
            Until = ["[20 s] IsConnected"],
        });

        Assert.True(run.Stop == QemuStop.Said, run.ToString());
        Assert.Equal($"{Board}-openeth: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)", build.BuildLine);
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("ChipSharp on an ESP32: Wi-Fi", StringComparison.Ordinal);
        Assert.True(start >= 0, run.ToString());
        var printed = IdfLogLine().Replace(all[start..], "");
        output.WriteLine(printed);
        var lines = printed.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var keys = "Keys: c connects again, d disconnects, s prints the status";
        string[] expected =
        [
            "ChipSharp on an ESP32: Wi-Fi", keys,
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            "IsConnected True, Address 10.0.2.15",
            "Wifi.Disconnect: after #, IsConnected False, Address 0.0.0.0",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", "Wifi.Address: 10.0.2.15",
            keys, "",
        ];
        Assert.Equal(expected, lines.Where(line => !line.StartsWith('[')).Select(line => Milliseconds().Replace(line, "#")));

        // each Connect over slirp's DHCP takes about a second: well within its 30 s; the status lines every 10 s while Main
        // waits for a key, the one at 20 s connected again
        Assert.All(lines.Where(line => line.StartsWith("Wifi.Connect: True after ", StringComparison.Ordinal)),
            line => Assert.InRange(long.Parse(Milliseconds().Match(line).Groups[1].Value, CultureInfo.InvariantCulture), 0, 10_000));
        var status = lines.Where(line => line.StartsWith('[')).ToList();
        Assert.All(status, line => Assert.Matches(StatusLine(), line));
        Assert.Equal("[20 s] IsConnected True, Address 10.0.2.15", status[^1]);
        Assert.DoesNotContain("Guru Meditation", all, StringComparison.Ordinal);
    }

    // "ESP-IDF app 762.5 KB of its 1536 KB partition (49.6%): code 559.7 KB and constants 99.5 KB in flash, internal RAM
    // 138.6 KB of 304.5 KB (45.5%) ..."
    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition \(\d+\.\d%\): code \d+(\.\d)? KB and constants \d+(\.\d)? KB in flash, internal RAM \d+(\.\d)? KB of \d+(\.\d)? KB \(\d+\.\d%\)")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"the app \*\*(?<app>\d+(\.\d)?) KB\*\* of its 1536 KB partition")]
    private static partial Regex BleSizeLine();

    [GeneratedRegex(@"^\[\d+ s\] IsConnected (True|False), Address \d+\.\d+\.\d+\.\d+$")]
    private static partial Regex StatusLine();

    // a time in milliseconds, as the example prints it ("after 1043 ms")
    [GeneratedRegex(@"(\d+) ms")]
    private static partial Regex Milliseconds();

    // an ESP-IDF log line, colours and all, with its line end (open_eth's "mac filter not supported" at each start and stop)
    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] (\(\d+\) )?[\w.\-]+: [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();
}
