using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.EspIdf;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// examples/esp32s3-wifi, the first Wi-Fi example and the owner's checklist for the first real join on the
/// ESP32-S3-DevKitC-1 (Wi-Fi wave 3; the wave-1 handoff of 2026-12-20, section 11): a program that uses Wifi, so
/// <c>chipsharp build -t esp32s3-devkitc</c> builds it as an ESP-IDF app (docs/targets/esp-idf.md), which chipsim cannot
/// run. Its README is the checklist, not the other examples' chipsim and Wokwi page (<see cref="WifiExample"/> is left out
/// of their folder check): it is built through the real CLI as the README says, and booted in Espressif's QEMU over its
/// OpenCores Ethernet MAC (QEMU has no radio: the Wi-Fi study, 2.8), its keys typed on UART0.
/// </summary>
public sealed partial class Esp32s3ExampleTests
{
    /// <summary>The Wi-Fi example's folder: an ESP-IDF app, with no chipsim command, no ROM-direct image and no circuit.</summary>
    private const string WifiExample = "esp32s3-wifi";

    /// <summary>The address QEMU's user networking gives its guest by DHCP (EspIdfWifiQemuTests' SlirpAddress).</summary>
    private const string SlirpAddress = "10.0.2.15";

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc</c>, as the
    /// README's step 3 says: the four images, the line that says it is an ESP-IDF app at 160 MHz, ESP-IDF's sizes within
    /// the wave-1 budget (850 KB at ESP-IDF's defaults: the handoff, 9), and the README's figure that of this build.
    /// </summary>
    [EspIdfFact]
    public async Task The_Wi_Fi_example_builds_through_the_CLI_as_an_ESP_IDF_app_at_160_MHz_as_its_README_says()
    {
        var project = ExampleProjects.Project(WifiExample);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var folder = Path.Combine(_scratch, Board.Target);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Board.Target, "-o", folder);

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        foreach (var image in new[] { ".bin", ".bootloader.bin", ".partitions.bin", ".merged.bin" })
        {
            Assert.Contains(lines, line => line.EndsWith("Esp32s3Wifi" + image, StringComparison.Ordinal) && File.Exists(line));
        }

        Assert.Contains("esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)", lines);
        var size = Assert.Single(lines, line => line.StartsWith("ESP-IDF app ", StringComparison.Ordinal));
        output.WriteLine(size);
        var match = SizeLine().Match(size);
        Assert.True(match.Success, size);
        var app = new FileInfo(Path.Combine(folder, "Esp32s3Wifi.bin")).Length;
        Assert.True(app <= 850 * 1024, $"the app image is {app:N0} bytes, over 850 KB");

        // the README quotes the build's line; its app's size within 5% of this build's (the runtime grows with wave 2)
        var readme = XtensaExamples.Readme(WifiExample);
        var quoted = SizeLine().Match(readme);
        Assert.True(quoted.Success, "the README quotes no 'ESP-IDF app ... KB of its 1536 KB partition' line");
        var built = double.Parse(match.Groups["app"].Value, CultureInfo.InvariantCulture);
        var said = double.Parse(quoted.Groups["app"].Value, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB:\n{size}");
    }

