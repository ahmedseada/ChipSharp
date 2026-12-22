using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// examples/pico-sd-log, a reading appended to LOG.TXT on an SD card once a second (SdCard and Fat). No simulator here
/// has an SD card, so it is proven by its wiring and its builds: the program's pins, its README's wiring table and its
/// Wokwi circuit (a wokwi-microsd-card, not tried in Wokwi) are the SD card wiring
/// docs/components/sd-card-fat.md, "SD card", gives the Pico (<see cref="SdCardPrograms.Pico"/>); it builds as its
/// README says, to the size it gives; in rp2040js with no card it says so after Open's bound and blinks fast; and the
/// same program on the Uno's and the CH32V003's SPI pins does not fit, by what its README's table says.
/// </summary>
public sealed partial class SdLogExampleTests : IDisposable
{
    private const string Example = "pico-sd-log";

    /// <summary>The pins of Wokwi's microSD card (wokwi-elements' microsd-card-element.ts, Wokwi's docs).</summary>
    private static readonly string[] CardPins = ["CD", "DO", "GND", "SCK", "VCC", "DI", "CS"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_program_its_READMEs_wiring_and_its_circuit_are_the_SD_card_wiring_of_the_Pico()
    {
        var wiring = SdCardPrograms.Pico;
        var program = Text("Program.cs");
        Assert.Contains($"new SdCard(bus: {wiring.Bus}, sck: {wiring.Sck}, tx: {wiring.Tx}, rx: {wiring.Rx}, chipSelect: {wiring.ChipSelect})",
            program, StringComparison.Ordinal);
        Assert.Contains("const int Knob = 26;", program, StringComparison.Ordinal);
        Assert.Contains("const int Led = 25;", program, StringComparison.Ordinal);
        Assert.Contains("disk.Append(\"LOG.TXT\", out var log)", program, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);

        // the README's table: each Pico pin to the card's or the knob's
        var table = WiringTable();
        Assert.Contains("SCK", table[$"GP{wiring.Sck}"], StringComparison.Ordinal);
        Assert.Contains("DI", table[$"GP{wiring.Tx}"], StringComparison.Ordinal);
        Assert.Contains("DO", table[$"GP{wiring.Rx}"], StringComparison.Ordinal);
        Assert.Contains("CS", table[$"GP{wiring.ChipSelect}"], StringComparison.Ordinal);
        Assert.Contains("wiper", table["GP26"], StringComparison.Ordinal);
        Assert.Contains("VCC", table["3V3"], StringComparison.Ordinal);
        Assert.Contains("GND", table["GND"], StringComparison.Ordinal);
        Assert.Contains("RX", table["GP0"], StringComparison.Ordinal);

        // the circuit: the Pico, the card and the knob, wired as the table says
        var diagram = JsonNode.Parse(Text("diagram.json"))!;
        Assert.Equal(["wokwi-pi-pico", "wokwi-microsd-card", "wokwi-potentiometer"],
            diagram["parts"]!.AsArray().Select(part => part!["type"]!.GetValue<string>()));
        Assert.Equal(["pico", "sd1", "knob"], diagram["parts"]!.AsArray().Select(part => part!["id"]!.GetValue<string>()));
        var wires = diagram["connections"]!.AsArray()
            .Select(wire => (From: wire![0]!.GetValue<string>(), To: wire[1]!.GetValue<string>())).ToList();
        bool Joined(string a, string b) => wires.Contains((a, b)) || wires.Contains((b, a));
        Assert.True(Joined("sd1:SCK", $"pico:GP{wiring.Sck}"));
        Assert.True(Joined("sd1:DI", $"pico:GP{wiring.Tx}"));
        Assert.True(Joined("sd1:DO", $"pico:GP{wiring.Rx}"));
        Assert.True(Joined("sd1:CS", $"pico:GP{wiring.ChipSelect}"));
        Assert.True(Joined("sd1:VCC", "pico:3V3"));
        Assert.Single(wires, wire => wire.From == "sd1:GND" && wire.To.StartsWith("pico:GND.", StringComparison.Ordinal));
        Assert.True(Joined("knob:SIG", "pico:GP26") && Joined("knob:VCC", "pico:3V3"));
        Assert.Single(wires, wire => wire.To == "knob:GND" && wire.From.StartsWith("pico:GND.", StringComparison.Ordinal));
        Assert.True(Joined("pico:GP0", "$serialMonitor:RX"));
        // the card's pins by their names, its card detect (always open in Wokwi) on nothing
        var card = wires.SelectMany(wire => new[] { wire.From, wire.To }).Where(end => end.StartsWith("sd1:", StringComparison.Ordinal))
            .Select(end => end[4..]).ToList();
        Assert.Subset(CardPins.ToHashSet(), card.ToHashSet());
        Assert.Equal(["CS", "DI", "DO", "GND", "SCK", "VCC"], card.Order(StringComparer.Ordinal));

        var readme = Text("README.md");
        Assert.Contains("`wokwi-microsd-card`", readme, StringComparison.Ordinal);
        Assert.Contains("not been tried in Wokwi", readme, StringComparison.Ordinal);
        // rp2040-sim has a card now (R1's sd-card device, SPI mode over a disk image): the README says how to give it one
        Assert.DoesNotContain("No simulator here has an SD card", readme, StringComparison.Ordinal);
        Assert.Contains("`--spi 0=sdcard@17=card.img`", readme, StringComparison.Ordinal);
    }

    /// <summary>
    /// The README's build and its simulator command: the size it gives, then, with no card on SPI0, Open trying for at
    /// least its second at 400 kHz (398 kHz: the slow clock only, as no card started), the console saying so, and the
    /// LED blinking fast from then on.
    /// </summary>
    [SimulatorFact]
    public async Task It_builds_as_its_README_says_and_with_no_card_says_so_and_blinks_fast()
    {
        var project = ExampleProjects.Project(Example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var readme = Text("README.md").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains(@"chipsharp build bin\Release\net10.0\PicoSdLog.dll -t pico" + "\n", readme, StringComparison.Ordinal);
        Assert.Contains(@"chipsharp flash bin\Release\net10.0\PicoSdLog.dll -t pico" + "\n", readme, StringComparison.Ordinal);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "pico", "-o", Path.Combine(_scratch, "pico"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("PicoSdLog.uf2", Path.GetFileName(lines[0]));
        Assert.True(readme.Contains($"`{lines[1]}`", StringComparison.Ordinal), $"the README does not give the size the build printed: `{lines[1]}`");

        var command = readme.Split('\n').Single(line => line.StartsWith(@"node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoSdLog.uf2 ",
            StringComparison.Ordinal));
        var ms = int.Parse(Regex.Match(command, @"--ms (\d+)$").Groups[1].Value, CultureInfo.InvariantCulture);
        var run = await Rp2040Simulator.RunAsync(lines[0], ms);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{ms} ms of simulated time have passed", run.Stopped);
        Assert.Equal("No SD card to log on: NoCard\r\n", Encoding.ASCII.GetString(run.Uart0));
        Assert.Contains("`UART0: No SD card to log on: NoCard`", readme, StringComparison.Ordinal);
        Assert.Equal(["SPI0 mode 0, 398089 Hz"], run.Output.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Contains("SPI0 mode", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(']') + 2)..]));
        var led = run.Pins.Where(p => p.Pin == 25 && p.State is "low" or "high").ToList();
        Assert.Equal("low", led[0].State);
        Assert.InRange(led[1].Milliseconds, 1000, 1100);
        Assert.True(led.Count >= 6, run.ToString());
        for (var i = 2; i < led.Count; i++)
        {
            Assert.NotEqual(led[i - 1].State, led[i].State);
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 99.9, 100.1);
        }
    }

