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
/// the file keeps its uses and may take one back (null). The Pico W refuses its radio's pins (GPIO 23, 24, 25 and 29)
/// for every function, saying what each is.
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

    [Fact]
    public void The_Pico_W_refuses_its_radios_pins_for_every_function_saying_what_each_is_and_the_Pico_has_them()
    {
        var targets = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets"));
        const string Program = """
            Pin.Output(25);
            Pin.Input(23);
            Pin.Watch(24);
            Adc.Input(29);
            Pwm.Output(29, 1000);
            PulseCounter.Open(24);
            Uart.Open(1, 24, 25, 9600);
            Uart.Open(0, 0, 29, 9600);
            I2c.Open(0, 24, 25, 100_000);
            Spi.Open(0, 22, 23, 20, 1_000_000, 0);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(22);
            """;

        var messages = Messages(Check(targets.Load("pico-w"), Program));

        const string Cs = "GPIO 25 is the CYW43 radio's SPI chip select (WL_CS), not an LED: the Pico W's LED is on the radio.";
        const string Clk = "GPIO 29 is the CYW43 radio's SPI clock (WL_CLK); its VSYS/3 input reads only while the radio is idle.";
        const string Data = "GPIO 24 is the CYW43 radio's SPI data and interrupt line (WL_D).";
        Assert.Equal(
            [
                $"GPIO 24 is not an SDA pin of I2C bus 0 (I2c.Open's sda) on target 'pico-w'. {Data} Its SDA pins are GPIO 0, " +
                    "4, 8, 12, 16, 20 and 28.",
                $"GPIO 25 is not an SCL pin of I2C bus 0 (I2c.Open's scl) on target 'pico-w'. {Cs} Its SCL pins are GPIO 1, 5, " +
                    "9, 13, 17 and 21.",
                "GPIO 23 is not a TX pin of SPI bus 0 (Spi.Open's tx) on target 'pico-w'. GPIO 23 is the CYW43 radio's power " +
                    "switch (WL_ON). Its TX pins are GPIO 3, 7 and 19 (-1 for none).",
                $"GPIO 25 cannot be a pin a program uses on the target 'pico-w'. {Cs} A pin a program uses can be GPIO 0 to 22 " +
                    "or 26 to 28.",
                "GPIO 23 cannot be a pin a program uses on the target 'pico-w'. GPIO 23 is the CYW43 radio's power switch " +
                    "(WL_ON). A pin a program uses can be GPIO 0 to 22 or 26 to 28.",
                $"GPIO 24 cannot be watched (the pin event) on the target 'pico-w'. {Data} Watched (the pin event) can be GPIO " +
                    "0 to 22 or 26 to 28.",
                $"GPIO 29 cannot be an analog input on the target 'pico-w'. {Clk} An analog input can be GPIO 26 to 28.",
                $"GPIO 29 cannot be a PWM output on the target 'pico-w'. {Clk} A PWM output can be GPIO 0 to 22 or 26 to 28.",
                $"GPIO 24 cannot be a pulse counter's input on the target 'pico-w'. {Data} A pulse counter's input can be " +
                    "GPIO 0 to 22 or 26 to 28.",
                $"GPIO 24 cannot be UART1's TX on the target 'pico-w'. {Data} UART1's TX can be GPIO 4, 8 or 20.",
                $"GPIO 29 cannot be UART0's RX on the target 'pico-w'. {Clk} UART0's RX can be GPIO 1, 13 or 17.",
            ],
            messages);

        // the Pico's own pins 23-29 stay a program's (its LED on 25), and the Pico W's others are
        Assert.True(Check(targets.Load("pico"), Program).IsSupported);
        Assert.True(Check(targets.Load("pico-w"), """
            Pin.Output(22);
            Pin.Watch(26);
            Adc.Input(28);
            Uart.Open(1, 20, 21, 9600);
            I2c.Open(1, 26, 27, 100_000);
            Spi.Open(1, 26, 27, 28, 1_000_000, 0);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(22);
            """).IsSupported);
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
