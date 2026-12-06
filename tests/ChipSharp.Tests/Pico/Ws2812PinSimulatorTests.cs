using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it, on the
/// simulated Pico: rp2040js's PIO, run by tools/rp2040-sim cycle by cycle of the 125 MHz clock (pio.mjs), drives the
/// pins, and the simulator's WS2812 chain on each (--pin, tools/rp2040-sim/devices/ws2812-pin.mjs) decodes their edges
/// back into the LEDs' colours and holds every high and low against the datasheets' tables. The example pico-ws2812 as
/// its README builds it; a program of five chains at once (an RGB one, an SK6812RGBW one, the earlier WS2812B's timing,
/// and two on Bitstream itself, the fifth PIO1's), every bit within the tables; bits outside them, which the chain
/// reports; and the runtime's messages for a pin, times or a ninth pin it does not take, and a write before Open.
/// </summary>
public sealed partial class Ws2812PinSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    [RunsLong]
    public async Task The_example_runs_a_red_dot_along_the_strip_with_every_bit_within_the_tables()
    {
        var project = ExampleProjects.Project("pico-ws2812");
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "pico", "-o",
            Path.Combine(_scratch, "pico"));
        Assert.True(exitCode == 0, error);
        var uf2 = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[0];

        var run = await Rp2040Simulator.RunAsync(uf2, 700, "--pin", "2=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        // the RP2040's 288 and 624 ns of a 1248 ns bit (a divider of 6, parts of 6, 7 and 13 cycles)
        Assert.Equal(["WS2812 GPIO2 bits: 0 is 288/960 ns, 1 is 624/624 ns"], After(run, "WS2812 GPIO2 bits"));
        Assert.Empty(After(run, "WS2812 GPIO2 a "));
        string[] frames =
        [
            "400000 00000a 00000a 00000a 00000a 00000a 00000a 00000a",
            "00000a 400000 00000a 00000a 00000a 00000a 00000a 00000a",
            "00000a 00000a 400000 00000a 00000a 00000a 00000a 00000a",
            "00000a 00000a 00000a 400000 00000a 00000a 00000a 00000a",
        ];
        Assert.Equal(frames.Select(frame => "WS2812 GPIO2 " + frame), Frames(run, 2));

        // a frame every 200 ms and the time 24 bytes and the reset take
        var times = FrameTimes(run, 2);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 200.2, 201));
    }

    /// <summary>Five chains at once: the fifth bit stream is PIO1's first state machine.</summary>
    internal const string Strips = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Span<byte> rgb = stackalloc byte[4 * Ws2812Pin.BytesPerLed];
        var strip = new Ws2812Pin(2, rgb);
        strip.Set(0, 255, 0, 0);
        strip.Brightness = 64;
        strip.Set(1, 0, 255, 0);
        strip.Set(3, 0, 0, 255);
        strip.Set(4, 255, 255, 255);                 // outside the chain: nothing
        strip.Show();
        strip.Brightness = 255;
        strip.Fill(0x12, 0x34, 0x56);
        strip.Show();
        strip.Clear();
        strip.Show();

        Span<byte> white = stackalloc byte[2 * Ws2812Pin.BytesPerRgbwLed];
        var lamp = new Ws2812Pin(3, white, Ws2812Order.Rgbw);
        lamp.Fill(10, 20, 30, 40);
        lamp.Set(1, 1, 2, 3, 255);
        lamp.Show();

        Span<byte> one = stackalloc byte[Ws2812Pin.BytesPerLed];
        var earlier = new Ws2812Pin(4, one, Ws2812Order.Grb, Ws2812Timing.Classic);
        earlier.Set(0, 1, 2, 3);
        earlier.Show();

        Bitstream.Open(5, 300, 625, 1250, 300_000);
        Bitstream.Open(6, 300, 625, 1250, 300_000);
        Span<byte> grb = stackalloc byte[3];
        grb[0] = 0x01;
        grb[1] = 0x80;
        grb[2] = 0xff;
        Bitstream.Write(6, grb);
        Bitstream.Write(5, grb);
        """;

    /// <summary>The simulator's chains on the five pins.</summary>
    internal static readonly string[] Chains =
    [
        "--pin", "2=ws2812", "--pin", "3=sk6812rgbw", "--pin", "4=ws2812-classic", "--pin", "5=ws2812", "--pin", "6=ws2812",
    ];

    /// <summary>What each chain shows, in order.</summary>
    internal static readonly string[] Shown =
    [
        "WS2812 GPIO2 ff0000 004000 000000 000040",  // red; then at 64 / 256: green, nothing, blue
        "WS2812 GPIO2 123456 123456 123456 123456",
        "WS2812 GPIO2 000000 000000 000000 000000",
        "SK6812RGBW GPIO3 0a141e28 010203ff",
        "WS2812 GPIO4 010203",
        "WS2812 GPIO6 8001ff",                        // green 0x01, red 0x80, blue 0xff
        "WS2812 GPIO5 8001ff",
    ];

    [SimulatorFact]
    public async Task Five_chains_at_once_show_their_colours_with_every_bit_within_the_tables()
    {
        var program = PicoBuild.Build(Strips, "Ws2812Pins", _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 100, Chains);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Shown, Frames(run));
        Assert.DoesNotContain(Timed(run), line => line.Text.Contains(" wants ", StringComparison.Ordinal));
        Assert.Equal("WS2812 GPIO2 bits: 0 is 288/960 ns, 1 is 624/624 ns", After(run, "WS2812 GPIO2 bits")[0]);
        Assert.Equal(["SK6812RGBW GPIO3 bits: 0 is 288/960 ns, 1 is 624/624 ns"], After(run, "SK6812RGBW GPIO3 bits"));
        // the earlier WS2812B's 400 and 800 ns of a 1240 ns bit (a divider of 5, parts of 10, 10 and 11 cycles)
        Assert.Equal(["WS2812 GPIO4 bits: 0 is 400/840 ns, 1 is 800/440 ns"], After(run, "WS2812 GPIO4 bits"));
    }

    [SimulatorFact]
    public async Task The_chain_reports_bits_outside_the_datasheets_times()
    {
        var program = PicoBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            // a 0 high 192 ns and low 1792, a 1 high 1088 and low 896 (200, 1100 and 2000 ns asked for)
            Bitstream.Open(7, 200, 1100, 2000, 300_000);
            Span<byte> grb = stackalloc byte[3];
            grb[0] = 0xf0;
            grb[2] = 0xff;
            Bitstream.Write(7, grb);
            """, "Ws2812OutOfTime", _scratch, NoHeap);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 20, "--pin", "7=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["WS2812 GPIO7 00f0ff"], Frames(run, 7));
        Assert.Equal(
            [
                "WS2812 GPIO7 a 1 is high 1088 ns: a WS2812B-V5 wants high 580 to 1000 ns",
                "WS2812 GPIO7 a 1 is high 1088 ns: a SK6812 wants high 450 to 750 ns",
                "WS2812 GPIO7 a 1 is low 896 ns: a SK6812 wants low 450 to 750 ns",
                "WS2812 GPIO7 a 0 is high 192 ns: a WS2812B-V5 wants high 220 to 380 ns",
                "WS2812 GPIO7 a 0 is low 1792 ns: a WS2812B-V5 wants low 580 to 1000 ns",
                "WS2812 GPIO7 a 0 is low 1792 ns: a SK6812 wants low 750 to 1050 ns",
            ],
            After(run, "WS2812 GPIO7 a "));
    }

    [SimulatorTheory]
    [InlineData("Span<byte> one = stackalloc byte[3];\nBitstream.Write(5, one);",
        "System.InvalidOperationException: GPIO 5 is not a bit stream: call Bitstream.Open(5, zeroHigh, oneHigh, period, " +
        "reset) first.")]
    [InlineData("Bitstream.Open(30, 300, 625, 1250, 300_000);",
        "System.ArgumentException: GPIO 30 does not exist: a bit stream's pin on the RP2040 is GPIO 0 to 29. (Parameter 'pin')")]
    [InlineData("Bitstream.Open(2, 625, 300, 1250, 300_000);",
        "System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period <= 1000000 ns and a reset of " +
        "0 ns or more: not 625, 300, 1250 and 300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(2, 1, 2, 3, 0);",
        "System.ArgumentException: The RP2040's PIO cannot make bits of 3 ns high for 1 or 2 ns: at 125 MHz each part (the " +
        "0's high, the rest of the 1's, the 1's low) must be 1 to 16 cycles of a divider of 1 to 65535. (Parameter 'period')")]
    [InlineData("for (var pin = 2; pin <= 10; pin++)\n{\n    Bitstream.Open(pin, 300, 625, 1250, 300_000);\n}",
        "System.InvalidOperationException: GPIO 10 cannot be a bit stream: PIO0's and PIO1's 8 state machines drive 8 " +
        "other pins already.")]
    public async Task The_runtime_stops_a_program_that_uses_a_bit_stream_wrongly_saying_why(string code, string message)
    {
        var program = PicoBuild.Build("using System;\nusing ChipSharp.Hardware;\n\n" + code + "\n", "Ws2812Wrong", _scratch,
            NoHeap);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 50);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Equal(["UART0: Unhandled exception. " + message], After(run, "UART0: "));
    }

    /// <summary>The colours each frame of every chain showed, as printed, in order.</summary>
    internal static List<string> Frames(SimulatorRun run) =>
        [.. Timed(run).Select(line => line.Text).Where(text => FrameLine().IsMatch(text))];

    /// <summary>The colours each frame of the chain on <paramref name="pin"/> showed, as printed.</summary>
    internal static List<string> Frames(SimulatorRun run, int pin) =>
        [.. Timed(run).Select(line => line.Text).Where(text => FrameLine().IsMatch(text)
            && text.Contains($" GPIO{pin} ", StringComparison.Ordinal))];

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    internal static List<string> After(SimulatorRun run, string prefix) =>
        [.. Timed(run).Where(line => line.Text.StartsWith(prefix, StringComparison.Ordinal)).Select(line => line.Text)];

    /// <summary>When (simulated milliseconds) each frame of the chain on <paramref name="pin"/> was shown.</summary>
    internal static List<double> FrameTimes(SimulatorRun run, int pin) =>
        [.. Timed(run).Where(line => FrameLine().IsMatch(line.Text) && line.Text.Contains($" GPIO{pin} ", StringComparison.Ordinal))
            .Select(line => line.Milliseconds)];

    private static IEnumerable<(double Milliseconds, string Text)> Timed(SimulatorRun run) =>
        run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success)
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value));

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (.+)$")]
    private static partial Regex TimedLine();

    /// <summary>A frame's line: the chain and the colours of its LEDs, in hex.</summary>
    [GeneratedRegex(@"^(WS2812|SK6812RGBW) GPIO\d+( [0-9a-f]{6,8})+$")]
    private static partial Regex FrameLine();
}
