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
/// ChipSharp.Hardware call is given as a constant, by any function, is a warning, no problem (the program compiles),
/// one group a pin with its places, which <c>chipsharp check</c> and <c>build</c> print on standard error as
/// "warning: ...", and <c>--quiet-warnings</c> leaves out. A board file that inherits the target's drops one with null.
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
        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32-devkitc"), """
            Pin.Output(2);
            Pin.Input(0, Pull.Up);
            Uart.Open(1, 12, 13, 9600);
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
        const string Program = """
            Spi.Open(0, 14, 13, 12, 1_000_000, 0);
            Adc.Input(13);
            PulseCounter.Open(15);
            Pwm.Output(4, 1000);
            Pin.Output(33);
            """;

        var analysis = PinUseCheckTests.Check(Shipped.Load("esp32-cam"), Program);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems));
        Assert.Equal(["GPIO 14", "GPIO 13", "GPIO 12", "GPIO 15", "GPIO 4"], analysis.WarningGroups.Select(group => group.Api));
        Assert.Contains("2 places", analysis.WarningGroups[1].Line, StringComparison.Ordinal);
        Assert.EndsWith("GPIO 13 is the microSD slot's D3: a card in the slot is on it.", analysis.WarningGroups[1].Line);
        Assert.EndsWith("GPIO 4 is the microSD slot's D1 and the flash LED's switch: a card in the slot is on it, and high " +
            "lights the bright flash LED.", analysis.WarningGroups[4].Line);
        Assert.Empty(PinUseCheckTests.Check(Shipped.Load("pico"), Program).Warnings);
    }

    [Theory]
    [InlineData("esp32c3-supermini", "GPIO 8 is the board's blue LED (lit when low) and a strapping pin")]
    [InlineData("esp32c6-supermini", "GPIO 8 is the RGB LED's data pin (a WS2812, which takes what a program drives as colors)")]
    public void The_SuperMinis_BOOT_and_LED_pins_are_warnings(string board, string led)
    {
        var analysis = PinUseCheckTests.Check(Shipped.Load(board), """
            Pin.Input(9, Pull.Up);
            Pin.Output(8);
            Pin.Output(3);
            """);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems));
        Assert.Equal(["GPIO 9", "GPIO 8"], analysis.WarningGroups.Select(group => group.Api));
        Assert.EndsWith("GPIO 9 is the BOOT button (to GND) and a strapping pin: held low at reset, it starts the ROM's " +
            "download mode instead of the program, and an output on it fights the button.", analysis.WarningGroups[0].Line);
        Assert.Contains(led, analysis.WarningGroups[1].Line, StringComparison.Ordinal);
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
        Assert.Equal("Target 'odd-esp32': 'pinWarnings' must be an object of texts by pin number, each completing \"GPIO 26 " +
            "is ...\", e.g. { \"2\": \"a strapping pin: ...\" }.", error.Message);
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
