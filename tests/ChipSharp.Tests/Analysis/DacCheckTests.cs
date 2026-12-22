using System.Reflection;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Hardware;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Dac</c> in the whole-program pass: only a target whose file gives it DAC outputs
/// (<c>"dac": 2</c>: the ESP32's, the STM32H743's) lets a program call it, on the pins its <c>"pinFunctions"</c> gives
/// <c>"dac"</c> and, for a constant <c>Write</c>, with a step its <c>"dac.value"</c> holds; <c>chipsharp check</c>
/// refuses it on every other board, and the ESP32-CAM's camera pins.
/// </summary>
public sealed class DacCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The boards whose chip has a DAC, with its pins and highest step.</summary>
    private static readonly Dictionary<string, (int[] Pins, int Highest)> WithDac = new()
    {
        ["esp32-devkitc"] = ([25, 26], 255),
        ["weact-h743"] = ([4, 5], 4095),
        ["weact-h743-usb"] = ([4, 5], 4095),
        // the STM32H743 Ethernet boards (native Ethernet B): the chip's DAC1 on PA4 and PA5, which their ports leave free
        ["nucleo-h743zi2"] = ([4, 5], 4095),
        ["weact-h743-lan8720"] = ([4, 5], 4095),
    };

    /// <summary>Every member once, on <paramref name="pin"/>, with a step and volts that are not constants.</summary>
    private static string EveryCall(int pin) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int step = 100;
            static volatile float volts = 1.5f;

            static void Main()
            {
                Dac.Output({{pin}});
                Dac.Write({{pin}}, step);
                Dac.Volts({{pin}}, volts);
                Dac.Stop({{pin}});
            }
        }
        """;

    [Fact]
    public void The_class_is_Output_Write_Volts_and_Stop_with_ints_and_a_double_and_runs_only_on_a_chip()
    {
        var methods = typeof(Dac).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

        Assert.Equal(["Output(Int32 pin)", "Stop(Int32 pin)", "Volts(Int32 pin, Double volts)", "Write(Int32 pin, Int32 value)"],
            methods.Select(m => $"{m.Name}({string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"))})")
                .Order(StringComparer.Ordinal));
        (string Name, Action Call)[] calls =
        [
            ("Dac.Output", () => Dac.Output(25)), ("Dac.Write", () => Dac.Write(25, 1)), ("Dac.Volts", () => Dac.Volts(25, 1)),
            ("Dac.Stop", () => Dac.Stop(25)),
        ];
        Assert.All(calls, call => Assert.StartsWith($"ChipSharp.Hardware.{call.Name} runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(call.Call).Message, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_board_without_a_DAC_refuses_Dac_at_each_place_that_calls_it_saying_which_chips_have_one()
    {
        var boards = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(Path.GetFileNameWithoutExtension).Where(name => !WithDac.ContainsKey(name!) && name is not ("esp32-cam" or "wt32-eth01" or "olimex-esp32-poe")).ToList();
        Assert.Contains("pico", boards);
        Assert.Contains("esp32s3-devkitc", boards);
        Assert.Contains("host", boards);

        Assert.All(boards, name =>
        {
            var target = Targets.Load(name!);
            Assert.False(target.Capabilities.ContainsKey("dac"), name);

            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall(25)), target);

            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Dac", StringComparison.Ordinal)).Line;
            Assert.StartsWith($"ChipSharp.Hardware.Dac needs analog outputs (a DAC), and the target '{name}' has none: 4 " +
                "places in Program.Main", line);
            Assert.EndsWith("Build the program for a chip that has one: the original ESP32 (-t esp32-devkitc: GPIO 25 and 26) " +
                "or the STM32H743 (-t weact-h743: PA4 and PA5). Elsewhere a PWM output through an RC filter makes a voltage " +
                "too (Pwm), or a DAC chip on a bus: an MCP4822 on SPI, which ChipSharp.Components' Mcp4822 drives, or an " +
                "MCP4725 on I2C.", line);
        });
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("weact-h743")]
    public void A_board_with_a_DAC_takes_its_DAC_pins_and_refuses_any_other_given_as_a_constant(string name)
    {
        var target = Targets.Load(name);
        var (pins, _) = WithDac[name];
        Assert.Equal("2", target.Capabilities["dac"]);

        Assert.All(pins, pin => Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall(pin)), target).IsSupported));

        var wrong = pins[0] + 2; // GPIO 27, PA6
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall(wrong)), target);
        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.Contains("cannot be a DAC output on the target", line);
        Assert.Contains("4 places in Program.Main", line);
        Assert.EndsWith(name == "esp32-devkitc" ? "A DAC output can be GPIO 25 or 26."
            : "A DAC output can be pins 4 (PA4) or 5 (PA5).", line);

        // a pin that is not a constant is the runtime's to check
        var any = EveryCall(pins[0]).Replace($"Dac.Output({pins[0]})", "Dac.Output(step)", StringComparison.Ordinal);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(any), target).IsSupported);
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("weact-h743")]
    public void A_constant_step_outside_the_DACs_is_refused_and_the_highest_taken(string name)
    {
        var target = Targets.Load(name);
        var (pins, highest) = WithDac[name];
        string Writes(int value) => EveryCall(pins[0]).Replace("Dac.Write(" + pins[0] + ", step)",
            $"Dac.Write({pins[0]}, {value})", StringComparison.Ordinal);

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Writes(highest)), target).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Writes(0)), target).IsSupported);
        foreach (var value in new[] { highest + 1, -1 })
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Writes(value)), target);
            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups).Line;
            Assert.StartsWith($"a DAC value of {value} (Dac.Write's value) is not a step the target '{name}' makes: 1 place in " +
                "Program.Main", line);
            Assert.EndsWith($"Its steps are 0 (0 V) to {highest}; Dac.Volts takes volts and gives the nearest step.", line);
        }
    }

    [Theory]
    [InlineData("wt32-eth01")]
    [InlineData("olimex-esp32-poe")]
    public void The_Ethernet_boards_have_the_ESP32s_DACs_but_no_pin_for_them_their_PHY_has_both(string board)
    {
        var target = Targets.Load(board);
        Assert.Equal("2", target.Capabilities["dac"]);

        foreach (var pin in new[] { 25, 26 })
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall(pin)), target);
            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups).Line;
            Assert.StartsWith($"GPIO {pin} cannot be a DAC output on the target '{board}'", line);
            Assert.EndsWith($"GPIO {pin} is the Ethernet PHY's {(pin == 25 ? "RXD0" : "RXD1")}. No pin of the target can be a " +
                "DAC output.", line);
        }
    }

    [Fact]
    public void The_ESP32_CAM_has_the_ESP32s_DACs_but_no_pin_for_them_its_camera_has_both()
    {
        var target = Targets.Load("esp32-cam");
        Assert.Equal("2", target.Capabilities["dac"]);

        foreach (var pin in new[] { 25, 26 })
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall(pin)), target);
            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups).Line;
            Assert.StartsWith($"GPIO {pin} cannot be a DAC output on the target 'esp32-cam'", line);
            Assert.EndsWith($"GPIO {pin} is the camera's {(pin == 25 ? "VSYNC" : "SIOD")}. No pin of the target can be a DAC " +
                "output.", line);
        }
    }
}
