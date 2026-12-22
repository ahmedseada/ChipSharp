using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The pins a target's chip has (<see cref="ChipPins"/>, from its file's <c>"ports"</c>: pin = port * 8 + bit), and what
/// chipsharp check says of a constant pin the chip does not have, where the target lists no pins for what the program does
/// with it ("pinFunctions"): every Padauk chip (the PMS150C has port A alone) and the STM8S103 (its TSSOP20's pins); a
/// target without "ports" (the Pico, the Uno, the PC) has nothing new. The PMS150C's other refusals (no pull-down, one
/// PWM output on PA3 or PA4, no ADC, no clock) word for word as wave 2's C2 gave them.
/// </summary>
public sealed class ChipPinsCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Constant pins some chip does not have, one a statement, at these IL offsets: 8 (IL_0001), 1 (IL_0008), 16 (IL_000f),
    /// -1 (IL_0015), 2 (IL_001d), 9 (IL_0024), 0 (IL_002a), and 4 watched (IL_0030).
    /// </summary>
    private const string Pins = """
        using ChipSharp.Hardware;

        Pin.Output(8);
        Pin.Write(1, true);
        Pin.Toggle(16);
        Pin.Read(-1);
        Pin.Input(2, Pull.Up);
        Pin.Low(9);
        Pin.Release(0);
        Pin.Watch(4);

        static partial class Program
        {
            [Interrupt(Event.Pin)]
            static void Changed()
            {
            }
        }
        """;

    private static readonly Dictionary<int, string> Places = new()
    {
        [8] = "IL_0001", [1] = "IL_0008", [16] = "IL_000f", [-1] = "IL_0015", [2] = "IL_001d", [9] = "IL_0024", [0] = "IL_002a",
        [4] = "IL_0030",
    };

    /// <summary>The pins each target's chip has, as check's message says them, and the constant pins it refuses.</summary>
    public static TheoryData<string, string, int[]> Refusals => new()
    {
        { "pms150c-bare", "Its chip has pins 0 (PA0) and 3 to 7 (PA3 to PA7).", [8, 1, 16, -1, 2, 9] },
        { "pms150c-bare-8mhz", "Its chip has pins 0 (PA0) and 3 to 7 (PA3 to PA7).", [8, 1, 16, -1, 2, 9] },
        { "pfs173-bare", "Its chip has pins 0 (PA0) and 3 to 15 (PA3 to PB7).", [1, 16, -1, 2] },
        { "pfs154-bare", "Its chip has pins 0 (PA0) and 3 to 15 (PA3 to PB7).", [1, 16, -1, 2] },
        {
            "stm8s103-board",
            "Its chip has pins 1 to 3 (PA1 to PA3), 12 (PB4), 13 (PB5), 19 to 23 (PC3 to PC7) and 25 to 30 (PD1 to PD6).",
            [8, 16, -1, 9, 0, 4]
        },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_constant_pin_the_chip_does_not_have_is_refused_naming_the_pins_it_has(string board, string has, int[] refused)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Pins), Targets.Load(board));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        var missing = lines.Where(line => line.Contains(" has no pin ", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            refused.Select(pin => $"the target '{board}' has no pin {pin}: 1 place in the top-level statements ({Places[pin]}). {has}"),
            missing);
        // a Padauk chip has PA4, but not as a pin the pin event watches: PA0 (and PB0 on a chip with port B)
        if (!refused.Contains(4))
        {
            var watched = Assert.Single(lines, line => line.StartsWith($"pin 4 (PA4) cannot be watched (the pin event) on the target '{board}'",
                StringComparison.Ordinal));
            Assert.EndsWith(Targets.Load(board).Settings["ports"]!["B"] is null
                ? "Watched (the pin event) can be pin 0 (PA0)." : "Watched (the pin event) can be pins 0 (PA0) or 8 (PB0).", watched);
        }

        Assert.Equal(missing.Count + (refused.Contains(4) ? 0 : 1), lines.Count);
    }

    [Fact]
    public void Every_pin_the_PMS150C_has_passes_as_a_constant_and_a_pin_known_only_as_it_runs_is_the_runtimes()
    {
        const string every = """
            using ChipSharp.Hardware;

            Pin.Output(0);
            Pin.Write(3, true);
            Pin.Toggle(4);
            Pin.Input(5);
            Pin.Input(6, Pull.Up);
            Pin.Low(7);
            Pin.Release(3);
            Pin.Watch(0);

            static partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(4);
            }
            """;
        // pin 12 by a number the program works out: the runtime's table has no pin there (a write does nothing)
        const string worked = """
            using ChipSharp.Hardware;

            for (var pin = 4; pin <= 12; pin += 8)
            {
                Pin.Output(pin);
                Pin.Toggle(pin);
            }
            """;

        foreach (var board in new[] { "pms150c-bare", "pms150c-bare-8mhz" })
        {
            var target = Targets.Load(board);
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(every), target);
            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(worked), target).IsSupported);
        }
    }

    /// <summary>A target whose file says no "ports" has nothing to hold a pin to: the rules it had before say what they said.</summary>
    [Fact]
    public void A_target_without_ports_says_nothing_new()
    {
        foreach (var board in new[] { "pico", "uno", "host" })
        {
            var lines = WholeProgramPass.Check(InterruptCheckTests.Load(Pins), Targets.Load(board)).Groups.Select(group => group.Line).ToList();
            Assert.DoesNotContain(lines, line => line.Contains(" has no pin ", StringComparison.Ordinal));
            Assert.Null(ChipPins.Of(Targets.Load(board)));
        }

        var uno = WholeProgramPass.Check(InterruptCheckTests.Load(Pins), Targets.Load("uno")).Groups.Select(group => group.Line);
        Assert.Contains(uno, line => line.StartsWith("GPIO -1 cannot be a pin a program uses on the target 'uno'", StringComparison.Ordinal));
        var pico = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            Pin.Output(8);
            Pin.Toggle(16);
            Pin.Watch(4);

            static partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(8);
            }
            """), Targets.Load("pico"));
        Assert.True(pico.IsSupported, pico.Summary);
    }

    [Fact]
    public void The_pins_a_chip_has_are_its_ports_bits_by_port_times_8_plus_bit()
    {
        int[] Range(int first, int last) => [.. Enumerable.Range(first, last - first + 1)];

        Assert.Equal([0, .. Range(3, 7)], ChipPins.Of(Targets.Load("pms150c-bare")));
        Assert.Equal([0, .. Range(3, 15)], ChipPins.Of(Targets.Load("pfs154-bare")));
        Assert.Equal([0, .. Range(3, 15)], ChipPins.Of(Targets.Load("pfs173-bare")));
        Assert.Equal([1, 2, 3, 12, 13, .. Range(19, 23), .. Range(25, 30)], ChipPins.Of(Targets.Load("stm8s103-board")));
        Assert.Null(ChipPins.Of(Targets.Load("pico")));
        Assert.Null(ChipPins.Of(Targets.Load("uno")));
    }

    /// <summary>Every target with "ports" names each pin its chip has ("pinNames"), and no other: the two say the same pins.</summary>
    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    [InlineData("stm8s103-board")]
    public void A_chips_pins_are_the_ones_its_file_names(string board)
    {
        var target = Targets.Load(board);

        var named = target.Settings["pinNames"]!.AsArray().Select((name, pin) => (Name: name!.GetValue<string>(), pin))
            .Where(pin => pin.Name.Length > 0).Select(pin => pin.pin);

        Assert.Equal(named, ChipPins.Of(target));
    }

    [Fact]
    public void A_board_that_takes_a_port_away_takes_its_pins_and_ports_not_shaped_so_are_an_error_that_shows_the_form()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("bad-ports", """{ "name": "bad-ports", "inherits": "pfs154-bare", "ports": { "A": { "pins": [0, 3, 9] } } }"""),
            ("no-port-b", """{ "name": "no-port-b", "inherits": "stm8s103-board", "ports": { "B": null } }""")));

        Assert.Equal("Target 'bad-ports': 'ports.A' must give each port of the chip by its letter with the bits of it that are " +
            "pins, 0 to 7, e.g. \"ports\": { \"A\": { \"pins\": [0, 3, 4, 5, 6, 7] } } (pin numbers are port * 8 + bit).",
            Assert.Throws<ChipSharpException>(() => ChipPins.Of(targets.Load("bad-ports"))).Message);
        Assert.Equal([1, 2, 3, 19, 20, 21, 22, 23, 25, 26, 27, 28, 29, 30], ChipPins.Of(targets.Load("no-port-b")));
    }

    [Fact]
    public void A_pin_the_chip_does_not_have_is_named_by_its_number_alone()
    {
        Assert.Equal("pin 8", PinNames.Number(Targets.Load("pms150c-bare"), 8));
        Assert.Equal("pin 3 (PA3)", PinNames.Number(Targets.Load("pfs154-bare"), 3));
        Assert.Equal("pin 12 (PB4)", PinNames.Number(Targets.Load("pfs173-bare"), 12));
        Assert.Equal("GPIO 40", PinNames.Number(Targets.Load("pico"), 40));
    }

    [Fact]
    public void Check_says_what_else_the_PMS150C_does_not_have_a_pull_down_a_PWM_output_off_PA3_and_PA4_an_ADC_and_a_clock()
    {
        const string source = """
            using System.Diagnostics;
            using ChipSharp.Hardware;

            long started = Stopwatch.GetTimestamp();
            Pin.Input(0, Pull.Down);
            Pwm.Output(3, 1000);
            Pwm.Output(4, 1000);
            Pwm.Output(10, 1000);
            int level = Adc.Read(3);
            Pin.Write(4, level > 0 || started > 0);
            """;

        foreach (var board in new[] { "pms150c-bare", "pms150c-bare-8mhz" })
        {
            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(board));

            Assert.False(analysis.IsSupported);
            var lines = analysis.Groups.Select(group => group.Line).ToList();
            Assert.Contains(lines, line => line.StartsWith(
                $"Pin.Input(pin, Pull.Down) needs a pull-down, and the target '{board}' has none (\"pullDown\": false)", StringComparison.Ordinal));
            var pwm = Assert.Single(lines, line => line.StartsWith($"GPIO 10 cannot be a PWM output on the target '{board}'", StringComparison.Ordinal));
            Assert.EndsWith("A PWM output can be pins 3 (PA3) or 4 (PA4).", pwm);
            Assert.Contains(lines, line => line.StartsWith(
                $"System.Diagnostics.Stopwatch.GetTimestamp() needs a clock, and the target '{board}' has none", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("Adc", StringComparison.Ordinal) && line.Contains($"'{board}'", StringComparison.Ordinal));
            // PA3 and PA4 are its PWM pins: no line of theirs (nor of PA0, which it has)
            Assert.DoesNotContain(lines, line => line.Contains(" no pin ", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, line => line.StartsWith("pin 3 (PA3) cannot", StringComparison.Ordinal)
                || line.StartsWith("pin 4 (PA4) cannot", StringComparison.Ordinal));
        }
    }
}
