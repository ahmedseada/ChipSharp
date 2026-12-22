using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Pin.Input(pin, Pull)</c> in the whole-program pass: every chip has a pull-up, but only a chip
/// whose target file says <c>"pullDown": true</c> has a pull-down, and <c>chipsharp check</c> refuses a constant
/// <c>Pull.Down</c> for the others.
/// </summary>
public sealed class PullCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    // pins 4-6 of every chip below but the STM8S103, whose TSSOP20 has no PA4-PA6 (chipsharp check refuses a constant pin
    // its chip's "ports" do not have): PC3-PC5 (19-21) there
    private static (int First, int Second, int Third) Pins(string? target) => target == "stm8s103-board" ? (19, 20, 21) : (4, 5, 6);

    private static string PullUpAndNone(string? target = null) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input({{Pins(target).Third}});
                Pin.Input({{Pins(target).First}}, Pull.None);
                Pin.Input({{Pins(target).Second}}, Pull.Up);
            }
        }
        """;

    private static string PullDown(string? target = null) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input({{Pins(target).Second}}, Pull.Down);
            }
        }
        """;

    [Theory]
    [InlineData("pico", true)]
    [InlineData("esp32c5-devkitc", true)]
    [InlineData("uno", false)]
    [InlineData("pfs154-bare", false)]
    [InlineData("stm8s103-board", false)]
    public void Only_a_chip_with_a_pull_down_lets_a_program_ask_for_one(string target, bool pullDown)
    {
        var description = Targets.Load(target);
        Assert.Equal(pullDown, description.HasCapability("pullDown"));

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(PullUpAndNone(target)), description).IsSupported);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(PullDown(target)), description);
        Assert.Equal(pullDown, analysis.IsSupported);
        if (!pullDown)
        {
            var lines = analysis.Groups.Select(group => group.Line).ToList();
            Assert.Contains(lines, line => line.StartsWith($"Pin.Input(pin, Pull.Down) needs a pull-down, and the target '{target}' has none (\"pullDown\": false)",
                StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_pull_that_is_not_a_constant_is_the_runtimes_to_check_and_a_program_without_a_target_may_use_any()
    {
        const string variable = """
            using ChipSharp.Hardware;
            class Program
            {
                static volatile int choice;

                static void Main()
                {
                    Pin.Input(5, (Pull)choice);
                }
            }
            """;

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(variable), Targets.Load("uno")).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(PullDown())).IsSupported);
    }
}
