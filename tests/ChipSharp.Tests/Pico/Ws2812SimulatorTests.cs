using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' WS2812 on the simulated Pico (no heap), end to end on the simulators' WS2812 chain
/// (tools/rp2040-sim/devices/ws2812.mjs), which decodes the bus's bits back into each LED's colour when the line has
/// been low for the reset time, and holds the bus's clock against the datasheet's times: an RGB chain on SPI0 (its
/// colours, the brightness, Fill, Clear, the earlier WS2812B's timing) and an SK6812RGBW one on SPI1, both at the
/// RP2040's 3.29 MHz for <c>Ws2812.Frequency</c>, in mode 1, every bit within the tables.
/// </summary>
public sealed partial class Ws2812SimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    /// <summary>The program of both tests' chains; the RGBW one on SPI1 only where the board has it.</summary>
    internal const string Leds = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: SCK, tx: MOSI, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode);
        Span<byte> bits = stackalloc byte[4 * Ws2812.BytesPerLed];
        var strip = new Ws2812(bus: 0, bits);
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

        var earlier = new Ws2812(0, bits, Ws2812Order.Grb, Ws2812Timing.Classic);
        earlier.Set(0, 1, 2, 3);
        earlier.Show();
        RGBW
        """;

    private const string Rgbw = """
        Spi.Open(1, sck: 10, tx: 11, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode);
        Span<byte> white = stackalloc byte[2 * Ws2812.BytesPerRgbwLed];
        var lamp = new Ws2812(bus: 1, white, Ws2812Order.Rgbw);
        lamp.Fill(10, 20, 30, 40);
        lamp.Set(1, 1, 2, 3, 255);
        lamp.Show();
        """;

    /// <summary>The frames the program shows, in order, as the simulators' chain prints them.</summary>
    internal static readonly string[] Frames =
    [
        "WS2812 ff0000 004000 000000 000040",        // red; then at 64 / 256: green, nothing, blue
        "WS2812 123456 123456 123456 123456",
        "WS2812 000000 000000 000000 000000",
        "WS2812 010203 000000 000000 000000",        // the earlier WS2812B's 1110 for a 1
    ];

    [SimulatorFact]
    public async Task A_chain_shows_its_colours_the_brightness_and_RGBW_at_3_29_MHz_with_every_bit_within_the_tables()
    {
        var program = Build(Leds.Replace("SCK", "18", StringComparison.Ordinal).Replace("MOSI", "19", StringComparison.Ordinal)
            .Replace("RGBW", Rgbw, StringComparison.Ordinal), "Ws2812Leds");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=ws2812", "--spi", "1=sk6812rgbw");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["SPI0 mode 1, 3289474 Hz"], After(run, "SPI0 mode"));     // 125 MHz / 38
        Assert.Equal(["SPI1 mode 1, 3289474 Hz"], After(run, "SPI1 mode"));
        Assert.Equal(Frames.Select(frame => "SPI0 " + frame), After(run, "SPI0 WS2812"));
        Assert.Equal(["SPI1 SK6812RGBW 0a141e28 010203ff"], After(run, "SPI1 SK6812RGBW"));

        // each frame shown once the line has been low for 280 µs: the program waits 300 after each
        var times = Times(run, "SPI0 WS2812");
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First > 0.3, $"{pair.First} {pair.Second}"));
    }

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    private static List<string> After(SimulatorRun run, string prefix) =>
        [.. Timed(run).Where(line => line.Text.StartsWith(prefix, StringComparison.Ordinal)).Select(line => line.Text)];

    /// <summary>When (simulated milliseconds) each line that starts with <paramref name="prefix"/> was printed.</summary>
    private static List<double> Times(SimulatorRun run, string prefix) =>
        [.. Timed(run).Where(line => line.Text.StartsWith(prefix, StringComparison.Ordinal)).Select(line => line.Milliseconds)];

    private static IEnumerable<(double Milliseconds, string Text)> Timed(SimulatorRun run) =>
        run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success)
            .Select(m => (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[2].Value));

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (.+)$")]
    private static partial Regex TimedLine();
}
