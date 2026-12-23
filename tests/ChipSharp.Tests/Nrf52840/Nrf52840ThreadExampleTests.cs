using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Renode;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// examples/nrf52840-thread-button, Thread's example on the nRF52840 SuperMini: its README is the owner's checklist for two
/// boards and says what the build says; its program has no credentials; it builds through the real CLI for both of the board's
/// consoles; and in Renode its keys make a network, print its credentials, refuse a wrong line and forget the network.
/// </summary>
public sealed partial class Nrf52840ThreadExampleTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The example, which the board's own example tests (Nrf52840ExampleTests) do not build: it needs OpenThread's sources.</summary>
    public const string Example = "nrf52840-thread-button";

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
            "chipsharp setup -t nrf52840-supermini-usb", @"chipsharp build bin\Release\net10.0\Nrf52840ThreadButton.dll -t nrf52840-supermini-usb",
            @"chipsharp flash bin\Release\net10.0\Nrf52840ThreadButton.dll -t nrf52840-supermini-usb", "not yet tried on a real board",
            "## With two boards: the checklist", "Never commit", "The flash is not encrypted", "any board in the network can switch the LEDs",
            nameof(The_example_makes_a_network_hands_out_its_credentials_and_forgets_it_in_Renode),
        ], text => Assert.Contains(text, readme, StringComparison.Ordinal));
        Assert.Contains("const int Led = 15, Button = 22;", program, StringComparison.Ordinal);
        foreach (var text in (string[])[readme, program])
        {
            Assert.DoesNotMatch(@"\b0x[0-9A-Fa-f]", text);
            Assert.DoesNotMatch(@"[0-9A-Fa-f]{20}", text);          // a network's credentials
        }
    }

    [ThreadSourcesFact]
    [RunsLong]
    public async Task The_example_builds_through_the_CLI_for_both_consoles_with_the_sizes_its_README_says()
    {
        var readme = File.ReadAllText(Path.Combine(Folder, "README.md"));
        var usb = await Nrf52840ExampleTests.BuildAsync(Example, _scratch, target: "nrf52840-supermini-usb");
        var uart = await Nrf52840ExampleTests.BuildAsync(Example, _scratch);
        output.WriteLine($"{usb}\n{uart}");

        void Near(string said, double built) => Assert.InRange(double.Parse(said, CultureInfo.InvariantCulture) * 1024, built * 0.95, built * 1.05);
        Near(UsbSize().Match(readme).Groups["flash"].Value, usb.Flash);
        Near(UartSize().Match(readme).Groups["flash"].Value, uart.Flash);
    }

    [ThreadRenodeFact]
    [RunsLong]
    public async Task The_example_makes_a_network_hands_out_its_credentials_and_forgets_it_in_Renode()
    {
        const int button = 22;
        var built = await Nrf52840ExampleTests.BuildAsync(Example, _scratch, keepElf: true);
        var folder = Path.Combine(_scratch, "renode");
        static RenodeSend Type(string keys, double at) => new(0, Encoding.ASCII.GetBytes(keys), at);

        // the button is held for a tenth of a second, twice: alone in no network, then as the network's leader
        var run = await RenodeRun.RunAsync(new RenodeOptions(Nrf52840ThreadRenodeTests.Machine(folder), built.Elf!, 16_000)
        {
            Inputs = [new(button, false, 200), new(button, true, 300), new(button, false, 11_000), new(button, true, 11_100)],
            Sends = [Type("s", 500), Type("i", 700), Type("wrong\r", 800), Type("n", 1_000), Type("e", 12_000), Type("n", 12_500),
                Type("f", 13_000), Type("s", 14_500), Type("?", 15_000)],
            Commands = ["emulation CreateIEEE802_15_4Medium \"air\"", "connector Connect sysbus.radio air", "cpu PerformanceInMips 64"],
        }, folder);
        var lines = run.Text().Split("\r\n").Select(line => Address().Replace(line, "${state}, (address)")).ToList();
        output.WriteLine(string.Join('\n', lines.Select(line => Credentials().Replace(line, "(credentials)"))));

        const string keys = "Keys: n makes a network, i takes a network's credentials, e prints them, f forgets the network, s prints the status";
        Assert.Equal(["ChipSharp on an nRF52840: Thread", keys, "This board has no network yet", "Not sent: NotConnected", "Off, ::",
            "Paste the credentials and press Enter", "ThreadNetwork.Import: BadCredentials", "ThreadNetwork.Create: a few seconds",
            "ThreadNetwork.Create: True, None", "Leader, (address)", "Whoever has this line is in the network:", "(credentials)",
            "ThreadNetwork.Create: a few seconds", "ThreadNetwork.Create: False, AlreadyHasNetwork", "Leader, (address)",
            "Forgotten: n or i gives this board a network again", "Off, ::", keys, ""],
            lines.Select(line => Credentials().Replace(line, "(credentials)")));

        // the LED changed at each press, with a network and without
        Assert.Equal(["low", "high", "low"], run.Pins.Where(pin => pin.Pin == 15 && pin.State is ("low" or "high"))
            .Select(pin => pin.State));
    }

    [GeneratedRegex(@"nrf52840-supermini-usb: built with OpenThread as a router, as the program uses ThreadNetwork\r?\nflash (?<flash>\d+\.\d) KB")]
    private static partial Regex UsbSize();

    [GeneratedRegex(@"with `-t nrf52840-supermini` (?<flash>\d+\.\d) KB")]
    private static partial Regex UartSize();

    [GeneratedRegex("^(?<state>[A-Z][a-z]+), fd[0-9a-f]{0,2}:[0-9a-f:]+$")]
    private static partial Regex Address();

    [GeneratedRegex("[0-9A-Fa-f]{40,}")]
    private static partial Regex Credentials();
}
