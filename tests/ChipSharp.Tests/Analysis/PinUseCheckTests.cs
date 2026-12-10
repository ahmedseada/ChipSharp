using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// A board file's <c>"pinUses"</c>, what a pin is on the board (the text that completes "GPIO 26 is ..."), by pin number:
/// every refusal of the pin, by its "pinFunctions" or by a bus's pins, gives it as its reason, after the heading and
/// before the pins that can; <c>"pinNames"</c> stays the labels the board prints, as "pin 18 (A4)". A board that inherits
/// the file keeps its uses and may take one back (null).
/// </summary>
public sealed class PinUseCheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void A_refused_pin_says_what_it_is_on_the_board_and_a_pin_without_a_use_says_nothing_more()
    {
        // a Pico whose file keeps GPIO 2-9 for programs and says what GPIO 23 and 25 are
        var analysis = Check(Board("""
            {
              "inherits": "pico",
              "pinFunctions": { "pin": [2, 3, 4, 5, 6, 7, 8, 9], "adc": [26, 27, 28] },
              "pinUses": { "23": "the SMPS's power-save input", "25": "the LED's switch" }
            }
            """), """
            Pin.Output(25);
            Pin.Output(24);
            Adc.Input(23);
            I2c.Open(1, 25, 23, 100_000);
            """);

        // the buses' rules come first, then the pins'
        Assert.Equal(
            [
                "GPIO 25 is not an SDA pin of I2C bus 1 (I2c.Open's sda) on target 'pico-uses'. GPIO 25 is the LED's switch. " +
                    "Its SDA pins are GPIO 2, 6, 10, 14, 18, 22 and 26.",
                "GPIO 25 cannot be a pin a program uses on the target 'pico-uses'. GPIO 25 is the LED's switch. A pin a " +
                    "program uses can be GPIO 2 to 9.",
                "GPIO 24 cannot be a pin a program uses on the target 'pico-uses'. A pin a program uses can be GPIO 2 to 9.",
                "GPIO 23 cannot be an analog input on the target 'pico-uses'. GPIO 23 is the SMPS's power-save input. An " +
                    "analog input can be GPIO 26 to 28.",
            ],
            Messages(analysis));
    }

    [Fact]
    public void The_uses_are_reasons_and_the_names_labels_and_a_board_that_inherits_them_may_take_one_back()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("uno-uses", """{ "inherits": "uno", "pinFunctions": { "pin": [2, 3, 4] }, "pinUses": { "13": "the LED", "0": "the console's RX" } }"""),
            ("uno-fewer", """{ "inherits": "uno-uses", "pinUses": { "13": null } }""")));

        // the Uno's labels name the pin, its use says why
        Assert.Equal(
            ["pin 13 (D13) cannot be a pin a program uses on the target 'uno-uses'. pin 13 (D13) is the LED. A pin a program " +
                "uses can be pins 2 to 4 (D2 to D4)."],
            Messages(Check(targets.Load("uno-uses"), "Pin.Output(13);")));
        Assert.Equal(
            ["pin 13 (D13) cannot be a pin a program uses on the target 'uno-fewer'. A pin a program uses can be pins 2 to 4 " +
                "(D2 to D4)."],
            Messages(Check(targets.Load("uno-fewer"), "Pin.Output(13);")));
        Assert.Equal("the console's RX", PinNames.Use(targets.Load("uno-fewer"), 0));
        Assert.Null(PinNames.Use(targets.Load("uno"), 13));
    }

    [Theory]
    [InlineData("""["", "the LED"]""")]
    [InlineData("""{ "D13": "the LED" }""")]
    [InlineData("""{ "13": 5 }""")]
    public void Uses_that_are_not_texts_by_pin_number_are_an_error_in_the_target_file(string uses)
    {
        var target = Board($$"""{ "inherits": "pico", "pinFunctions": { "pin": [2] }, "pinUses": {{uses}} }""");

        var error = Assert.Throws<ChipSharpException>(() => Check(target, "Pin.Output(13);"));
        Assert.Equal("Target 'pico-uses': 'pinUses' must be an object of texts by pin number, each completing \"GPIO 26 " +
            "is ...\", e.g. { \"26\": \"the camera's SIOD\" }.", error.Message);
    }

    /// <summary>The target "pico-uses", from <paramref name="json"/>, beside the shipped targets.</summary>
    private TargetDescription Board(string json) =>
        new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"), ("pico-uses", json))).Load("pico-uses");

    /// <summary>The check of top-level statements that use ChipSharp.Hardware, for <paramref name="target"/>.</summary>
    internal static AnalysisResult Check(TargetDescription target, string statements) =>
        WholeProgramPass.Check(InterruptCheckTests.Load($"using ChipSharp.Hardware;\n\n{statements}\n"), target);

    /// <summary>Each problem's message: its line without the place.</summary>
    internal static IReadOnlyList<string> Messages(AnalysisResult analysis) =>
        [.. analysis.Problems.Select(problem => problem.Line[(problem.Line.IndexOf("): ", StringComparison.Ordinal) + 3)..])];
}
