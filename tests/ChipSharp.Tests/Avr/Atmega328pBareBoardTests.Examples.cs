using System.Globalization;
using System.Text;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The bare chip's own examples (examples/atmega328p-*), not yet tried on a real chip: the blink, with the checklist of
/// the chip on a breadboard (power, reset, the ISP wiring of a USBASP and of an Uno running ArduinoISP, the crystal and
/// the low fuse of the 16 MHz board), and the command prompt through a USB-UART adapter at 38400 baud. Each builds for
/// both boards with the sizes its README gives, and runs in the simulator as its README says, at each board's clock.
/// </summary>
public sealed partial class Atmega328pBareBoardTests
{
    private static readonly string[] Boards = ["atmega328p-bare", "atmega328p-bare-16mhz"];

    [Fact]
    public void The_bare_chips_examples_say_how_to_build_and_flash_them_for_both_boards_through_ISP()
    {
        Assert.Equal(["atmega328p-blink", "atmega328p-serial"], BareExamples());
        foreach (var example in BareExamples())
        {
            var readme = BareReadme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            var program = File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains("**Not yet tried on a real chip.**", readme, StringComparison.Ordinal);
            Assert.Contains("Not yet tried on a real chip.", program, StringComparison.Ordinal);
            foreach (var board in Boards)
            {
                Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t {board}" + "\n", readme, StringComparison.Ordinal);
                Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t {board} --programmer usbasp" + "\n", readme,
                    StringComparison.Ordinal);
                _ = BareSimulatorOptions(example, board);
            }

            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t atmega328p-bare --port COM5" + "\n", readme,
                StringComparison.Ordinal);
            // the avr8js line, which the program's header gives too
            Assert.Contains(readme.Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith(
                $@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\atmega328p-bare\{project}.hex --clock 8000000 ", StringComparison.Ordinal)),
                program, StringComparison.Ordinal);
            Assert.Contains("so there is no `diagram.json` here", readme, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(Repository.Examples, example, "diagram.json")), example);
            Assert.DoesNotContain("ChipSharp.Components", File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
        }

        // the ISP's wiring, through a USBASP and through an Uno as ISP, to the DIP-28's pins the boards name for ISP
        var blink = BareReadme("atmega328p-blink");
        Assert.Equal((1, 17, 18, 19), IspPins.Read(Shipped.Load("atmega328p-bare")) is { } isp ? (isp.Reset, isp.Mosi, isp.Miso, isp.Sck) : default);
        foreach (var row in new[]
        {
            "| USBASP 10-pin header | ATmega328P (DIP-28) |", "| 1, MOSI | pin 17 (PB3, D11) |", "| 5, RST | pin 1 (RESET) |",
            "| 7, SCK | pin 19 (PB5, D13) |", "| 9, MISO | pin 18 (PB4, D12) |",
            "| Uno | ATmega328P (DIP-28) |", "| `D10` | pin 1 (RESET) |", "| `D11` | pin 17 (MOSI, PB3) |",
            "| `D12` | pin 18 (MISO, PB4) |", "| `D13` | pin 19 (SCK, PB5) |",
        })
        {
            Assert.Contains(row, blink, StringComparison.Ordinal);
        }

