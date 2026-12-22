using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack B's SPI parts in programs on the simulated Pico (chipsim's RP2040 with its models of them, which follow the
/// datasheets' bits and timings): the MAX6675's conversion time (a read sooner than 0.22 s repeats the last answer, and
/// none stops a measurement), the MAX31855's temperatures below 0, its three faults and no chip; the XPT2046's presses,
/// firm, light, near two corners and too light, and with no chip and T_IRQ low; the PCD8544's text cut at both edges, a
/// picture, the contrast and inverse; the SSD1680's two panels in four rotations, whole, in bands of 8 rows and of 24
/// giving the same pixels, the bands it refuses, and with no panel; the GC9A01 in four rotations with a rectangle cut at
/// the edge; and the simulator's usage for an SSD1680 without its pins. (<see cref="PackBPartsLogicTests"/> has their
/// arithmetic on .NET.)
/// </summary>
public sealed class PackBPartsProgramTests : IDisposable
{
    private const string Thermocouples = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
        var start = Environment.TickCount;
        var oven = new Max6675(bus: 0, cs: 17);
        var kiln = new Max31855(bus: 0, cs: 20);
        var none = new Max31855(bus: 0, cs: 21);
        var last = int.MinValue;
        for (var i = 0; i <= 160; i++)
        {
            while (Environment.TickCount - start < 10 * i)
            {
            }

            // every 10 ms: the MAX6675 says what it said last until its next measurement is done
            var value = oven.Read() ? oven.CelsiusHundredths : oven.IsOpen ? -1 : -2;
            if (value != last)
            {
                Console.WriteLine($"max6675 {value}");
                last = value;
            }

            if (i is 25 or 40 or 52 or 60 or 73 or 85)
            {
                Console.WriteLine($"max31855 {kiln.Read()} {kiln.CelsiusHundredths} {kiln.ColdJunctionHundredths} {kiln.Faults}");
            }
        }

        Console.WriteLine($"none {none.Read()} {none.Faults}");
        """;

    private const string Touch = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
        var start = Environment.TickCount;
        var touch = new Xpt2046(bus: 0, cs: 13, irq: 22);
        touch.Open();
        for (var i = 0; i < 11; i++)
        {
            while (Environment.TickCount - start < 50 + 100 * i)
            {
            }

            var pressed = touch.Read(out var point);
            Console.WriteLine($"{i} {touch.IsTouched} {pressed} {point.X} {point.Y} {point.Ohms(300)}");
        }
        """;

    private const string Nokia = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
        var text = new Pcd8544(bus: 0, cs: 17, dc: 20, reset: 21);
        text.Open();
        text.Write(-2, 0, "Hello");          // cut at the left: llo
        text.Write(11, 1, "ABCDE");          // cut at the right: ABC
        text.Write(-1, 2, 1234);             // 234
        text.Line(3, "line");
        text.Write(0, 6, "below");           // no row 6: nothing
        text.Contrast(70);
        text.Invert(true);
        Timing.DelayMilliseconds(2);
        text.Invert(false);

