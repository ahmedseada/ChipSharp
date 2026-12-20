using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Image.Esp;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;
using PinChange = ChipSharp.Simulators.PinChange;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The example projects of one Xtensa board (examples/esp32-* for the ESP32-DevKitC, examples/esp32s3-* for the
/// ESP32-S3-DevKitC-1, examples/esp32cam-* for the ESP32-CAM), as their READMEs build and run
/// them: <c>dotnet build</c> of the project, <c>chipsharp build -t &lt;board&gt;</c> of its .dll, and the README's own
/// <c>chipsim</c> command (its options, taken from the README, on the image the build wrote). And what each example's
/// folder must have: a README with the build, flash and chipsim commands (the chipsim one the same as the program's
/// header comment), a Wokwi circuit on the board's part, wired directly, on pins the board leaves a program and nothing
/// else needs, and a program of the portable API alone; the README's wiring table, the circuit's wires and the pins the
/// program sets up in chipsim name the same GPIOs.
/// </summary>
/// <param name="Prefix">The examples' folders' prefix, e.g. "esp32-".</param>
/// <param name="Target">The board's target, e.g. "esp32-devkitc".</param>
/// <param name="Chip">chipsim's chip, e.g. "esp32".</param>
/// <param name="Esp">The ESP image's chip: which segments are flash-mapped, ESP-IDF's bootloader's rules.</param>
/// <param name="WokwiPart">Wokwi's part of the board, e.g. "board-esp32-devkit-c-v4".</param>
/// <param name="Console">chipsim's name of the console's serial port, e.g. "UART0".</param>
/// <param name="SecondConsole">The console's other port, which gets the same text, when it has one (the S3's UART0).</param>
/// <param name="SafePins">The GPIOs the examples may wire: those chipsharp check leaves a program and nothing else on the board needs.</param>
/// <param name="ConsolePins">The GPIOs the runtime itself sets up for the console (the S3's UART0 RX), not the circuit's.</param>
/// <param name="MemoryReport">What chipsharp build's memory line looks like.</param>
/// <param name="SpecialPins">
/// The pins beyond <paramref name="SafePins"/> an example may wire, which its README explains (an example that needs more
/// pins than the safe ones), by example.
/// </param>
internal sealed partial record XtensaExamples(string Prefix, string Target, string Chip, EspChip Esp, string WokwiPart,
    string Console, string? SecondConsole, IReadOnlyList<int> SafePins, IReadOnlyList<int> ConsolePins, Regex MemoryReport,
    IReadOnlyDictionary<string, int[]> SpecialPins)
{
    /// <summary>
    /// The ESP32-DevKitC: the pins chipsharp check takes (targets/board/esp32-devkitc.json) but the strapping pins (0, 2,
    /// 5, 12, 15), UART0's (1, 3, the console), JTAG's (12-15), 16 and 17 (the WROVER modules' PSRAM) and the input-only
    /// 34-39; the console is UART0, which Wokwi's serial monitor takes from the part's TX and RX.
    /// </summary>
    public static XtensaExamples Esp32 { get; } = new("esp32-", "esp32-devkitc", "esp32", EspChip.Esp32, "board-esp32-devkit-c-v4",
        "UART0", null, [4, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33], [], Esp32MemoryReport(),
        // the LCD traffic light's 14 pins: three of its segments on the strapping pins 2 and 12, which a segment to GND
        // keeps low as at reset, and on JTAG's 13
        new Dictionary<string, int[]> { ["esp32-lcd-traffic-light"] = [2, 12, 13] });

    /// <summary>
    /// The ESP32-S3-DevKitC-1: the pins chipsharp check takes (targets/board/esp32s3-devkitc.json) but the strapping pins
    /// (0, 3, 45, 46), JTAG's (39-42) and the RGB LED's (38, 48 on a v1.0 board); the console is the USB Serial/JTAG port
    /// and UART0 both (the runtime sets UART0's RX, GPIO 44, up as an input with its pull-up), and Wokwi's serial monitor
    /// takes UART0 from the part's TX and RX.
    /// </summary>
    public static XtensaExamples Esp32s3 { get; } = new("esp32s3-", "esp32s3-devkitc", "esp32s3", EspChip.Esp32s3,
        "board-esp32-s3-devkitc-1", "USB", "UART0", [1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 21, 47], [43, 44],
        Esp32s3MemoryReport(), new Dictionary<string, int[]>());

    /// <summary>
    /// The AI-Thinker ESP32-CAM (targets/board/esp32-cam.json), the ESP32's chip: its example wires nothing (its LED, the
    /// red one on GPIO 33, is on the board, on no header), as every header pin is a strapping pin, UART0's, the microSD
    /// slot's or the PSRAM's; the console is UART0, which Wokwi's serial monitor takes from the part's TX and RX.
    /// </summary>
    public static XtensaExamples Esp32Cam { get; } = new("esp32cam-", "esp32-cam", "esp32", EspChip.Esp32, "board-esp32-cam",
        "UART0", null, [33], [], Esp32CamMemoryReport(), new Dictionary<string, int[]>());

    /// <summary>What a build of an example printed: its two images, and what it takes of the chip.</summary>
    public sealed record Built(string Name, string Bin, string Rom, string Size, long Bytes)
    {
        public override string ToString() => $"{Name}: {Size}, {Bytes} bytes of flash (the ROM-direct image)";
    }

    /// <summary>The examples' folders' names, in order.</summary>
    public string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, Prefix + "*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t <see cref="Target"/> as its
    /// README does: Name.bin, the ESP-IDF app that passes every rule of ESP-IDF's bootloader (Wokwi), Name.rom.bin, the
    /// ROM-direct image with nothing flash-mapped, the memory line and the line that says which is which. The test's
    /// output shows the sizes.
    /// </summary>
    public async Task<Built> BuildAsync(string example, string scratch, ITestOutputHelper output)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Target, "-o", Path.Combine(scratch, Target));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        // a board that can also build an ESP-IDF app (an "espIdf" block, since Wi-Fi wave 1) says which build it made, after
        // the images' paths: the freestanding one here
        var which = lines.Where(line => line.StartsWith($"{Target}: the freestanding build", StringComparison.Ordinal)).ToArray();
        Assert.True(which.Length <= 1, string.Join(Environment.NewLine, which));
        Assert.All(which, line => Assert.Contains("(the CPU at 40 MHz)", line));
        lines = [.. lines.Except(which)];

        Assert.Equal(4, lines.Length);
        var name = Path.GetFileNameWithoutExtension(project);
        Assert.Equal(name + ".bin", Path.GetFileName(lines[0]));
        Assert.Equal(name + ".rom.bin", Path.GetFileName(lines[1]));
        Assert.True(MemoryReport.IsMatch(lines[2]), lines[2]);
        Assert.Contains("Wokwi", lines[3]);
        Assert.Contains($"chipsharp flash writes it at {EspChip.Offset(Esp.RomBootOffset)}", lines[3]);

        var rom = EspImage.Read(File.ReadAllBytes(lines[1]));
        Assert.Equal(Esp.ChipId, rom.ChipId);
        Assert.DoesNotContain(rom.Segments, segment => Esp.IsMapped(segment.Address));
        Assert.True(EspAppDescription.IsPresent(rom.Segments[0].Data));
        Assert.Equal([], EspIdfBootloaderRules.Check(File.ReadAllBytes(lines[0]), Esp));

        var built = new Built(example, lines[0], lines[1], lines[2], new FileInfo(lines[1]).Length);
        output.WriteLine(built.ToString());
        return built;
    }

    /// <summary>
    /// Runs the example in chipsim as its README's chipsim command does (its options on the ROM-direct image the build
    /// wrote), and checks that the program sets up exactly the pins the README's wiring table and the circuit name (but
    /// the console's own), and that the console's second port, where it has one, got the same text. It must run for the
    /// whole time, or until it waits for nothing more to come (a prompt with no line left to read), never stopped by a
    /// failure.
    /// </summary>
    public SimulationResult RunReadme(Built example)
    {
        var run = Run(example, ReadmeOptions(example.Name));

        // the pins it set up: those it drove or read, and those a PWM output or a DAC drives (measured, not listed as
        // changes)
        var set = run.Pins.Select(pin => Gpio(pin.Pin))
            .Concat(run.Lines.Select(line => PwmPin().Match(line)).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups["gpio"].Value, CultureInfo.InvariantCulture)))
            .Concat(run.Lines.Select(line => DacPin().Match(line)).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups["gpio"].Value, CultureInfo.InvariantCulture)))
            .Where(gpio => !ConsolePins.Contains(gpio)).ToHashSet();
        Assert.Equal(ReadmePins(example.Name).Order(), set.Order());
        Assert.Equal(DiagramPins(example.Name).Order(), set.Order());
        if (SecondConsole is not null)
        {
            Assert.Equal(Text(run), Encoding.ASCII.GetString(run.SerialOf(SecondConsole)));
        }

        return run;
    }

    /// <summary>
    /// Runs the example's ROM-direct image in chipsim with these options (chipsim's own, after the image); it must run for
    /// the whole time, or until it waits for nothing more to come, never stopped by a failure.
    /// </summary>
    public SimulationResult Run(Built example, IReadOnlyList<string> options)
    {
        var run = Simulation.Run(SimulationOptions.Parse(Chip, [example.Rom, .. options]));
        Assert.True(run.ExitCode == 0, $"{example}\n{run}");
        Assert.True(run.Stopped.EndsWith(" ms of simulated time have passed", StringComparison.Ordinal)
            || run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal), $"{example}\n{run}");
        return run;
    }

    /// <summary>The pin's highs and lows.</summary>
    public static List<PinChange> Levels(SimulationResult run, int gpio) =>
        [.. run.Pins.Where(p => p.Pin == "GPIO" + gpio.ToString(CultureInfo.InvariantCulture) && p.State is "low" or "high")];

    /// <summary>True when the pin's last high or low at or before <paramref name="at"/> ms was high.</summary>
    public static bool IsHigh(SimulationResult run, int gpio, double at) =>
        run.Pins.LastOrDefault(p => p.Pin == "GPIO" + gpio.ToString(CultureInfo.InvariantCulture) && p.Milliseconds <= at
            && p.State is "low" or "high")?.State == "high";

    /// <summary>What the program printed on the console.</summary>
    public string Text(SimulationResult run) => Encoding.ASCII.GetString(run.SerialOf(Console));

    /// <summary>The README of the example.</summary>
    public static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    /// <summary>The program of the example.</summary>
    public static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));

    /// <summary>The README's chipsim command, as written: the line of its code block that starts with "chipsim &lt;chip&gt; ".</summary>
    public string ReadmeCommand(string example) =>
        Readme(example).Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith($"chipsim {Chip} chipsharp-output", StringComparison.Ordinal));

    /// <summary>
    /// The options of the README's chipsim command, after its image (which must be the ROM-direct image the build
    /// writes in chipsharp-output\&lt;target&gt;): split at the spaces outside double quotes, the quotes taken away, as
    /// a shell passes them.
    /// </summary>
    public IReadOnlyList<string> ReadmeOptions(string example)
    {
        var words = Words(ReadmeCommand(example));
        Assert.Equal(["chipsim", Chip], words[..2]);
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        Assert.Equal($@"chipsharp-output\{Target}\{project}.rom.bin", words[2]);
        return words[3..];
    }

    /// <summary>The GPIOs the README's wiring table names: the numbers in back quotes in its rows' first cells.</summary>
    public static IReadOnlySet<int> ReadmePins(string example)
    {
        var readme = Readme(example);
        var start = readme.IndexOf("\n## Wiring", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{example}: the README has no Wiring section");
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = end < 0 ? readme[start..] : readme[start..end];
        return section.Split('\n').Where(line => line.StartsWith('|') && !line.StartsWith("|---", StringComparison.Ordinal))
            .Select(line => line.Split('|')[1]).SelectMany(cell => BackQuotedNumber().Matches(cell))
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
    }

    /// <summary>The circuit: diagram.json, parsed.</summary>
    public static JsonObject Diagram(string example) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Repository.Examples, example, "diagram.json")))!.AsObject();

    /// <summary>The circuit's wires, each as its two ends.</summary>
    public static List<(string From, string To)> Wires(string example) =>
        [.. Diagram(example)["connections"]!.AsArray().Select(wire => ((string)wire![0]!, (string)wire[1]!))];

    /// <summary>The GPIOs the circuit wires something to (the board's pins named by a number: "esp:23").</summary>
    public static IReadOnlySet<int> DiagramPins(string example) =>
        Wires(example).SelectMany(wire => new[] { wire.From, wire.To })
            .Where(end => end.StartsWith("esp:", StringComparison.Ordinal) && end[4..].All(char.IsAsciiDigit))
            .Select(end => int.Parse(end[4..], CultureInfo.InvariantCulture)).ToHashSet();

    /// <summary>
    /// What every example's folder must have: the README's commands (build and flash for the board, the chipsim command
    /// the program's header gives too, Wokwi's file and the word that it is untried there), a program of the portable API
    /// alone, and a circuit on the board's Wokwi part, wired directly, on <see cref="SafePins"/>, its LEDs from their
    /// pin to GND, the console on Wokwi's serial monitor when the program prints.
    /// </summary>
    public void CheckFolder(string example)
    {
        var readme = Readme(example);
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t {Target}", readme, StringComparison.Ordinal);
        Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t {Target}", readme, StringComparison.Ordinal);
        Assert.Contains("not been tried in Wokwi", readme, StringComparison.Ordinal);
        Assert.Contains($"upload `{project}.bin`", readme, StringComparison.Ordinal);
        Assert.Contains($"`{WokwiPart}`", readme, StringComparison.Ordinal);
        _ = ReadmeOptions(example);

        // the program's header gives the README's chipsim command; nothing of the chip's own: no Registers, only
        // ChipSharp.Hardware (and ChipSharp.Components)
        var program = Program(example);
        Assert.Contains(ReadmeCommand(example), program, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);
        Assert.Subset(new HashSet<string> { "ChipSharp.Hardware", "ChipSharp.Components" },
            ProjectReference().Matches(File.ReadAllText(ExampleProjects.Project(example))).Select(match => match.Groups["name"].Value).ToHashSet());

        // the circuit: the board's part, wires to GND, power or a safe pin; TX and RX only to the serial monitor
        var diagram = Diagram(example);
        Assert.Equal(WokwiPart, (string?)diagram["parts"]![0]!["type"]);
        Assert.Equal("esp", (string?)diagram["parts"]![0]!["id"]);
        var wires = Wires(example);
        foreach (var (from, to) in wires)
        {
            foreach (var end in new[] { from, to }.Where(end => end.StartsWith("esp:", StringComparison.Ordinal)))
            {
                var name = end[4..];
                var other = end == from ? to : from;
                Assert.True(name.StartsWith("GND.", StringComparison.Ordinal) || name is "5V" or "3V3" or "3V3.1" or "3V3.2"
                    || (name == "TX" && other == "$serialMonitor:RX") || (name == "RX" && other == "$serialMonitor:TX")
                    || (name.All(char.IsAsciiDigit) && (SafePins.Contains(int.Parse(name, CultureInfo.InvariantCulture))
                        || SpecialPins.GetValueOrDefault(example, []).Contains(int.Parse(name, CultureInfo.InvariantCulture)))),
                    $"{example}: {from} to {to}");
            }
        }

        // directly: no resistors (Wokwi needs none); every LED's anode on the pin its label names, its cathode on GND
        Assert.DoesNotContain(diagram["parts"]!.AsArray(), part => (string?)part!["type"] == "wokwi-resistor");
        foreach (var led in diagram["parts"]!.AsArray().Where(part => (string?)part!["type"] == "wokwi-led"))
        {
            var id = (string)led!["id"]!;
            Assert.Contains(wires, wire => wire.From == $"{id}:C" && wire.To.StartsWith("esp:GND.", StringComparison.Ordinal));
            Assert.Contains(wires, wire => wire.From == $"esp:{(string)led["attrs"]!["label"]!}" && wire.To == $"{id}:A");
        }

        // the console on the serial monitor when the program prints or reads
        Assert.Equal(program.Contains("Console.", StringComparison.Ordinal),
            wires.Contains(("esp:TX", "$serialMonitor:RX")) && wires.Contains(("esp:RX", "$serialMonitor:TX")));
    }

    /// <summary>"GPIO23": 23.</summary>
    private static int Gpio(string pin) =>
        pin.StartsWith("GPIO", StringComparison.Ordinal) ? int.Parse(pin[4..], CultureInfo.InvariantCulture) : -1;

    /// <summary>A command line's words: split at the spaces outside double quotes, the quotes taken away.</summary>
    private static string[] Words(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        var any = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (c == ' ' && !quoted)
            {
                if (any)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] GPIO(?<gpio>\d+) PWM ")]
    private static partial Regex PwmPin();

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] GPIO(?<gpio>\d+) DAC ")]
    private static partial Regex DacPin();

    [GeneratedRegex(@"`(\d+)`")]
    private static partial Regex BackQuotedNumber();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();

    [GeneratedRegex(@"^iram \d+(\.\d)? (KB|bytes) of 128 KB \(\d+\.\d%\), dram \d+(\.\d)? (KB|bytes)( \+ heap 256 KB)? of 320 KB \(stack 16 KB reserved\)(, heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers)?$")]
    private static partial Regex Esp32MemoryReport();

    // the ESP32-CAM's DRAM is SRAM2's 192 KB (its heap is its PSRAM and SRAM1)
    [GeneratedRegex(@"^iram \d+(\.\d)? (KB|bytes) of 128 KB \(\d+\.\d%\), dram \d+(\.\d)? (KB|bytes) of 192 KB \(stack 16 KB reserved\)(, heap 4096 KB in psram \(4096 KB\) \+ 128 KB in sram1: 4224 KB in all)?$")]
    private static partial Regex Esp32CamMemoryReport();

    // the S3's code and data share SRAM1: "dram" counts the code's bytes too
    [GeneratedRegex(@"^iram \d+(\.\d)? (KB|bytes) of 389\.8 KB \(\d+\.\d%\), dram \d+(\.\d)? (KB|bytes)( \+ heap 256 KB)? of 389\.8 KB \(stack 16 KB reserved\)(, heap 256 KB in dram \+ 21 KB in romstack \+ 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers)?$")]
    private static partial Regex Esp32s3MemoryReport();
}

/// <summary>
/// A test that builds an example for an Xtensa board and runs it in chipsim, in a collection of its own (the examples run
/// side by side); skipped, with the reason, without Espressif's LLVM.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class XtensaExampleFactAttribute : FactAttribute
{
    public XtensaExampleFactAttribute()
    {
        if (XtensaBuild.MissingEspClang.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