        Assert.Contains("**10 uF capacitor**", blink, StringComparison.Ordinal);
        Assert.Contains("chipsharp fuses -t atmega328p-bare-16mhz --programmer usbasp\n", blink.Replace("\r\n", "\n", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.Contains("`chipsharp fuses` never writes SPIEN off, RSTDISBL on or DWEN on", blink, StringComparison.Ordinal);
        Assert.DoesNotContain("avrdude -c usbasp -p atmega328p -B 10 -U lfuse", blink, StringComparison.Ordinal);
        Assert.Contains("chipsharp setup -t atmega328p-bare --check", blink, StringComparison.Ordinal);

        // the prompt's console: USART0 at 38400 baud, through a USB-UART adapter on pins 2 and 3
        var serial = BareReadme("atmega328p-serial");
        Assert.Contains("**38400 baud**", serial, StringComparison.Ordinal);
        Assert.Contains("| pin 3 (`TX`, PD1, D1) | the USB-UART adapter's `RX` (or `RXD`) |", serial, StringComparison.Ordinal);
        Assert.Contains("| pin 2 (`RX`, PD0, D0) | the adapter's `TX` (or `TXD`) |", serial, StringComparison.Ordinal);
        Assert.Contains("Uart.Open(Console0, 1, 0, 38400);",
            File.ReadAllText(Path.Combine(Repository.Examples, "atmega328p-serial", "Program.cs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each built as its README says for both boards: dotnet build, then chipsharp build -t atmega328p-bare and -t
    /// atmega328p-bare-16mhz, each printing the .hex and the size line the README gives (the blink 1.2 KB and 17 bytes, the
    /// prompt 6.6 KB and 144 bytes, of the whole 32 KB and 2 KB).
    /// </summary>
    [AvrFact]
    [RunsLong]
    public async Task Each_bare_example_builds_for_both_boards_with_the_sizes_its_README_gives()
    {
        foreach (var example in BareExamples())
        {
            foreach (var board in Boards)
            {
                var (hex, size) = await BuildBareAsync(example, board);

                Assert.Equal(Path.GetFileNameWithoutExtension(ExampleProjects.Project(example)) + ".hex", Path.GetFileName(hex));
                Assert.Matches(@"^flash \d+\.\d KB of 32 KB \(\d+\.\d%\), RAM \d+ bytes of 2 KB \(stack 512 bytes reserved\)$", size);
                Assert.True(BareReadme(example).Contains($"`{size}`", StringComparison.Ordinal),
                    $"{example} on {board}: the README does not give the size the build printed: `{size}`");
            }
        }
    }

    /// <summary>
    /// The blink, as the README runs it on each board (the 8 MHz board's .hex with --clock 8000000): D13 low and high as
    /// the program starts, then the other way every 500 ms, at the times the README gives.
    /// </summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("atmega328p-bare", new[] { 0.043, 500.073, 1000.101, 1500.131 })]
    [InlineData("atmega328p-bare-16mhz", new[] { 0.021, 500.036, 1000.051, 1500.066 })]
    public async Task The_bare_blink_toggles_D13_every_half_second_at_each_boards_clock(string board, double[] times)
    {
        var run = await RunBareReadmeAsync("atmega328p-blink", board);

        var led = Led(run);
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        for (var i = 0; i < times.Length; i++)
        {
            Assert.InRange(led[i + 1].Milliseconds, times[i] - 0.01, times[i] + 0.01);
        }
    }

    /// <summary>
    /// The prompt, as the README runs it on each board (Enter, "on" and "status" typed): USART0 at 38461 baud on both
    /// (38400 is 0.2% off at either clock), the list of commands, the LED lit by "on", the status, what is typed echoed.
    /// </summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("atmega328p-bare")]
    [InlineData("atmega328p-bare-16mhz")]
    public async Task The_bare_prompt_answers_its_commands_at_38400_baud_on_both_boards(string board)
    {
        var run = await RunBareReadmeAsync("atmega328p-serial", board);

        Assert.Equal([38_461], run.Usart0BaudRates);
        Assert.Equal("> \r\nChipSharp on an ATmega328P. Commands: on, off, status\r\n> on\r\nLED on\r\n> status\r\n" +
            "LED on, 2 commands\r\n> ", Encoding.ASCII.GetString(run.Usart0));
        var led = Led(run);
        Assert.Equal(["low", "high"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 400, 401); // "on\r" typed at 400 ms, its three bytes at 38400 baud
    }

    private static string[] BareExamples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "atmega328p-*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string BareReadme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    /// <summary>
    /// The README's chipsim command for <paramref name="board"/>'s .hex (one for each board), its options after the .hex as
    /// a shell passes them, and the simulated time its --ms gives, taken out of them.
    /// </summary>
    private static (int Milliseconds, string[] Options) BareSimulatorOptions(string example, string board)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        var command = BareReadme(example).Split('\n').Select(line => line.Trim())
            .Single(line => line.StartsWith($@"chipsim atmega328p chipsharp-output\{board}\{project}.hex ", StringComparison.Ordinal));
        var words = CommandWords(command)[3..];
        var ms = Array.IndexOf(words, "--ms");
        Assert.True(ms >= 0, $"{example}: the simulator's command has no --ms");
        Assert.Equal(board == "atmega328p-bare", words.Contains("--clock"));
        return (int.Parse(words[ms + 1], CultureInfo.InvariantCulture), [.. words[..ms], .. words[(ms + 2)..]]);
    }

    /// <summary>Builds the example for <paramref name="board"/> (dotnet build once); the .hex and the size line build printed.</summary>
    private async Task<(string Hex, string Size)> BuildBareAsync(string example, string board)
    {
        if (!_dlls.TryGetValue(example, out var dll))
        {
            dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(_scratch, example));
            _dlls[example] = dll;
        }

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(_scratch, board));
        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        return (lines[0], lines[1]);
    }

    /// <summary>Builds the example for <paramref name="board"/> and runs the README's command for it; the run goes on for the whole time.</summary>
    private async Task<AvrSimulatorRun> RunBareReadmeAsync(string example, string board)
    {
        var (hex, _) = await BuildBareAsync(example, board);
        var (milliseconds, options) = BareSimulatorOptions(example, board);

        var run = await AvrSimulator.RunAsync(hex, milliseconds, options);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{milliseconds} ms of simulated time have passed", run.Stopped);
        return run;
    }

    /// <summary>A command line's words: split at the spaces outside double quotes, the quotes taken away.</summary>
    private static string[] CommandWords(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var (quoted, any) = (false, false);
        foreach (var c in line)
        {
            if (c == '"')
            {
                (quoted, any) = (!quoted, true);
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
}
