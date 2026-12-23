using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// A board file's <c>"pinWarnings"</c>, the pins a program may use but with a caveat, by pin number (the ESP32's
/// strapping pins, the ESP32-CAM's microSD slot's lines, the C3 and C6 SuperMinis' BOOT button and LED pins): each pin a
/// ChipSharp.Hardware call is given as a constant is a warning, no problem (the program compiles), one group a pin with
/// its places, which <c>chipsharp check</c> and <c>build</c> print on standard error as "warning: ...", and
/// <c>--quiet-warnings</c> leaves out; but not a use the board means the pin for, its entry's <c>"except"</c> (the LED
/// driven, the BOOT button read, the board's SDA and SCL labels as I2C), so the shipped examples get none. A board file
/// that inherits the target's drops one with null.
/// </summary>
public sealed class PinWarningCheckTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private const string Strapping2 = "GPIO 2 is a strapping pin: held high at reset, it keeps the ROM from its download " +
        "mode, so esptool cannot flash the board.";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_ESP32s_strapping_pins_are_warnings_one_a_pin_with_their_places_and_the_program_compiles()
    {
        // GPIO 0, the Boot button, read is the board's own use; as a serial port's pin it is warned of
        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32-devkitc"), """
            Pin.Output(2);
            Pin.Input(0, Pull.Up);
            Uart.Open(1, 0, 12, 9600);
            Pwm.Output(25, 1000);
            I2c.Open(0, 21, 22, 100_000);
            var pin = Pin.Read(0) ? 4 : 5;
            Pin.Output(pin);
            while (true)
            {
                Pin.Toggle(2);
            }
            """);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems));
        Assert.Empty(analysis.Notes);
        Assert.Equal(["GPIO 2", "GPIO 0", "GPIO 12"], analysis.WarningGroups.Select(group => group.Api));
        Assert.Contains(": 1 place in", analysis.WarningGroups[1].Line, StringComparison.Ordinal);   // Uart.Open's, not Input's or Read's
        var lines = analysis.WarningGroups.Select(group => group.Line).ToList();
        Assert.Matches(@"^GPIO 2 has a caveat on the target 'esp32-devkitc': 2 places in the top-level statements " +
            @"\(IL_[0-9a-f]{4} and IL_[0-9a-f]{4}\)\. " + Regex(Strapping2) + "$", lines[0]);
        Assert.EndsWith("GPIO 0 is a strapping pin and the board's Boot button (to GND): held low at reset, it starts the ROM's " +
            "download mode instead of the program, and an output on it fights the button.", lines[1]);
        Assert.StartsWith("GPIO 12 has a caveat on the target 'esp32-devkitc': 1 place in the top-level statements (IL_", lines[2]);
        Assert.EndsWith("GPIO 12 is a strapping pin (MTDI): held high at reset, it sets the flash's voltage to 1.8 V, and the " +
            "WROOM-32's 3.3 V flash does not start.", lines[2]);
        Assert.Matches(@"^Program\.<Main>\$\(string\[\]\) at IL_[0-9a-f]{4} \(call\): GPIO 2 has a caveat on the target 'esp32-devkitc'\. " +
            Regex(Strapping2) + "$", analysis.Warnings[0].Line);
    }

    [Fact]
    public void The_ESP32_CAMs_microSD_lines_and_each_function_s_pins_are_warnings_and_the_Pico_has_none()
    {
        // the flash LED's GPIO 4 driven or dimmed is the board's own use; counted, it is warned of
        const string Program = """
            Spi.Open(0, 14, 13, 12, 1_000_000, 0);
            Adc.Input(13);
            PulseCounter.Open(15);
            Pwm.Output(4, 1000);
            Pin.Write(4, true);
            PulseCounter.Open(4);
            Pin.Output(33);
            """;

        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32-cam"), Program);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems));
        Assert.Equal(["GPIO 14", "GPIO 13", "GPIO 12", "GPIO 15", "GPIO 4"], analysis.WarningGroups.Select(group => group.Api));
        Assert.Contains("2 places", analysis.WarningGroups[1].Line, StringComparison.Ordinal);
        Assert.EndsWith("GPIO 13 is the microSD slot's D3: a card in the slot is on it.", analysis.WarningGroups[1].Line);
        Assert.StartsWith("GPIO 4 has a caveat on the target 'esp32-cam': 1 place in", analysis.WarningGroups[4].Line);
        Assert.EndsWith("GPIO 4 is the microSD slot's D1 and the flash LED's switch: a card in the slot is on it, and high " +
            "lights the bright flash LED.", analysis.WarningGroups[4].Line);
        Assert.Empty(PinUseCheckTests.Check(Shipped.Load("pico"), Program).Warnings);
    }

    [Theory]
    [InlineData("esp32c3-supermini", 8, "GPIO 8 is the board's blue LED (lit when low) and a strapping pin")]
    [InlineData("esp32c6-supermini", 15, "GPIO 15 is the board's status LED and a strapping pin")]
    public void The_SuperMinis_LED_driven_and_BOOT_read_are_not_warned_of_and_any_other_use_of_them_is(string board, int led,
        string ledWarning)
    {
        var meant = PinUseCheckTests.Check(Shipped.Load(board), $$"""
            Pin.Output({{led}});
            Pin.Write({{led}}, false);
            Pwm.Output({{led}}, 1000);
            Pin.Input(9, Pull.Up);
            Pin.WatchFalling(9);
            var pressed = !Pin.Read(9);
            Pin.Toggle({{led}});

            [Interrupt(Event.Pin)]
            static void Pressed() => Pin.Toggle({{led}});
            """);
        var other = PinUseCheckTests.Check(Shipped.Load(board), $$"""
            Pwm.Output(9, 1000);
            Pin.Output(9);
            Spi.Open(0, {{led}}, 3, -1, 1_000_000, 0);
            """);

        Assert.True(meant.IsSupported && other.IsSupported, string.Join("\n", meant.Problems.Concat(other.Problems)));
        Assert.Empty(meant.Warnings);
        Assert.Equal(["GPIO 9", $"GPIO {led}"], other.WarningGroups.Select(group => group.Api));
        Assert.Contains("2 places", other.WarningGroups[0].Line, StringComparison.Ordinal);
        Assert.EndsWith("GPIO 9 is the BOOT button (to GND) and a strapping pin: held low at reset, it starts the ROM's " +
            "download mode instead of the program, and an output on it fights the button.", other.WarningGroups[0].Line);
        Assert.Contains(ledWarning, other.WarningGroups[1].Line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_C3_SuperMinis_SDA_and_SCL_labels_on_I2C_and_GPIO_2_as_an_input_are_not_warned_of_but_driven_it_is()
    {
        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32c3-supermini"), """
            I2c.Open(0, 8, 9, 100_000);
            Pin.Input(2, Pull.Down);
            Pin.WatchRising(2);
            Pin.Output(2);
            Spi.Open(0, 8, 9, -1, 1_000_000, 0);

            [Interrupt(Event.Pin)]
            static void Pressed() { }
            """);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems));
        Assert.Equal(["GPIO 2", "GPIO 8", "GPIO 9"], analysis.WarningGroups.Select(group => group.Api));
        Assert.All(analysis.WarningGroups, group => Assert.Contains(": 1 place in", group.Line, StringComparison.Ordinal));
    }

    /// <summary>
    /// The boards with "pinWarnings" and the prefix of their examples' folders (the ESP32-C5 Mini has no examples of its
    /// own: the esp32c5- ones are the DevKitC-1's, some on pins the Mini does not bring out).
    /// </summary>
    public static TheoryData<string, string> WarnedBoards => new()
    {
        { "esp32-devkitc", "esp32-" }, { "esp32-cam", "esp32cam-" }, { "esp32c3-supermini", "esp32c3-" },
        { "esp32c6-supermini", "esp32c6-" }, { "esp32c5-devkitc", "esp32c5-" }, { "esp32s3-devkitc", "esp32s3-" },
        { "esp32s3-n16r8", "esp32s3n16r8-" }, { "d1-mini", "d1mini-" },
        // the C5 Mini's own examples; the S3 DevKitC-1's, whose READMEs build each for the N16R8 too
        { "esp32c5-mini", "esp32c5mini-" }, { "esp32s3-n16r8", "esp32s3-" },
    };

    /// <summary>
    /// Each ESP board's strapping pins (read at reset: the boot mode, the flash's voltage, the SDIO edges, the JTAG source)
    /// warn of a use, but not of the one the board means the pin for: its Boot button read, the D1 Mini's LED driven and
    /// D3 read (the 1-Button shield's).
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc", "Pin.Input(0);", "Pin.Output(0);\nPin.Output(3);\nPin.Output(45);\nPin.Output(46);",
        "GPIO 0,GPIO 3,GPIO 45,GPIO 46")]
    [InlineData("esp32s3-n16r8", "Pin.Input(0);", "Pin.Output(45);\nPin.Output(46);", "GPIO 45,GPIO 46")]
    [InlineData("esp32c5-devkitc", "Pin.Input(28);",
        "Pin.Output(2);\nPin.Output(3);\nPin.Output(7);\nPin.Output(25);\nPin.Output(26);\nPin.Output(28);",
        "GPIO 2,GPIO 3,GPIO 7,GPIO 25,GPIO 26,GPIO 28")]
    [InlineData("esp32c5-mini", "Pin.Input(28);", "Pin.Output(2);\nPin.Output(3);\nPin.Output(7);\nPin.Output(28);",
        "GPIO 2,GPIO 3,GPIO 7,GPIO 28")]
    [InlineData("d1-mini", "Pin.Output(2);\nPin.Toggle(2);\nPin.Input(0, Pull.Up);",
        "Pin.Output(0);\nPin.Input(2);\nPin.Output(15);", "pin 0 (D3),pin 2 (D4),pin 15 (D8)")]
    public void The_ESP_boards_strapping_pins_warn_of_a_use_but_the_boards_own(string board, string meant, string other,
        string warned)
    {
        var target = Shipped.Load(board);

        var asMeant = PinUseCheckTests.Check(target, meant);
        var otherwise = PinUseCheckTests.Check(target, other);

        Assert.True(asMeant.IsSupported && otherwise.IsSupported, string.Join('\n', asMeant.Problems.Concat(otherwise.Problems)));
        Assert.Empty(asMeant.Warnings);
        Assert.Equal(warned.Split(','), otherwise.WarningGroups.Select(group => group.Api));
        Assert.All(otherwise.WarningGroups, group => Assert.Contains("strapping pin", group.Line, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(WarnedBoards))]
    public void Every_shipped_example_of_a_board_with_warnings_checks_without_one(string board, string prefix)
    {
        var target = Shipped.Load(board);
        var examples = Directory.GetDirectories(Repository.Examples, prefix + "*").Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(examples);

        foreach (var example in examples)
        {
            var dll = Live.LiveExamples.Compile(example!, Path.Combine(_scratch, example!));
            var analysis = WholeProgramPass.Check(ChipSharp.Frontend.Il.IlAssembly.Load(dll), target);
            Assert.True(analysis.IsSupported, $"{example}: {string.Join("\n", analysis.Problems)}");
            if (example == "esp32cam-i2s-probe")
            {
                // the ESP32-CAM's I2S probe sends the I2S clocks out on GPIO 14 and 13, the microSD
                // slot's CLK and D3: honest warnings, which its README explains (take the card out for the probe)
                Assert.Equal(["GPIO 14", "GPIO 13"], analysis.WarningGroups.Select(group => group.Api));
                Assert.All(analysis.WarningGroups, group => Assert.Contains("microSD slot", group.Line, StringComparison.Ordinal));
                continue;
            }

            if (example == "esp32cam-sd-card")
            {
                // the ESP32-CAM's microSD slot on the SD bus: the board's own warnings of its lines (the "sdBus" block's
                // "pinWarnings": CMD, D0 and D2 strapping pins, D1 the flash LED's), which its README is about
                Assert.Equal(["GPIO 15", "GPIO 2", "GPIO 4", "GPIO 12"], analysis.WarningGroups.Select(group => group.Api));
                Assert.All(analysis.WarningGroups, group => Assert.Contains("microSD slot", group.Line, StringComparison.Ordinal));
                continue;
            }

            Assert.True(analysis.Warnings.Count == 0, $"{example}: {string.Join("\n", analysis.WarningGroups)}");
        }
    }

    /// <summary>
    /// A board's own addressable LED is meant for a bit stream (Bitstream, Ws2812Pin): its pin gets no warning as one, the
    /// strapping pins among them (the C6 SuperMini's GPIO 8, the C5 DevKitC-1's GPIO 27) too.
    /// </summary>
    [Theory]
    [InlineData("esp32c6-supermini", 8)]
    [InlineData("esp32c5-devkitc", 27)]
    [InlineData("esp32s3-devkitc", 38)]
    [InlineData("esp32s3-devkitc", 48)]
    [InlineData("esp32s3-n16r8", 48)]
    [InlineData("rp2350-zero", 16)]
    public void A_boards_addressable_LED_driven_as_a_bit_stream_is_not_warned_of(string board, int led)
    {
        var analysis = PinUseCheckTests.Check(Shipped.Load(board), $$"""
            System.Span<byte> grb = stackalloc byte[3];
            Bitstream.Open({{led}}, 300, 625, 1250, 300_000);
            Bitstream.Write({{led}}, grb);
            """);

        Assert.True(analysis.IsSupported, string.Join('\n', analysis.Problems));
        Assert.Empty(analysis.Warnings);
    }

    /// <summary>
    /// The C5 DevKitC-1's GPIO 27, the RGB LED's data and a strapping pin, is warned of for any use but a bit stream: a
    /// plain output there sends the LED its levels as colours, and holds the strapping pin at reset's level no more.
    /// </summary>
    [Fact]
    public void The_C5_DevKitCs_RGB_LED_pin_driven_as_a_plain_pin_is_warned_of()
    {
        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32c5-devkitc"), "Pin.Output(27);");

        Assert.True(analysis.IsSupported, string.Join('\n', analysis.Problems));
        var warning = Assert.Single(analysis.WarningGroups);
        Assert.Equal("GPIO 27", warning.Api);
        Assert.Contains("GPIO 27 is the RGB LED's data pin (an addressable LED, which takes what a program drives as colors) " +
            "and a strapping pin", warning.Line, StringComparison.Ordinal);
    }

    /// <summary>The shipped examples of the boards' own addressable LEDs check on their boards without a warning.</summary>
    [Theory]
    [InlineData("esp32s3n16r8-rgb-led", "esp32s3-n16r8")]
    [InlineData("esp32c6-rgb-led", "esp32c6-supermini")]
    [InlineData("pico-ws2812", "pico")]
    [InlineData("rp2350zero-rgb-led", "rp2350-zero")]
    public void The_RGB_LED_examples_check_on_their_boards_without_a_warning(string example, string board)
    {
        var dll = Live.LiveExamples.Compile(example, Path.Combine(_scratch, example));
        var analysis = WholeProgramPass.Check(ChipSharp.Frontend.Il.IlAssembly.Load(dll), Shipped.Load(board));

        Assert.True(analysis.IsSupported, $"{example}: {string.Join('\n', analysis.Problems)}");
        Assert.True(analysis.Warnings.Count == 0, $"{example}: {string.Join('\n', analysis.WarningGroups)}");
    }

    [Fact]
    public void A_board_file_of_ones_own_drops_a_warning_with_null_and_warnings_that_are_not_texts_by_pin_are_an_error()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("my-esp32", """{ "inherits": "esp32-devkitc", "pinWarnings": { "2": null } }"""),
            ("odd-esp32", """{ "inherits": "esp32-devkitc", "pinWarnings": ["a strapping pin"] }""")));
        const string Program = "Pin.Output(2);\nPin.Output(15);";

        Assert.Equal(["GPIO 15"], PinUseCheckTests.Check(targets.Load("my-esp32"), Program).WarningGroups.Select(group => group.Api));
        var error = Assert.Throws<ChipSharpException>(() => PinUseCheckTests.Check(targets.Load("odd-esp32"), Program));
        Assert.Equal("Target 'odd-esp32': 'pinWarnings' must be an object by pin number of texts, each completing \"GPIO 2 " +
            "is ...\", or of { \"text\": ..., \"except\": [...] }, the uses the board means the pin for named in \"except\" " +
            "(\"output\", \"input\", \"pwm\", \"adc\", \"dac\", \"pulseCounter\", \"bitstream\", \"uart\", \"i2c\", \"spi\", " +
            "\"i2s\"), e.g. " +
            "{ \"2\": \"a strapping pin: ...\", \"9\": { \"text\": \"the BOOT button ...\", \"except\": [\"input\"] } }.", error.Message);
        var unknown = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets2"),
            ("odd-use", """{ "inherits": "esp32-devkitc", "pinWarnings": { "0": { "text": "BOOT", "except": ["led"] } } }""")));
        Assert.Contains("'pinWarnings' must be", Assert.Throws<ChipSharpException>(() =>
            PinUseCheckTests.Check(unknown.Load("odd-use"), Program)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_prints_the_warnings_after_the_methods_every_place_with_details_and_none_when_told_quiet()
    {
        var dll = Dll("""
            using ChipSharp.Hardware;

            Pin.Output(2);
            Pin.Output(23);
            Pin.Toggle(2);
            """);

        var summary = await ChipSharpCli.RunAsync("check", dll, "-t", "esp32-devkitc");
        var details = await ChipSharpCli.RunAsync("check", dll, "-t", "esp32-devkitc", "--details");
        var quiet = await ChipSharpCli.RunAsync("check", dll, "-t", "esp32-devkitc", "--quiet-warnings");

        Assert.Equal(0, summary.ExitCode);
        Assert.StartsWith($"{dll}: ChipSharp compiles it for target 'esp32-devkitc'.", summary.Output);
        Assert.Matches(@"^warning: GPIO 2 has a caveat on the target 'esp32-devkitc': 2 places in the top-level statements " +
            @"\(IL_[0-9a-f]{4} and IL_[0-9a-f]{4}\)\. " + Regex(Strapping2) + "$", summary.Error.TrimEnd());
        var lines = details.Error.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Matches(@"^warning: Program\.<Main>\$\(string\[\]\) at IL_[0-9a-f]{4} \(call\): GPIO 2 has a " +
            @"caveat on the target 'esp32-devkitc'\. " + Regex(Strapping2) + "$", line));
        Assert.Equal((0, summary.Output, ""), quiet);
    }

    [PicoFact]
    public async Task Build_prints_the_warnings_and_writes_the_program_and_quiet_warnings_leaves_them_out()
    {
        var targets = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("pico-warned", """{ "inherits": "pico", "pinWarnings": { "25": "the LED: a test's caveat" } }"""));
        var dll = Dll("""
            using ChipSharp.Hardware;

            Pin.Output(25);
            Pin.Write(25, true);
            """);

        var warned = await ChipSharpCli.RunAsync("build", dll, "-t", "pico-warned", "--targets", targets, "-o",
            Path.Combine(_scratch, "warned"));
        var quiet = await ChipSharpCli.RunAsync("build", dll, "-t", "pico-warned", "--targets", targets, "-o",
            Path.Combine(_scratch, "quiet"), "--quiet-warnings");

        Assert.Equal(0, warned.ExitCode);
        Assert.Matches(@"^warning: GPIO 25 has a caveat on the target 'pico-warned': 2 places in the top-level statements " +
            @"\(IL_[0-9a-f]{4} and IL_[0-9a-f]{4}\)\. GPIO 25 is the LED: a test's caveat\.$", warned.Error.TrimEnd());
        Assert.Equal(Path.Combine(_scratch, "warned", "Warned.uf2"), BuildCliTests.Lines(warned.Output)[0]);
        Assert.Equal((0, ""), (quiet.ExitCode, quiet.Error));
        Assert.Equal(File.ReadAllBytes(Path.Combine(_scratch, "warned", "Warned.uf2")),
            File.ReadAllBytes(Path.Combine(_scratch, "quiet", "Warned.uf2")));
    }

    /// <summary>A program, compiled against ChipSharp.Hardware into Warned.dll.</summary>
    private string Dll(string source)
    {
        var dll = Path.Combine(_scratch, "Warned.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "Warned"));
        return dll;
    }

    private static string Regex(string text) => System.Text.RegularExpressions.Regex.Escape(text);
}
