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
/// examples/esp32c6-thread-button, Thread's example on the ESP32-C6: its README is the owner's checklist for two boards and says
/// what the build says; its program has no credentials and no pin but the board's; it builds through the real CLI; and on
/// QEMU's ESP32-C6, with the radio's start left out (<see cref="EspIdfThreadQemuTests.WithoutPhy"/>), its keys make a network,
/// print its credentials, forget it, refuse a wrong line and take the right one again.
/// </summary>
public sealed partial class EspIdfThreadExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The example, which the chip's own example tests (Esp32c6ExampleTests) leave out: an ESP-IDF app.</summary>
    public const string Example = "esp32c6-thread-button";

    private const string Board = "esp32c6-supermini";

    private static readonly string Folder = Path.Combine(Repository.Examples, Example);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_README_is_the_checklist_and_neither_it_nor_the_program_has_credentials_or_hex()
    {
        var readme = File.ReadAllText(Path.Combine(Folder, "README.md"));
        var program = File.ReadAllText(Path.Combine(Folder, "Program.cs"));

        Assert.All((string[])
        [
            $"chipsharp setup -t {Board} --with-wifi", $@"chipsharp build bin\Release\net10.0\Esp32c6ThreadButton.dll -t {Board}",
            $@"chipsharp flash bin\Release\net10.0\Esp32c6ThreadButton.dll -t {Board}", "not yet been tried on a real board",
            $"{Board}: an ESP-IDF 6.1.1 app, as the program uses thread (the CPU at 160 MHz)", "## With two boards: the checklist",
            "Never commit", "The flash is not encrypted", "any board in the network can switch the LEDs",
        ], text => Assert.Contains(text, readme, StringComparison.Ordinal));
        Assert.Contains("const int Led = 15, Button = 9;", program, StringComparison.Ordinal);
        foreach (var text in (string[])[readme, program])
        {
            Assert.DoesNotMatch(@"\b0x[0-9A-Fa-f]", text);
            Assert.DoesNotMatch(@"[0-9A-Fa-f]{20}", text);          // a network's credentials
        }
    }

    [EspIdfRiscvFact]
    [RunsLong]
    public async Task The_example_builds_through_the_CLI_with_the_size_its_README_says()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(Example), _scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Board, "-o", Path.Combine(_scratch, Board));

        Assert.True(exitCode == 0, error);
        output.WriteLine(printed);
        Assert.Contains($"{Board}: an ESP-IDF 6.1.1 app, as the program uses thread (the CPU at 160 MHz)", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("warning", printed + error, StringComparison.Ordinal);
        double Size(string text) => double.Parse(SizeLine().Match(text).Groups["app"].Value, CultureInfo.InvariantCulture);
        var (said, built) = (Size(File.ReadAllText(Path.Combine(Folder, "README.md"))), Size(printed));
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB");
    }

    [EspIdfRiscvFact]
    [RunsLong]
    public async Task The_example_makes_a_network_hands_out_its_credentials_and_forgets_it_on_QEMUs_C6()
    {
        var build = EspIdfRiscv.Build(File.ReadAllText(Path.Combine(Folder, "Program.cs")), Path.Combine(_scratch, "qemu"),
            "esp32c6", network: "wifi", name: "Esp32c6ThreadButton");
        var options = EspIdfRiscv.Options(build, "esp32c6", nic: false, milliseconds: 60_000) with { IcountShift = null };

        // the board keeps the first run's network in its flash: the second run finds it, forgets it, and is given it again
        // (the spaces, which the program skips: QEMU's UART of this chip interrupts at 16 bytes). QEMU runs on the PC's clock,
        // as the Wi-Fi example's test does: the program's loop never sleeps
        var one = await RunAsync(options with
        {
            Flash = EspIdfThreadQemuTests.WithoutPhy(build, _scratch), Folder = Path.Combine(_scratch, "run1"),
            Sends = [new QemuSend(0, "snei                            "u8.ToArray(), 3_000)],
            Until = ["Paste the credentials and press Enter\r\n", "Paste the credentials and press Enter\n"],
        });
        var credentials = one[one.IndexOf("Whoever has this line is in the network:") + 1];
        var two = await RunAsync(options with
        {
            Flash = Path.Combine(_scratch, "run1", "flash.bin"), Folder = Path.Combine(_scratch, "run2"),
            Sends = [new QemuSend(0, Encoding.ASCII.GetBytes($"efs i12\ni{credentials}\nn" + new string(' ', 32)), 17_000)],
            Until = ["AlreadyHasNetwork\r\nLeader, fd", "AlreadyHasNetwork\nLeader, fd"],
        });

        const string keys = "Keys: n makes a network, i takes a network's credentials, e prints them, f forgets the network, s prints the status";
        Assert.Matches("^[0-9A-Fa-f]{100,508}$", credentials);
        Assert.Equal(["ChipSharp on an ESP32-C6: Thread", keys, "This board has no network yet", "Off, ::",
            "ThreadNetwork.Create: a few seconds", "ThreadNetwork.Create: True, None", "Leader, (address)",
            "Whoever has this line is in the network:", credentials, "Paste the credentials and press Enter"], one.Select(Address));
        Assert.Equal(["ChipSharp on an ESP32-C6: Thread", keys, "ThreadNetwork.Join: at most a minute",
            "ThreadNetwork.Join: True, None", "Leader, (address)", "Whoever has this line is in the network:", credentials,
            "Forgotten: n or i gives this board a network again", "Off, ::", "Paste the credentials and press Enter",
            "ThreadNetwork.Import: BadCredentials", "Paste the credentials and press Enter", "ThreadNetwork.Join: at most a minute",
            "ThreadNetwork.Join: True, None", "Leader, (address)", "ThreadNetwork.Create: a few seconds",
            "ThreadNetwork.Create: False, AlreadyHasNetwork", "Leader, (address)"], two.Select(Address));
    }

    /// <summary>
    /// Runs the program, which never ends, until it says what <paramref name="options"/> wait for, and returns its lines:
    /// ESP-IDF's own left out, and those of the button, whose pin QEMU gives no level.
    /// </summary>
    private async Task<List<string>> RunAsync(QemuOptions options)
    {
        var run = await EspQemu.RunAsync(options);
        output.WriteLine(run.ToString());
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("ChipSharp on an ESP32-C6: Thread", StringComparison.Ordinal);
        Assert.True(start >= 0 && run.Stop == QemuStop.Said, run.ToString());
        return [.. all[start..].Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0
            && !line.StartsWith("Not sent: ", StringComparison.Ordinal) && !IdfLogLine().IsMatch(line))];
    }

    /// <summary>A status line without the board's address, which every network makes anew.</summary>
    private static string Address(string line) => MeshAddress().Replace(line, "(address)");

    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition")]
    private static partial Regex SizeLine();

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) ")]
    private static partial Regex IdfLogLine();

    [GeneratedRegex(@"\bfd[0-9a-f:]*$")]
    private static partial Regex MeshAddress();
}