        var picture = new Pcd8544(bus: 0, cs: 9, dc: 10, reset: 11);
        picture.Open();
        Span<byte> frame = stackalloc byte[Pcd8544.FrameLength];
        Frame.Rect(frame, Pcd8544.Width, 0, 0, Pcd8544.Width, Pcd8544.Height, fill: false, on: true);
        Frame.Line(frame, Pcd8544.Width, 0, 0, Pcd8544.Width - 1, Pcd8544.Height - 1, on: true);
        Frame.Text(frame, Pcd8544.Width, 20, 30, "Nokia");
        picture.Show(frame);
        Console.WriteLine("done");
        """;

    /// <summary>
    /// The same picture on three panels: whole, in bands of 8 rows and in bands of 24; GPIO 2 and 3 give the rotation, GPIO 4
    /// high the 2.9-inch panel.
    /// </summary>
    private const string Paper = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input(2, Pull.Down);
                Pin.Input(3, Pull.Down);
                Pin.Input(4, Pull.Down);
                var rotation = (Pin.Read(2) ? 1 : 0) | (Pin.Read(3) ? 2 : 0);
                var panel = Pin.Read(4) ? Ssd1680Panel.Size128x296 : Ssd1680Panel.Size122x250;
                Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
                var whole = new Ssd1680(0, cs: 17, dc: 20, reset: 21, busy: 22, panel, rotation);
                var eight = new Ssd1680(0, cs: 13, dc: 20, reset: 15, busy: 14, panel, rotation);
                var many = new Ssd1680(0, cs: 9, dc: 20, reset: 11, busy: 12, panel, rotation);
                Console.WriteLine($"open {whole.Open()} {eight.Open()} {many.Open()} {whole.Width}x{whole.Height} first {whole.FirstBand}");
                var width = whole.Width;
                var height = whole.Height;

                Span<byte> bands24 = stackalloc byte[3 * 296];       // the most: 24 rows of the 2.9-inch panel turned
                var band = bands24[..(3 * width)];
                var bands = true;
                for (var top = eight.FirstBand; top < height; top += 8)
                {
                    Draw(band[..width], width, height, top);
                    bands &= eight.Write(top, band[..width]);
                }

                for (var top = many.FirstBand; top < height; top += 24)
                {
                    Draw(band, width, height, top);
                    bands &= many.Write(top, band);
                }

                // not on a band, short, below the picture: refused
                Console.WriteLine($"bands {bands} refused {eight.Write(eight.FirstBand + 4, band[..width])} " +
                    $"{eight.Write(0, band[..(width - 1)])} {eight.Write(height, band[..width])}");
                eight.Start();
                many.Start();

                Span<byte> frames = stackalloc byte[296 * 16];       // the most: the 2.9-inch panel
                var frame = frames[..(width * ((height + 7) / 8))];
                Draw(frame, width, height, 0);
                Console.WriteLine($"shown {whole.Show(frame)} {eight.IsBusy} {many.IsBusy}");
                whole.Sleep();
            }

            static void Draw(Span<byte> band, int width, int height, int top)
            {
                Frame.Clear(band);
                Frame.Rect(band, width, 0, -top, width, height, fill: false, on: true);
                Frame.Line(band, width, 0, -top, width - 1, height - 1 - top, on: true);
                Frame.Text(band, width, 4, 10 - top, "ChipSharp");
                Frame.Rect(band, width, width - 20, height - 30 - top, 12, 20, fill: true, on: true);
            }
        }
        """;