    /// <summary>
    /// The example as it is (its placeholder network: QEMU's MAC joins whatever the name), built for a board that inherits
    /// the DevKitC-1 with QEMU's OpenCores MAC as its network and booted with <c>-nic user,model=open_eth</c>: it prints
    /// what its README says (the join, true, slirp's 10.0.2.15, how long it took), answers the keys typed on UART0 (s the
    /// status, d a disconnect, c a join, c again while connected: a Connect twice, another key the list of keys), then
    /// prints the status from the timer event every 10 s, and never fails.
    /// <para>
    /// QEMU runs without -icount here, its clock the PC's (as the Wi-Fi prototype ran: the handoff, 13): with -icount its
    /// clock skips ahead while both CPUs sleep, but its limits and the keys' times count instructions
    /// (QemuOptions.IcountShift), so this program, asleep in Console.Read but for its timer event, saw hundreds of its
    /// seconds go by before a key came. The keys are typed at once, 3 s after the start: they wait in UART0's receive
    /// FIFO for Main's Console.Read, so they come in their order whatever QEMU's pace, and the run ends when the status
    /// line at 20 s has come (the keys long done by then).
    /// </para>
    /// </summary>
    [EspIdfFact]
    public async Task The_Wi_Fi_example_joins_QEMUs_network_answers_its_keys_and_prints_its_status()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(WifiExample), _scratch);
        var build = EspIdfTestBuild.BuildDll(dll, Path.Combine(_scratch, "openeth"));

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: true, milliseconds: 60_000) with
        {
            IcountShift = null,
            Sends = [new QemuSend(0, "sdccx"u8.ToArray(), 3_000)],
            Until = ["[20 s] IsConnected"],
        });

        Assert.True(run.Stop == QemuStop.Said, run.ToString());
        var printed = Printed(run);
        output.WriteLine(printed);
        var lines = printed.Split("\r\n");
        var keys = "Keys: c connects again, d disconnects, s prints the status";

        // Main's lines, in their order (the status lines left out: the one at 10 s comes or not, by when the joins end)
        var main = lines.Where(line => !line.StartsWith('[')).ToList();
        string[] expected =
        [
            "ChipSharp on an ESP32-S3: Wi-Fi", keys,
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", $"Wifi.Address: {SlirpAddress}",
            $"IsConnected True, Address {SlirpAddress}",
            "Wifi.Disconnect: after #, IsConnected False, Address 0.0.0.0",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", $"Wifi.Address: {SlirpAddress}",
            "Wifi.Connect: joining, at most 30 s", "Wifi.Connect: True after #", $"Wifi.Address: {SlirpAddress}",
            keys, "",
        ];
        Assert.Equal(expected, main.Select(line => Milliseconds().Replace(line, "#")));

        // each Connect over slirp's DHCP takes about a second (the Wi-Fi study, 2.8): well within its 30 s
        Assert.All(main.Where(line => line.StartsWith("Wifi.Connect: True after ", StringComparison.Ordinal)),
            line => Assert.InRange(long.Parse(Milliseconds().Match(line).Groups[1].Value, CultureInfo.InvariantCulture), 0, 10_000));

        // the status lines from the timer event, every 10 s while Main waits for a key: the one at 20 s connected again
        var status = lines.Where(line => line.StartsWith('[')).ToList();
        Assert.All(status, line => Assert.Matches(StatusLine(), line));
        Assert.Equal($"[20 s] IsConnected True, Address {SlirpAddress}", status[^1]);
        Assert.DoesNotContain("Guru Meditation", Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]), StringComparison.Ordinal);
    }

    /// <summary>
    /// The README is the owner's checklist (the handoff's section 11, made exact): setup with --with-wifi and its check,
    /// the two constants, the build, the UART port and the flash with its three files, the monitor at 115200, the tries
    /// one at a time, the log sent back, what to check when something goes wrong, and IWifi. The program's constants are
    /// the placeholders: a real network's name or password is never committed.
    /// </summary>
    [Fact]
    public void The_Wi_Fi_examples_README_is_the_checklist_and_its_program_keeps_the_placeholders()
    {
        var readme = XtensaExamples.Readme(WifiExample);
        foreach (var text in new[]
        {
            "chipsharp setup -t esp32s3-devkitc --with-wifi", "chipsharp setup -t esp32s3-devkitc --with-wifi --check",
            @"chipsharp build bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc",
            @"chipsharp flash bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc --port COM",
            "esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)",
            "0x0", "0x8000", "0x10000", "115200", "CP2102N", "2.4 GHz", "## If something goes wrong", "IWifi", "WifiRadio",
            "EspAtCore", "never commit",
        })
        {
            Assert.Contains(text, readme, StringComparison.Ordinal);
        }

        var program = XtensaExamples.Program(WifiExample);
        Assert.Contains("const string Network = \"your-network-name\";", program, StringComparison.Ordinal);
        Assert.Contains("const string Password = \"your-password\";", program, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(program, @"Wifi\.Connect\(Network, Password, "));
    }

    /// <summary>
    /// What the program printed on UART0 (the boot's and the program's together: where an ESP-IDF image's program starts
    /// is the QEMU helper's to say), from its first line on, without ESP-IDF's own log lines (open_eth's "mac filter not
    /// supported" at each start and stop: EspIdfWifiQemuTests).
    /// </summary>
    private static string Printed(QemuRun run)
    {
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("ChipSharp on an ESP32-S3: Wi-Fi", StringComparison.Ordinal);
        Assert.True(start >= 0, $"the program's first line is not on UART0:\n{run}");
        return IdfLogLine().Replace(all[start..], "");
    }

    // "ESP-IDF app 764.4 KB of its 1536 KB partition (49.8%): code ... in flash, internal RAM ... of 349.8 KB (...)": the app's
    // partition is 1.5 MB since Wi-Fi wave 2's E3 (8128 KB, the rest of the flash, before)
    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition \(\d+\.\d%\): code \d+(\.\d)? KB and constants \d+(\.\d)? KB in flash, internal RAM \d+(\.\d)? KB of 349\.8 KB \(\d+\.\d%\)")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"^\[\d+ s\] IsConnected (True|False), Address \d+\.\d+\.\d+\.\d+$")]
    private static partial Regex StatusLine();

    // a time in milliseconds, as the example prints it ("after 1043 ms")
    [GeneratedRegex(@"(\d+) ms")]
    private static partial Regex Milliseconds();

    // an ESP-IDF log line, colours and all, with its line end: esp_log's "L (time) tag: text", or its DRAM log's
    // "L tag: text" from an interrupt (open_eth's "W opencores.emac: RX frame dropped (0x14)")
    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] (\(\d+\) )?[\w.\-]+: [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();
}