    [AvrFact]
    public async Task On_the_Unos_SPI_pins_it_does_not_fit_by_what_its_README_says()
    {
        await AssertDoesNotFitAsync(SdCardPrograms.Uno, knob: 14, "31.5 KB");
    }

    [PicoFact]
    public async Task On_the_CH32V003s_SPI_pins_it_does_not_fit_by_what_its_README_says()
    {
        await AssertDoesNotFitAsync(SdCardPrograms.Ch32v003, knob: 26, "16 KB");
    }

    /// <summary>
    /// The example's program on the board's SPI pins (docs/components/sd-card-fat.md, "SD card"), its LED and knob on
    /// free pins, built with dotnet build and for the board: the build refuses it, and the flash it needs is the
    /// README's table's.
    /// </summary>
    private async Task AssertDoesNotFitAsync(SdCardWiring wiring, int knob, string flash)
    {
        var pico = SdCardPrograms.Pico;
        var program = Text("Program.cs")
            .Replace($"sck: {pico.Sck}, tx: {pico.Tx}, rx: {pico.Rx}, chipSelect: {pico.ChipSelect}",
                $"sck: {wiring.Sck}, tx: {wiring.Tx}, rx: {wiring.Rx}, chipSelect: {wiring.ChipSelect}", StringComparison.Ordinal)
            .Replace("const int Knob = 26;", $"const int Knob = {knob};", StringComparison.Ordinal)
            .Replace("const int Led = 25;", $"const int Led = {wiring.Led};", StringComparison.Ordinal);
        Assert.Contains($"chipSelect: {wiring.ChipSelect})", program, StringComparison.Ordinal);
        var folder = Path.Combine(_scratch, wiring.Target, "PicoSdLog");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Program.cs"), program);
        File.WriteAllText(Path.Combine(folder, "PicoSdLog.csproj"), Text("PicoSdLog.csproj")
            .Replace(@"..\..\src\", Path.Combine(Repository.Root, "src") + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        File.Copy(Path.Combine(Repository.Root, "Directory.Build.props"), Path.Combine(folder, "Directory.Build.props"));
        var dll = await ExampleProjects.DotnetBuildAsync(Path.Combine(folder, "PicoSdLog.csproj"), Path.Combine(_scratch, wiring.Target));

        var refused = Assert.Throws<ChipSharpException>(() => ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = wiring.Target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, wiring.Target, "out"),
            UseCache = false,
        }));

        var need = Regex.Match(refused.Message, $@"^PicoSdLog does not fit in target '{wiring.Target}': its code, constants and the " +
            $@"starting values of its variables need (?<need>[0-9.]+ KB) of flash, (?<over>[0-9.]+ (bytes|KB)) more than the target's {Regex.Escape(flash)}");
        Assert.True(need.Success, refused.Message);
        Assert.Contains($"| `{wiring.Target}` | {need.Groups["need"].Value} of {flash} | {need.Groups["over"].Value} too many;",
            Text("README.md"), StringComparison.Ordinal);
    }

    private static string Text(string file) => File.ReadAllText(Path.Combine(Repository.Examples, Example, file));

    /// <summary>The README's wiring table: each row's Pico pin (the first word in back quotes) and what it goes to.</summary>
    private static Dictionary<string, string> WiringTable()
    {
        var readme = Text("README.md").Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = readme.IndexOf("\n## Wiring", StringComparison.Ordinal);
        Assert.True(start >= 0, "the README has no Wiring section");
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return readme[start..end].Split('\n')
            .Where(line => line.StartsWith("| `", StringComparison.Ordinal))
            .Select(line => line.Split('|'))
            .ToDictionary(cells => PinCell().Match(cells[1]).Groups[1].Value, cells => cells[2]);
    }

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex PinCell();
}
