using System.Globalization;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ChipSharp.Hardware's Bitstream on the ESP32 (esp32_bitstream.h, on the RMT) and ChipSharp.Components' Ws2812Pin over
/// it, on the simulated ESP32-DevKitC: chipsim's RMT (EspRmt: its channels' transmitters, the RAM and its
/// threshold event, every edge at its own tick) drives the pins through the GPIO matrix, and chipsim's WS2812 chains on
/// them (--pin, Devices/Ws2812Pin.cs, the RP simulators' decoder in C#) decode their edges back into colours and hold
/// every high and low against the datasheets' tables. A chain frame by frame; five chains at once (an RGB one, an
/// SK6812RGBW one, the earlier WS2812B's timing, two on Bitstream itself); frames longer than a channel's memory, refilled
/// as the RMT sends; the runtime's ticks for each timing; its messages for a pin, times or a ninth pin it does not take, a
/// write before Open and a refill that comes late; and chipsharp check, which lets Bitstream on the ESP32's boards but on
/// the pins a board keeps. Not yet tried on a real board.
/// </summary>
public sealed class Esp32BitstreamTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The RMT's registers (TRM v5.9, Table 3.3-6), its RAM 0x800 on (30.2.2).</summary>
    private const uint Rmt = 0x3FF5_6000;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [XtensaFact]
    public void A_chain_shows_its_colours_frame_by_frame_with_every_bit_within_the_tables()
    {
        var image = Build("Esp32Strip", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Span<byte> rgb = stackalloc byte[4 * Ws2812Pin.BytesPerLed];
            var strip = new Ws2812Pin(18, rgb);
            for (var dot = 0; dot < 4; dot++)
            {
                strip.Fill(0, 0, 10);
                strip.Set(dot, 64, 0, 0);
                strip.Show();
                Timing.DelayMilliseconds(2);
            }
            """);

        var run = Run(image, 30, "--pin", "GPIO18=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        // the RMT's 300 and 625 ns of a 1250 ns bit (12, 25 and 50 ticks of 25 ns), each edge at chipsim's nearest tick
        // of 62.5 ns: 312.5 for 300
        Assert.Equal(["WS2812 GPIO18 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO18 bits"));
        Assert.Empty(run.After("WS2812 GPIO18 a "));
        Assert.Equal(
            [
                "WS2812 GPIO18 400000 00000a 00000a 00000a", "WS2812 GPIO18 00000a 400000 00000a 00000a",
                "WS2812 GPIO18 00000a 00000a 400000 00000a", "WS2812 GPIO18 00000a 00000a 00000a 400000",
            ],
            Frames(run));
        Assert.DoesNotContain(run.Pins, change => change.Pin == "GPIO18"); // the chain's pin is not printed edge by edge
    }

    /// <summary>Five chains at once, as the Pico's test has them (Ws2812PinSimulatorTests.Strips) on the DevKitC's pins.</summary>
    private const string Strips = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Span<byte> rgb = stackalloc byte[4 * Ws2812Pin.BytesPerLed];
        var strip = new Ws2812Pin(18, rgb);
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
        var lamp = new Ws2812Pin(19, white, Ws2812Order.Rgbw);
        lamp.Fill(10, 20, 30, 40);
        lamp.Set(1, 1, 2, 3, 255);
        lamp.Show();

        Span<byte> one = stackalloc byte[Ws2812Pin.BytesPerLed];
        var earlier = new Ws2812Pin(21, one, Ws2812Order.Grb, Ws2812Timing.Classic);
        earlier.Set(0, 1, 2, 3);
        earlier.Show();

        Bitstream.Open(22, 300, 625, 1250, 300_000);
        Bitstream.Open(23, 300, 625, 1250, 300_000);
        Span<byte> grb = stackalloc byte[3];
        grb[0] = 0x01;
        grb[1] = 0x80;
        grb[2] = 0xff;
        Bitstream.Write(23, grb);
        Bitstream.Write(22, grb);
        """;

    [XtensaFact]
    public void Five_chains_at_once_show_their_colours_with_every_bit_within_the_tables()
    {
        var image = Build("Esp32Strips", Strips);

        var run = Run(image, 30, "--pin", "GPIO18=ws2812", "--pin", "GPIO19=sk6812rgbw", "--pin", "GPIO21=ws2812-classic",
            "--pin", "GPIO22=ws2812", "--pin", "GPIO23=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "WS2812 GPIO18 ff0000 004000 000000 000040",  // red; then at 64 / 256: green, nothing, blue
                "WS2812 GPIO18 123456 123456 123456 123456",
                "WS2812 GPIO18 000000 000000 000000 000000",
                "SK6812RGBW GPIO19 0a141e28 010203ff",
                "WS2812 GPIO21 010203",
                "WS2812 GPIO23 8001ff",                        // green 0x01, red 0x80, blue 0xff
                "WS2812 GPIO22 8001ff",
            ],
            Frames(run));
        Assert.DoesNotContain(" wants ", run.Output, StringComparison.Ordinal);
        Assert.Equal("WS2812 GPIO18 bits: 0 is 313/938 ns, 1 is 625/625 ns", run.After("WS2812 GPIO18 bits")[0]);
        Assert.Equal(["SK6812RGBW GPIO19 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("SK6812RGBW GPIO19 bits"));
        // the earlier WS2812B's 400 and 800 ns of 1250 (16, 32 and 50 ticks), at chipsim's ticks: 375 and 812.5
        Assert.Equal(["WS2812 GPIO21 bits: 0 is 375/875 ns, 1 is 813/438 ns"], run.After("WS2812 GPIO21 bits"));
        Assert.Equal(["WS2812 GPIO22 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO22 bits"));
    }

    [XtensaFact]
    public void A_frame_longer_than_its_channels_memory_is_refilled_as_the_RMT_sends_it()
    {
        // eight pins: the eighth, GPIO27, is channel 7, whose memory is its own block, 64 words (refilled 32 bits at a
        // time); GPIO18, channel 0, has all eight blocks, 512 words (refilled 256 at a time)
        var image = Build("Esp32LongStrips", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Bitstream.Open(18, 300, 625, 1250, 300_000);
            Bitstream.Open(19, 300, 625, 1250, 300_000);
            Bitstream.Open(21, 300, 625, 1250, 300_000);
            Bitstream.Open(22, 300, 625, 1250, 300_000);
            Bitstream.Open(23, 300, 625, 1250, 300_000);
            Bitstream.Open(25, 300, 625, 1250, 300_000);
            Bitstream.Open(26, 300, 625, 1250, 300_000);
            Span<byte> thirty = stackalloc byte[30 * Ws2812Pin.BytesPerLed];
            var last = new Ws2812Pin(27, thirty);
            for (var i = 0; i < last.Count; i++)
            {
                last.Set(i, i, 255 - i, 7 * i);
            }

            last.Show();
            Span<byte> forty = stackalloc byte[40 * Ws2812Pin.BytesPerLed];
            var first = new Ws2812Pin(18, forty);
            for (var i = 0; i < first.Count; i++)
            {
                first.Set(i, 3 * i, i, 255 - 5 * i);
            }

            first.Show();
            """);

        var run = Run(image, 30, "--pin", "GPIO27=ws2812", "--pin", "GPIO18=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "WS2812 GPIO27 " + string.Join(' ', Enumerable.Range(0, 30).Select(i => Colour(i, 255 - i, 7 * i))),
                "WS2812 GPIO18 " + string.Join(' ', Enumerable.Range(0, 40).Select(i => Colour(3 * i, i, 255 - 5 * i))),
            ],
            Frames(run));
        Assert.DoesNotContain(" wants ", run.Output, StringComparison.Ordinal);
        Assert.Equal(["WS2812 GPIO27 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO27 bits"));
        Assert.Equal(["WS2812 GPIO18 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO18 bits"));
    }

    /// <summary>
    /// The words the runtime writes for each timing of Ws2812Pin, read from the RMT's RAM after a write of one LED (green
    /// 0x80: a 1, then 23 0s), and its divider: each part a whole number of the APB's 25 ns ticks (DIV_CNT 1), every time
    /// within the datasheets' tables (Ws2812Pin's: the WS2812B-V5's and the SK6812's for V5, the earlier WS2812B's for
    /// Classic).
    /// </summary>
    [XtensaTheory]
    [InlineData("V5", 12, 38, 25, 25)]
    [InlineData("Classic", 16, 34, 32, 18)]
    public void The_runtimes_ticks_for_each_timing_are_within_the_datasheets_tables(string timing, int zeroHigh, int zeroLow,
        int oneHigh, int oneLow)
    {
        var image = Build("Esp32Ticks" + timing, $$"""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Span<byte> grb = stackalloc byte[Ws2812Pin.BytesPerLed];
            var led = new Ws2812Pin(18, grb, Ws2812Order.Grb, Ws2812Timing.{{timing}});
            led.Set(0, 0, 0x80, 0);
            led.Show();
            """);

        var run = Run(image, 5);

        Assert.True(run.ExitCode == 0, run.ToString());
        var chip = (EspXtensaChip)run.Chip;
        Assert.Equal(1u, chip.Read(Rmt + 0x20, 4) & 0xFF); // CH0CONF0's DIV_CNT
        static uint Word(int high, int low) => 0x8000u | (uint)high | ((uint)low << 16);
        Assert.Equal(Word(oneHigh, oneLow), chip.Read(Rmt + 0x800, 4));
        Assert.All(Enumerable.Range(1, 23), bit => Assert.Equal(Word(zeroHigh, zeroLow), chip.Read(Rmt + 0x800 + 4 * (uint)bit, 4)));
        Assert.Equal(0u, chip.Read(Rmt + 0x800 + 4 * 24, 4)); // the end word

        // in nanoseconds, 25 a tick: inside each table Ws2812Pin holds the timing to
        (int Min, int Max)[][] tables = timing == "V5"
            ? [[(220, 380), (580, 1000), (580, 1000), (580, 1000)], [(150, 450), (750, 1050), (450, 750), (450, 750)]]
            : [[(250, 550), (700, 1000), (650, 950), (300, 600)]];
        int[] times = [25 * zeroHigh, 25 * zeroLow, 25 * oneHigh, 25 * oneLow];
        Assert.All(tables, table => Assert.All(times.Zip(table), pair =>
            Assert.InRange(pair.First, pair.Second.Min, pair.Second.Max)));
        Assert.Equal(1250, 25 * (zeroHigh + zeroLow));
        Assert.Equal(1250, 25 * (oneHigh + oneLow));
    }

    [XtensaTheory]
    [InlineData("Span<byte> one = stackalloc byte[3];\nBitstream.Write(18, one);",
        "System.InvalidOperationException: GPIO 18 is not a bit stream: call Bitstream.Open(18, zeroHigh, oneHigh, period, " +
        "reset) first.")]
    [InlineData("Bitstream.Open(Pin(34), 300, 625, 1250, 300_000);",
        "System.ArgumentException: GPIO 34 cannot be a bit stream: the ESP32's outputs are GPIO 0-19, 21-23, 25-27, 32 and " +
        "33 (34-39 are inputs only). (Parameter 'pin')")]
    [InlineData("Bitstream.Open(Pin(20), 300, 625, 1250, 300_000);",
        "System.ArgumentException: GPIO 20 cannot be a bit stream: the ESP32's outputs are GPIO 0-19, 21-23, 25-27, 32 and " +
        "33 (34-39 are inputs only). (Parameter 'pin')")]
    [InlineData("Bitstream.Open(18, 625, 300, 1250, 300_000);",
        "System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period <= 1000000 ns and a reset of " +
        "0 ns or more: not 625, 300, 1250 and 300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(18, 1, 2, 3, 0);",
        "System.ArgumentException: The ESP32's RMT cannot make bits of 3 ns high for 1 or 2 ns: in ticks of 25 ns (50 ns " +
        "for a part over 819 us), the nearest to each time, the 0's high must be a tick or more, the 1's high longer and the " +
        "bit longer still. (Parameter 'period')")]
    [InlineData("Bitstream.Open(18, 300, 310, 1250, 0);",
        "System.ArgumentException: The ESP32's RMT cannot make bits of 1250 ns high for 300 or 310 ns: in ticks of 25 ns " +
        "(50 ns for a part over 819 us), the nearest to each time, the 0's high must be a tick or more, the 1's high longer " +
        "and the bit longer still. (Parameter 'period')")]
    [InlineData("int[] pins = [18, 19, 21, 22, 23, 25, 26, 27, 32];\nforeach (var pin in pins)\n{\n    " +
        "Bitstream.Open(pin, 300, 625, 1250, 300_000);\n}",
        "System.InvalidOperationException: GPIO 32 cannot be a bit stream: the RMT's 8 channels drive 8 other pins already.")]
    [InlineData("Bitstream.Open(18, 25, 50, 75, 0);\nSpan<byte> many = stackalloc byte[100];\nBitstream.Write(18, many);",
        "System.InvalidOperationException: GPIO 18's bits of 75 ns went out faster than the CPU could write the next ones " +
        "into the RMT's memory: write 63 bytes at most at once with bits so short.")]
    public void The_runtime_stops_a_program_that_uses_a_bit_stream_wrongly_saying_why(string code, string message)
    {
        // Pin(n): a pin that is no constant, which chipsharp check would hold to the board's list itself
        var image = Build("Esp32BitstreamWrong", "using System;\nusing ChipSharp.Hardware;\n\n" + code +
            "\n\nstatic int Pin(int pin) => pin;\n");

        var run = Run(image, 100);

        Assert.True(run.ExitCode != 0, run.ToString());
        Assert.Equal(["UART0: Unhandled exception. " + message], run.After("UART0: Unhandled"));
    }

    [Fact]
    public void Check_lets_Bitstream_and_Ws2812Pin_on_the_ESP32s_boards()
    {
        foreach (var board in (string[])["esp32-devkitc", "esp32-cam"])
        {
            var target = Targets.Load(board);
            Assert.True(target.HasCapability("bitstream"));

            var check = WholeProgramPass.Check(Load("""
                using System;
                using ChipSharp.Components;
                using ChipSharp.Hardware;

                Span<byte> rgb = stackalloc byte[8 * Ws2812Pin.BytesPerLed];
                var strip = new Ws2812Pin(4, rgb);
                strip.Fill(1, 2, 3);
                strip.Show();
                Bitstream.Open(13, 300, 625, 1250, 300_000);
                Bitstream.Write(13, rgb);
                """), target);

            Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        }
    }

    [Fact]
    public void Check_holds_a_constant_pin_to_the_boards_bit_stream_pins()
    {
        var program = Load("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> one = stackalloc byte[1];
            Bitstream.Open(26, 300, 625, 1250, 300_000);
            Bitstream.Write(7, one);
            Bitstream.Open(33, 300, 625, 1250, 300_000);
            """);

        // the ESP32-CAM: the camera's SIOD (26) and the flash's D0 (7) are not the program's; its red LED (33) is
        var cam = WholeProgramPass.Check(program, Targets.Load("esp32-cam"));
        Assert.Equal(2, cam.Problems.Count);
        // each refusal says what the pin is on the board (its file's "pinUses")
        Assert.EndsWith("(call): GPIO 26 cannot be a bit stream on the target 'esp32-cam'. GPIO 26 is the camera's SIOD. A " +
            "bit stream can be GPIO 0 to 4, 12 to 15 or 33.", cam.Problems[0].Line, StringComparison.Ordinal);
        Assert.EndsWith("(call): GPIO 7 cannot be a bit stream on the target 'esp32-cam'. GPIO 7 is the module's SPI flash " +
            "(its D0, the PSRAM's too). A bit stream can be GPIO 0 to 4, 12 to 15 or 33.", cam.Problems[1].Line,
            StringComparison.Ordinal);

        // the DevKitC: the module's flash (GPIO 6-11) is not; 26 and 33 are
        var devkit = Assert.Single(WholeProgramPass.Check(program, Targets.Load("esp32-devkitc")).Problems);
        Assert.EndsWith("(call): GPIO 7 cannot be a bit stream on the target 'esp32-devkitc'. A bit stream can be GPIO 0 to 5, " +
            "12 to 19, 21 to 23, 25 to 27, 32 or 33.", devkit.Line, StringComparison.Ordinal);

        // the chip itself: every pin that can drive
        Assert.Empty(WholeProgramPass.Check(program, Targets.Load("esp32")).Problems);
    }

    /// <summary>A colour as a chain prints it, red, green and blue in hex.</summary>
    private static string Colour(int red, int green, int blue) =>
        string.Create(CultureInfo.InvariantCulture, $"{red:x2}{green:x2}{blue:x2}");

    /// <summary>The colours each frame of every chain showed, as printed, in order.</summary>
    private static List<string> Frames(SimulationResult run) =>
        [.. run.Lines.Where(line => line.Length > 16 && line[0] == '[').Select(line => line[16..])
            .Where(text => (text.StartsWith("WS2812 ", StringComparison.Ordinal) || text.StartsWith("SK6812RGBW ", StringComparison.Ordinal))
                && !text.Contains(" bits: ", StringComparison.Ordinal) && !text.Contains(" a ", StringComparison.Ordinal))];

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Leds");
        return IlAssembly.Load(bytes, "Leds.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }

    /// <summary>
    /// C# with ChipSharp.Hardware and ChipSharp.Components (next to the program, where the build finds it), built for
    /// esp32-devkitc as chipsharp build does: the image's path.
    /// </summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32-devkitc"),
            UseCache = false,
        }).OutputPath;
    }

    private static SimulationResult Run(string image, double milliseconds, params string[] options) =>
        Simulation.Run(SimulationOptions.Parse("esp32",
            [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]));
}
