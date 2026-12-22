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
/// examples/esp32c6-zigbee-light, Zigbee's example on the ESP32-C6: its README is the owner's checklist for a board and a
/// coordinator and says what the build says; its program has no code and no pin but the board's; it builds through the real CLI;
/// and on QEMU's ESP32-C6, with the radio's start left out (<see cref="EspIdfThreadQemuTests.WithoutPhy"/>), its keys print a
/// code in the form of a label's, stop the joining, and say how the board stands.
/// </summary>
public sealed partial class EspIdfZigbeeExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The example, which the chip's own example tests (Esp32c6ExampleTests) leave out: an ESP-IDF app.</summary>
    public const string Example = "esp32c6-zigbee-light";

    private const string Board = "esp32c6-supermini";

    private static readonly string Folder = Path.Combine(Repository.Examples, Example);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_README_is_the_checklist_and_neither_it_nor_the_program_has_a_code_or_hex()
    {
        var readme = File.ReadAllText(Path.Combine(Folder, "README.md"));
        var program = File.ReadAllText(Path.Combine(Folder, "Program.cs"));

        Assert.All((string[])
        [
            $"chipsharp setup -t {Board} --with-wifi", $@"chipsharp build bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t {Board}",
            $@"chipsharp flash bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t {Board}", "not yet been tried on a real board",
            $"{Board}: an ESP-IDF 6.1.1 app, as the program uses zigbee (the CPU at 160 MHz)",
            "## With a board and a coordinator: the checklist", "The flash is not encrypted",
        ], text => Assert.Contains(text, readme, StringComparison.Ordinal));
        Assert.Contains("const int Led = 15, Button = 9;", program, StringComparison.Ordinal);
        foreach (var text in (string[])[readme, program])
        {
            Assert.DoesNotMatch(@"\b0x[0-9A-Fa-f]", text);
            Assert.DoesNotMatch(@"[0-9A-Fa-f]{16}", text);          // an install code, or a board's address
        }
    }

    [EspIdfZigbeeFact]
    [RunsLong]
    public async Task The_example_builds_through_the_CLI_with_the_size_its_README_says()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(Example), _scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Board, "-o", Path.Combine(_scratch, Board));

        Assert.True(exitCode == 0, error);
        output.WriteLine(printed);
        Assert.Contains($"{Board}: an ESP-IDF 6.1.1 app, as the program uses zigbee (the CPU at 160 MHz)", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("warning", printed + error, StringComparison.Ordinal);
        double Size(string text) => double.Parse(SizeLine().Match(text).Groups["app"].Value, CultureInfo.InvariantCulture);
        var (said, built) = (Size(File.ReadAllText(Path.Combine(Folder, "README.md"))), Size(printed));
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB");
    }

    [EspIdfZigbeeFact]
    [RunsLong]
    public async Task The_example_prints_a_new_code_for_the_network_and_a_key_stops_the_joining_on_QEMUs_C6()
    {
        var build = EspIdfRiscv.Build(File.ReadAllText(Path.Combine(Folder, "Program.cs")), Path.Combine(_scratch, "qemu"),
            "esp32c6", network: "wifi", name: "Esp32c6ZigbeeLight");

        // c tries a code for a minute, and the key typed meanwhile stops it there; then f (the spaces, which the program skips:
        // QEMU's UART of this chip interrupts at 16 bytes). The times are of instructions, which a board that waits for its
        // network has none of: the f comes after that minute. The code is no secret: QEMU has no random numbers of this chip
        var run = await EspQemu.RunAsync(EspIdfRiscv.Options(build, "esp32c6", nic: false, milliseconds: 90_000) with
        {
            Flash = EspIdfThreadQemuTests.WithoutPhy(build, _scratch),
            Sends = [new QemuSend(0, "s              cs              "u8.ToArray(), 1_000),
                new QemuSend(0, "f               "u8.ToArray(), 2_000)],
            Until = ["Forgotten: c or o gives this board a network again\r\n", "Forgotten: c or o gives this board a network again\n"],
        });
        output.WriteLine(run.ToString());

        const string keys = "Keys: c joins a network with a new code, o joins an open network, f forgets the network, s prints the status";
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("ChipSharp on an ESP32-C6: a Zigbee light", StringComparison.Ordinal);
        Assert.True(start >= 0 && run.Stop == QemuStop.Said, run.ToString());

        // ESP-IDF's own lines left out, and those of the button, whose pin QEMU gives no level
        var lines = all[start..].Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0
            && !line.StartsWith("Not reported: ", StringComparison.Ordinal) && !IdfLogLine().IsMatch(line)).ToList();
        Assert.Equal(["ChipSharp on an ESP32-C6: a Zigbee light", keys, "This board has no network yet", "Off, (address)",
            "Enter this line where the network is run, and open the network. A key stops:", "(label)",
            "Zigbee.JoinWithCode: Timeout", "Off, (address)", "Forgotten: c or o gives this board a network again"],
            lines.Select(line => Label().Replace(Address().Replace(line, "(address)"), "(label)")));
    }

    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) ")]
    private static partial Regex IdfLogLine();

    [GeneratedRegex(@"\b([0-9a-f]{2}:){7}[0-9a-f]{2}$")]
    private static partial Regex Address();

    /// <summary>What a device's label says to ZHA and Zigbee2MQTT: the address, 16 digits, and the install code, 36.</summary>
    [GeneratedRegex(@"^Z:[0-9a-fA-F]{16}\$I:[0-9a-fA-F]{36}$")]
    private static partial Regex Label();
}