    private const string NoPaper = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
        var paper = new Ssd1680(0, cs: 17, dc: 20, reset: 21, busy: 22, Ssd1680Panel.Size122x250);
        var start = Environment.TickCount;
        var opened = paper.Open();
        var middle = Environment.TickCount;
        var refreshed = paper.Refresh();
        Console.WriteLine($"open {opened} {middle - start} refresh {refreshed} {Environment.TickCount - middle}");
        """;

    /// <summary>GPIO 2 and 3 give the rotation.</summary>
    private const string Dial = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Pin.Input(2, Pull.Down);
        Pin.Input(3, Pull.Down);
        var rotation = (Pin.Read(2) ? 1 : 0) | (Pin.Read(3) ? 2 : 0);
        Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 20_000_000, mode: 0);
        var dial = new Gc9a01(0, cs: 17, dc: 20, reset: 21, rotation: rotation);
        dial.Open();
        dial.Fill(Tft.Black);
        dial.Rect(200, 100, 80, 30, Tft.Red);          // past the right edge: cut there
        dial.Rect(90, 220, 40, 50, Tft.Blue);          // and past the bottom
        dial.Line(20, 20, 219, 219, Tft.Green);
        dial.Write(60, 60, "Hi", Tft.White, Tft.Black, scale: 2);
        Console.WriteLine("drawn");
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_thermocouples_read_once_a_measurement_below_0_with_faults_and_no_chip()
    {
        var uf2 = Build(Thermocouples, "Thermocouples");

        var run = await Rp2040Simulator.RunAsync(uf2, 2000,
            "--spi", "0=max6675@17=25.75,200@300ms,open@700ms,1023.75@1000ms",
            "--spi", "0=max31855@20=100.75/25.0625,-0.25/-20@350ms,open@450ms,gnd/-0.0625@550ms,vcc@650ms,-250/-55@750ms");
        var lines = Lines(run);

        // the MAX6675: 161 reads of the program's, each measurement's 0.22 s whole, none started over
        Assert.Equal(["max6675 2575", "max6675 20000", "max6675 -1", "max6675 102375"],
            lines.Where(line => line.StartsWith("max6675 ", StringComparison.Ordinal)));
        var reads = run.Output.Split('\n').Count(line => line.Contains("MAX6675 read ", StringComparison.Ordinal));
        Assert.InRange(reads, 6, 8);
        Assert.DoesNotContain("which starts over", run.Output, StringComparison.Ordinal);

        // the MAX31855: below 0, the three faults keeping the last temperature, the chip's own each time
        Assert.Equal([
            "max31855 True 10075 2506 None",
            "max31855 True -25 -2000 None",
            "max31855 False -25 2500 Open",
            "max31855 False -25 -6 ShortToGround",
            "max31855 False -25 2500 ShortToSupply",
            "max31855 True -25000 -5500 None",
        ], lines.Where(line => line.StartsWith("max31855 ", StringComparison.Ordinal)));
        Assert.Contains("MAX31855 read fffcec00: -0.25 C, the chip -20 C", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("before its first good measurement", run.Output, StringComparison.Ordinal);

        // nothing on GPIO 21: all 0s, no chip, no fault
        Assert.Equal("none False None", lines[^1]);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_touch_screen_reads_firm_light_and_corner_presses_not_one_too_light_and_no_chip()
    {
        var uf2 = Build(Touch, "Touch");

        var run = await Rp2040Simulator.RunAsync(uf2, 1300, "--spi",
            "0=xpt2046@13,22=up,1200/3000/400@100ms,up@200ms,2000/2000/2000@300ms,up@400ms,100/150/400@500ms,up@600ms," +
            "3990/3950/400@700ms,up@800ms,2000/2000/6000@900ms,up@1000ms");
        var lines = Lines(run);

        Assert.Equal([
            "0 False False 0 0 -1",                   // up
            "1 True True 1200 3000 399",              // firm: 400 ohms
            "2 False False 0 0 -1",
            "3 True True 2000 2000 2005",             // light: 2000 ohms, still above the threshold
            "4 False False 0 0 -1",
            "5 True True 100 150 408",                // near a corner
            "6 False False 0 0 -1",
            "7 True True 3990 3950 400",              // and the other
            "8 False False 0 0 -1",
            "9 True False 0 0 -1",                    // 6000 ohms: PENIRQ low, but too light to measure
            "10 False False 0 0 -1",
        ], lines);

        // no chip, T_IRQ held low: it measures, and finds nothing pressing
        var none = Lines(await Rp2040Simulator.RunAsync(uf2, 1300, "--input", "22=low"));
        Assert.Equal(11, none.Count);
        Assert.All(none, line => Assert.EndsWith(" True False 0 0 -1", line, StringComparison.Ordinal));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_Nokia_LCD_shows_text_cut_at_both_edges_a_picture_its_contrast_and_inverse()
    {
        var uf2 = Build(Nokia, "Nokia");
        var textFile = Path.Combine(_scratch, "text.png");
        var pictureFile = Path.Combine(_scratch, "picture.png");

        var run = await Rp2040Simulator.RunAsync(uf2, 500, "--spi", $"0=pcd8544@17,20,21={textFile}",
            "--spi", $"0=pcd8544@9,10,11={pictureFile}");

        Assert.Equal(["done"], Lines(run));
        // what the first display did, a line for each change: set up, cleared and on, the contrast, inverse and back
        Assert.Equal([
            "SPI0 PCD8544 power-down",
            "SPI0 PCD8544 reset",
            "SPI0 PCD8544 blank, VLCD 6.42 V, bias 1/8, TC 0",
            "SPI0 PCD8544 normal, VLCD 6.42 V, bias 1/8, TC 0",
            "SPI0 PCD8544 normal, VLCD 7.26 V, bias 1/8, TC 0",
            "SPI0 PCD8544 inverse, VLCD 7.26 V, bias 1/8, TC 0",
            "SPI0 PCD8544 normal, VLCD 7.26 V, bias 1/8, TC 0",
        ], ModelLines(run, "SPI0 PCD8544 ").Where(line => !line.Contains("bytes of the picture", StringComparison.Ordinal))
            .Take(7));

        // the text, column by column of the font: llo at the left edge, ABC at the right, 234, line
        var text = new bool[Pcd8544.Width, Pcd8544.Height];
        void Glyphs(int x, int row, string glyphs)
        {
            for (var i = 0; i < glyphs.Length; i++)
            {
                for (var column = 0; column < Font5x7.Advance; column++)
                {
                    for (var bit = 0; bit < 8; bit++)
                    {
                        text[x + i * Font5x7.Advance + column, row * 8 + bit] = (Font5x7.Column(glyphs[i], column) >> bit & 1) != 0;
                    }
                }
            }
        }

        Glyphs(0, 0, "llo");
        Glyphs(66, 1, "ABC");
        Glyphs(0, 2, "234");
        Glyphs(0, 3, "line");
        Assert.Null(PartPictures.Difference(Lcd(text), PartPictures.Read(textFile, 4)));

        // the picture: the same bytes Frame draws here
        var frame = new byte[Pcd8544.FrameLength];
        Frame.Rect(frame, Pcd8544.Width, 0, 0, Pcd8544.Width, Pcd8544.Height, fill: false, on: true);
        Frame.Line(frame, Pcd8544.Width, 0, 0, Pcd8544.Width - 1, Pcd8544.Height - 1, on: true);
        Frame.Text(frame, Pcd8544.Width, 20, 30, "Nokia");
        var drawn = new bool[Pcd8544.Width, Pcd8544.Height];
        for (var y = 0; y < Pcd8544.Height; y++)
        {
            for (var x = 0; x < Pcd8544.Width; x++)
            {
                drawn[x, y] = Frame.Get(frame, Pcd8544.Width, x, y);
            }
        }

        Assert.Null(PartPictures.Difference(Lcd(drawn), PartPictures.Read(pictureFile, 4)));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_e_paper_shows_the_same_picture_whole_and_in_bands_in_each_rotation_on_both_panels()
    {
        var uf2 = Build(Paper, "Paper");
        var pictures = new Dictionary<(Ssd1680Panel, int), int[,]>();
        foreach (var (panel, rotation) in new[]
        {
            (Ssd1680Panel.Size122x250, 0), (Ssd1680Panel.Size122x250, 1), (Ssd1680Panel.Size122x250, 2),
            (Ssd1680Panel.Size122x250, 3), (Ssd1680Panel.Size128x296, 1), (Ssd1680Panel.Size128x296, 3),
        })
        {
            var name = panel == Ssd1680Panel.Size122x250 ? "ssd1680-213" : "ssd1680-290";
            var files = new[] { "whole", "eight", "many" }.Select(file => Path.Combine(_scratch, $"{name}-{rotation}-{file}.png")).ToArray();
            var run = await Rp2040Simulator.RunAsync(uf2, 4000,
                "--input", $"2={((rotation & 1) != 0 ? "high" : "low")}", "--input", $"3={((rotation & 2) != 0 ? "high" : "low")}",
                "--input", $"4={(panel == Ssd1680Panel.Size128x296 ? "high" : "low")}",
                "--spi", $"0={name}@17,20,21,22={files[0]}", "--spi", $"0={name}@13,20,15,14={files[1]}",
                "--spi", $"0={name}@9,20,11,12={files[2]}");
            var lines = Lines(run);

            var (sources, gates) = panel == Ssd1680Panel.Size122x250 ? (122, 250) : (128, 296);
            var (width, height) = (rotation & 1) == 0 ? (sources, gates) : (gates, sources);
            var first = Ssd1680.FirstBandOf(panel, rotation);
            Assert.Equal([$"open True True True {width}x{height} first {first}", "bands True refused False False False", "shown True False False"],
                lines);
            Assert.DoesNotContain(" lost", run.Output, StringComparison.Ordinal);    // nothing sent while BUSY was high

            // the three alike, and each pixel of the panel the picture's that Ssd1680.PixelOf puts there (a set bit white)
            var whole = PartPictures.Read(files[0], 2);
            Assert.Null(PartPictures.Difference(whole, PartPictures.Read(files[1], 2)));
            Assert.Null(PartPictures.Difference(whole, PartPictures.Read(files[2], 2)));
            var frame = new byte[width * ((height + 7) / 8)];
            Frame.Rect(frame, width, 0, 0, width, height, fill: false, on: true);
            Frame.Line(frame, width, 0, 0, width - 1, height - 1, on: true);
            Frame.Text(frame, width, 4, 10, "ChipSharp");
            Frame.Rect(frame, width, width - 20, height - 30, 12, 20, fill: true, on: true);
            var expected = new int[sources, gates];
            for (var gate = 0; gate < gates; gate++)
            {
                for (var source = 0; source < sources; source++)
                {
                    Ssd1680.PixelOf(source, gate, panel, rotation, out var x, out var y);
                    expected[source, gate] = Frame.Get(frame, width, x, y) ? 0x202020 : 0xE6E4DA;
                }
            }

            Assert.Null(PartPictures.Difference(expected, whole));
            pictures[(panel, rotation)] = whole;
        }

        // turned half round, the same picture turns half round on the panel
        Assert.Null(PartPictures.Difference(PartPictures.Turned(pictures[(Ssd1680Panel.Size122x250, 0)]),
            pictures[(Ssd1680Panel.Size122x250, 2)]));
        Assert.Null(PartPictures.Difference(PartPictures.Turned(pictures[(Ssd1680Panel.Size122x250, 1)]),
            pictures[(Ssd1680Panel.Size122x250, 3)]));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task With_no_e_paper_panel_Open_says_no_after_a_second_and_a_refresh_after_30()
    {
        var uf2 = Build(NoPaper, "NoPaper");

        // BUSY held high, as a missing panel's pulled-up line reads
        var run = await Rp2040Simulator.RunAsync(uf2, 32_000, "--input", "22=high");

        var line = Assert.Single(Lines(run));
        var words = line.Split(' ');
        Assert.Equal(("open", "False", "refresh", "False"), (words[0], words[1], words[3], words[4]));
        Assert.InRange(int.Parse(words[2], System.Globalization.CultureInfo.InvariantCulture), 1015, 1040);
        Assert.InRange(int.Parse(words[5], System.Globalization.CultureInfo.InvariantCulture), 30_000, 30_100);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_round_TFT_turns_the_picture_in_four_rotations_and_cuts_a_rectangle_at_its_edges()
    {
        var uf2 = Build(Dial, "Dial");
        var pictures = new int[4][,];
        for (var rotation = 0; rotation < 4; rotation++)
        {
            var file = Path.Combine(_scratch, $"dial-{rotation}.png");
            var run = await Rp2040Simulator.RunAsync(uf2, 1000, "--input", $"2={((rotation & 1) != 0 ? "high" : "low")}",
                "--input", $"3={((rotation & 2) != 0 ? "high" : "low")}", "--spi", $"0=gc9a01@17,20,21={file}");

            Assert.Equal(["drawn"], Lines(run));
            Assert.Contains($"SPI0 GC9A01 set up: MADCTL {Gc9a01.MemoryAccessFor(rotation):x2}, 16 bits a pixel, inverted, SS 1",
                run.Output, StringComparison.Ordinal);
            Assert.Contains("SPI0 GC9A01 on", run.Output, StringComparison.Ordinal);
            pictures[rotation] = PartPictures.Read(file, 2);
        }

        // not turned: the red rectangle to the right edge, none of it come round to the left
        var upright = pictures[0];
        Assert.True(Red(upright[230, 115]) && Red(upright[201, 101]), $"{upright[230, 115]:X6}");
        Assert.False(Red(upright[10, 115]), $"{upright[10, 115]:X6}");
        Assert.True(Blue(upright[110, 235]) && !Blue(upright[110, 5]), $"{upright[110, 235]:X6} {upright[110, 5]:X6}");
        Assert.True(Green(upright[100, 100]), $"{upright[100, 100]:X6}");
        // half round, the same picture turned
        Assert.Null(PartPictures.Difference(PartPictures.Turned(pictures[0]), pictures[2]));
        Assert.Null(PartPictures.Difference(PartPictures.Turned(pictures[1]), pictures[3]));
        Assert.NotNull(PartPictures.Difference(pictures[0], pictures[1]));
    }

    [SimulatorFact]
    public async Task The_simulator_says_how_to_name_an_e_paper_panels_pins()
    {
        var uf2 = Build(NoPaper, "Usage");

        var run = await Rp2040Simulator.RunAsync(uf2, 100, "--spi", "0=ssd1680-213@17");

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("--spi takes for a ssd1680-213 <bus>=ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>], not '0=ssd1680-213@17'.",
            run.Errors, StringComparison.Ordinal);
    }

    private static bool Red(int rgb) => rgb >> 16 > 200 && (rgb >> 8 & 0xFF) < 60 && (rgb & 0xFF) < 60;

    private static bool Green(int rgb) => rgb >> 16 < 60 && (rgb >> 8 & 0xFF) > 200 && (rgb & 0xFF) < 60;

    private static bool Blue(int rgb) => rgb >> 16 < 60 && (rgb >> 8 & 0xFF) < 60 && (rgb & 0xFF) > 200;

    // the PCD8544's colours as chipsim draws them: dark on, light off
    private static int[,] Lcd(bool[,] dark)
    {
        var pixels = new int[dark.GetLength(0), dark.GetLength(1)];
        for (var y = 0; y < dark.GetLength(1); y++)
        {
            for (var x = 0; x < dark.GetLength(0); x++)
            {
                pixels[x, y] = dark[x, y] ? 0x1C2818 : 0xA9B89A;
            }
        }

        return pixels;
    }

    private static IEnumerable<string> ModelLines(SimulatorRun run, string start) =>
        run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Select(line => line.IndexOf(start, StringComparison.Ordinal) is var at and >= 0
            ? line[at..] : null).OfType<string>();

    private static List<string> Lines(SimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private string Build(string source, string name) =>
        PicoBuild.Build(source, name, Path.Combine(_scratch, name), PicoBuild.Pico, [PicoBuild.ComponentsAssembly]).Uf2;
}
