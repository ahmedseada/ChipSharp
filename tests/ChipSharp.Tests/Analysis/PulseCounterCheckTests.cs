using System.Reflection;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Hardware;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's PulseCounter in the whole-program pass: a target without "pulseCounter" refuses the class,
/// saying where to look; a constant pin the target's "pinFunctions"."pulseCounter" does not list, and a constant Gate
/// output that is not one of the board's pins ("pin"), are found before the program runs.
/// </summary>
public sealed class PulseCounterCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>Every method of the class, on GPIO 18 (Gate's output GPIO 21).</summary>
    private const string EveryCall = """
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                PulseCounter.Open(18);
                var edges = PulseCounter.Read(18) + (uint)PulseCounter.Measure(18, 10_000);
                PulseCounter.Clear(18);
                if (PulseCounter.Gate(18, 21, 16, 1_000_000) && edges > 0)
                {
                    PulseCounter.Close(18);
                }
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_class_has_Open_Read_Clear_Measure_Gate_and_Close_with_ints_and_says_on_dotnet_that_it_runs_on_a_chip()
    {
        var methods = typeof(PulseCounter).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => $"{m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"))})")
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "Boolean Gate(Int32 pin, Int32 output, Int32 periods, Int32 timeoutMicroseconds)",
                "Int32 Measure(Int32 pin, Int32 microseconds)",
                "UInt32 Read(Int32 pin)",
                "Void Clear(Int32 pin)",
                "Void Close(Int32 pin)",
                "Void Open(Int32 pin)",
            ],
            methods);
        var failure = Assert.Throws<PlatformNotSupportedException>(() => PulseCounter.Open(18));
        Assert.Contains("PulseCounter.Open runs on a chip", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("host")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    public void A_target_without_a_counter_refuses_the_class_and_says_where_to_look(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(EveryCall), Targets.Load(target));

        var line = Assert.Single(analysis.Groups, group => group.Line.StartsWith("ChipSharp.Hardware.PulseCounter",
            StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.PulseCounter needs a counter of a pin's edges in hardware, and the target " +
            $"'{target}' has none (no \"pulseCounter\" in its file): 6 places in Program.Main()", line);
        Assert.EndsWith("Build the program for a chip that has one (docs/hardware/pulse-counter.md lists them). A slow " +
            "signal, a few kHz, can be counted in C# instead: Pin.WatchRising and an [Interrupt(Event.Pin)] method that " +
            "adds 1.", line);
    }

    [Fact]
    public void A_constant_pin_without_a_counter_or_a_gate_output_the_board_does_not_have_is_found_before_the_program_runs()
    {
        // a Pico whose file says GPIO 2-9 count; its "pin" list is the chip's, GPIO 0-29
        var target = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("pico-counting", """
                {
                  "inherits": "pico",
                  "capabilities": { "pulseCounter": 2 },
                  "pinFunctions": { "pulseCounter": [2, 3, 4, 5, 6, 7, 8, 9], "pin": [2, 3, 4, 5, 6, 7, 8, 9, 25] }
                }
                """))).Load("pico-counting");

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    PulseCounter.Open(9);
                    PulseCounter.Open(18);
                    PulseCounter.Gate(9, 25, 1, 1000);
                    PulseCounter.Gate(9, 21, 1, 1000);
                    PulseCounter.Read(1);
                }
            }
            """), target);

        Assert.Equal(
            [
                "Program.Main() at IL_0009 (call): GPIO 18 cannot be a pulse counter's input on the target 'pico-counting'. " +
                    "A pulse counter's input can be GPIO 2 to 9.",
                "Program.Main() at IL_0028 (call): GPIO 21 cannot be a pin a program uses on the target 'pico-counting'. " +
                    "A pin a program uses can be GPIO 2 to 9 or 25.",
                "Program.Main() at IL_002f (call): GPIO 1 cannot be a pulse counter's input on the target 'pico-counting'. " +
                    "A pulse counter's input can be GPIO 2 to 9.",
            ],
            analysis.Problems.Select(problem => problem.Line));
    }

    [Fact]
    public void The_targets_with_a_pulse_counter_are_the_chips_whose_runtime_has_one_and_their_boards()
    {
        var boards = Targets.Names.Select(Targets.Load).Where(target => HardwareContract.Has(target, "pulseCounter"))
            .Select(target => target.Name).Order(StringComparer.Ordinal);

        Assert.Equal(["esp32", "esp32-cam", "esp32-devkitc", "esp32c6", "esp32c6-supermini", "esp32s3", "esp32s3-devkitc",
            "esp32s3-n16r8", "pico", "pico-plus2", "pico-usb", "pico-w", "rp2040", "rp2040-w25q128", "rp2040-w25q128-usb",
            "rp2350", "rp2350-zero", "rp2350-zero-usb"],
            boards);

        // a board that inherits another keeps its pins: the N16R8 the DevKitC's, without the flash's and the octal
        // PSRAM's (GPIO 26-37)
        static int[] Counted(string target) => [.. Targets.Load(target).Settings["pinFunctions"]!["pulseCounter"]!
            .AsArray().Select(pin => pin!.GetValue<int>())];
        Assert.Equal(Counted("esp32s3-devkitc"), Counted("esp32s3-n16r8"));
        Assert.DoesNotContain(Counted("esp32s3-n16r8"), pin => pin is >= 26 and <= 37);
    }

    [Fact]
    public void On_the_ESP32_DevKitC_a_pin_the_board_keeps_cannot_count_and_an_input_only_pin_can()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    PulseCounter.Open(34);
                    PulseCounter.Open(7);
                    PulseCounter.Gate(34, 18, 16, 1000);
                }
            }
            """), Targets.Load("esp32-devkitc"));

        var problem = Assert.Single(analysis.Problems);
        Assert.StartsWith("Program.Main() at IL_0008 (call): GPIO 7 cannot be a pulse counter's input on the target " +
            "'esp32-devkitc'. A pulse counter's input can be GPIO 0 to 5, 12 to 19,", problem.Line);
    }

    [Fact]
    public void The_functions_are_the_contracts_section_the_native_codes_only_and_Measure_and_Gate_wait()
    {
        var section = HardwareContract.Functions.Where(f => f.Section == "Pulse counters").ToList();

        Assert.Equal(["ChipSharp_Runtime_PulseCounterOpen", "ChipSharp_Runtime_PulseCounterRead",
            "ChipSharp_Runtime_PulseCounterClear", "ChipSharp_Runtime_PulseCounterMeasure", "ChipSharp_Runtime_PulseCounterGate",
            "ChipSharp_Runtime_PulseCounterClose"], section.Select(f => f.Name));
        Assert.All(section, f => Assert.Equal(("pulseCounter", false), (f.Guard, f.Interpreter)));
        Assert.Equal([true, true, true, false, false, true], section.Select(f => f.Reentrant));
        Assert.Equal([HardwareType.Void, HardwareType.UInt32, HardwareType.Void, HardwareType.Int32, HardwareType.Int32,
            HardwareType.Void], section.Select(f => f.Returns));
    }
}
