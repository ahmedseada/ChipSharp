using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's calls for timing-critical lines in the whole-program pass: <c>Interrupts.Off</c> and
/// <c>Restore</c>, <c>Pin.Low</c> and <c>Pin.Release</c> are every chip's; <c>Pin.PulseIn</c> needs a runtime that times
/// pulses (<c>"pulseIn": true</c>), which the PFS154's and the PC's are not, and it waits, so a handler cannot call it.
/// </summary>
public sealed class TimingCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    // PC0 (16) on the CH32V003, PB5 (13, the board's LED) on the STM8S103, whose TSSOP20 has no PA4 (chipsharp check
    // refuses a constant pin its chip's "ports" do not have), a pin of every other chip below (GPIO 4, D4, PA4)
    private static string Slot(int line) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Release({{line}});
                int state = Interrupts.Off();
                Pin.Low({{line}});
                Pin.Release({{line}});
                bool bit = Pin.Read({{line}});
                Interrupts.Restore(state);
                if (bit)
                {
                    Pin.Low({{line}});
                }
            }
        }
        """;

    private static string Pulse(int line) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input({{line}});
                if (Pin.PulseIn({{line}}, true, 30000) > 0)
                {
                    Pin.Low({{line}});
                }
            }
        }
        """;

    private static int LineOf(string target) => target switch
    {
        "ch32v003-evt" => 16,
        "stm8s103-board" => 13,
        _ => 4,
    };

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("nano")]
    [InlineData("ch32v003-evt")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("stm8s103-board")]
    [InlineData("pfs154-bare")]
    public void Every_chip_has_interrupts_off_and_the_open_drain_pins(string target)
    {
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Slot(LineOf(target))), Targets.Load(target)).IsSupported);
    }

    [Theory]
    [InlineData("pico", true)]
    [InlineData("uno", true)]
    [InlineData("nano", true)]
    [InlineData("ch32v003-evt", true)]
    [InlineData("esp32c5-devkitc", true)]
    [InlineData("esp32-devkitc", true)]
    [InlineData("esp32s3-devkitc", true)]
    [InlineData("stm8s103-board", true)]
    [InlineData("pfs154-bare", false)]
    [InlineData("host", false)]
    public void Only_a_runtime_that_times_pulses_lets_a_program_call_PulseIn(string target, bool pulseIn)
    {
        var description = Targets.Load(target);
        Assert.Equal(pulseIn, description.HasCapability("pulseIn"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Pulse(LineOf(target))), description);

        Assert.Equal(pulseIn, analysis.IsSupported);
        if (!pulseIn)
        {
            // on the PC the program's other pins are refused too, in a line of their own (wave 2's PC delays: Pin and
            // Registers need a chip's pins and registers); PulseIn is in its own line alone
            var groups = analysis.Groups.Select(group => group.Line).ToList();
            Assert.Equal(target == "host" ? 2 : 1, groups.Count);
            Assert.Equal(
                $"Pin.PulseIn needs the runtime's timing of a pulse, and the target '{target}' has none (no " +
                    "\"pulseIn\": true in its file): 1 place in Program.Main() (IL_000d). Time the pulse in C#: loop " +
                    "on Pin.Read until each edge, take Stopwatch.GetTimestamp() there, and give up after a while; or " +
                    "build the program for a chip that has it, e.g. with -t uno.",
                Assert.Single(groups, line => line.StartsWith("Pin.PulseIn ", StringComparison.Ordinal)));
            if (target == "host")
            {
                Assert.Equal("ChipSharp.Hardware.Pin needs a chip's pins, and the target 'host' has none: 2 places in " +
                    "Program.Main() (IL_0001 and IL_0016). Pins are a chip's, not a PC's: build the program for a chip, e.g. " +
                    "with -t pico.", Assert.Single(groups, line => line.StartsWith("ChipSharp.Hardware.Pin ", StringComparison.Ordinal)));
            }
        }
    }

    [Fact]
    public void A_program_checked_without_a_target_may_call_every_one()
    {
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Slot(4))).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Pulse(4))).IsSupported);
    }

    [Fact]
    public void A_handler_may_turn_interrupts_off_and_drive_a_line_but_not_time_a_pulse()
    {
        const string source = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int width;

                static void Main()
                {
                    Pin.Input(4);
                    Pin.Watch(4);
                    while (true)
                    {
                    }
                }

                [Interrupt(Event.Pin)]
                static void Changed()
                {
                    int state = Interrupts.Off();
                    Pin.Low(5);
                    Pin.Release(5);
                    Interrupts.Restore(state);
                    width = Pin.PulseIn(4, false, 100);
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load("pico"));

        Assert.False(analysis.IsSupported);
        Assert.Equal(
            [
                "Program.Changed() at IL_001a (call): an interrupt handler cannot time a pulse (Pin.PulseIn). It waits " +
                    "for the pulse, up to its timeout, and every other event waits with it: call it in Main, or time the " +
                    "pulse's edges in the [Interrupt(Event.Pin)] method with Stopwatch.GetTimestamp().",
            ],
            analysis.Problems.Select(problem => problem.Line));
    }

    [Fact]
    public void A_constant_pin_of_Low_Release_or_PulseIn_is_held_to_the_boards_pins_as_Pins_others_are()
    {
        // GPIO 13 is one the ESP32-C5-DevKitC keeps for itself: not in its "pinFunctions.pin"
        const string source = """
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Pin.Low(13);
                    Pin.Release(13);
                    if (Pin.PulseIn(13, true, 1000) > 0)
                    {
                        Pin.Low(4);
                    }
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load("esp32c5-devkitc"));

        Assert.False(analysis.IsSupported);
        var problems = analysis.Problems.Select(problem => problem.Line).ToList();
        Assert.Equal(3, problems.Count);
        Assert.All(problems, line => Assert.Contains("13 cannot be a pin a program uses", line));
    }
}
