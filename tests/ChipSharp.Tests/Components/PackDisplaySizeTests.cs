using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using PicoPartSizes = ChipSharp.Tests.Pico.PartSizes;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The displays of packs B and E2 built for the Pico and the Uno, as chipsharp build builds them, each held to what
/// docs/components/displays.md says it takes, a little above (10%): the Nokia 5110's PCD8544 with text and with a picture, the
/// SSD1680 e-paper in bands, the round GC9A01 ("What these three take"), and the 320x480 ST7796 and ILI9488 ("Colour TFTs of
/// 320x480 pixels"), each over the same calls of Spi, Pin and Timing with no display, as that page measures them. None has
/// RAM of its own (the Uno's 46 bytes are System.String's type information, for the text). The figures go to the test's
/// output. (<see cref="PackBPartsProgramTests"/> and <see cref="PackE2PartsProgramTests"/> run them.)
/// </summary>
public sealed class PackDisplaySizeTests(ITestOutputHelper output) : IDisposable
{
    private const string Draw = """
        var b0 = 1;
        DISPLAY.Fill(Tft.Black);
        DISPLAY.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
        DISPLAY.Line(0, 0, 50, 30, Tft.Green);
        DISPLAY.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);
        DISPLAY.Write(10, 100, 42, Tft.White, Tft.Black);
        var ok = b0 > 0;
        """;

    private static readonly Dictionary<string, (string Body, bool I2c, bool Spi)> Bases = new()
    {
        ["SPI write, pins, waits"] = ("Pin.Output(CS); Pin.Write(CS, true); Pin.Output(DC); Pin.Write(DC, true); Pin.Output(RST); " +
            "Pin.Write(RST, true); Pin.Input(P1); Span<byte> b = stackalloc byte[64]; Spi.Write(S, b); Timing.DelayMilliseconds(b[0]); " +
            "var ok = b[1] == 1 && Pin.Read(P1);", false, true),
    };

    private static readonly PartProgram[] Parts =
    [
        new("Pcd8544 text", "SPI write, pins, waits", """
            var lcd = new Pcd8544(S, cs: CS, dc: DC, reset: RST);
            lcd.Open();
            lcd.Line(0, "Hello, LCD");
            lcd.Write(0, 2, "count");
            lcd.Write(6, 2, 42);
            lcd.Contrast(60);
            lcd.Invert(true);
            lcd.On(true);
            lcd.Clear();
            var ok = true;
            """),
        new("Pcd8544 picture", "SPI write, pins, waits", """
            var lcd = new Pcd8544(S, cs: CS, dc: DC, reset: RST);
            lcd.Open();
            Span<byte> frame = stackalloc byte[Pcd8544.FrameLength];
            Frame.Line(frame, Pcd8544.Width, 0, 0, 83, 47, on: true);
            Frame.Rect(frame, Pcd8544.Width, 10, 5, 40, 20, fill: false, on: true);
            Frame.Text(frame, Pcd8544.Width, 10, 30, "Hello");
            lcd.Show(frame);
            var ok = Frame.Get(frame, Pcd8544.Width, 0, 0);
            """),
        new("Ssd1680 bands", "SPI write, pins, waits", """
            var paper = new Ssd1680(S, cs: CS, dc: DC, reset: RST, busy: P1, Ssd1680Panel.Size122x250, rotation: 1);
            var ok = paper.Open();
            Span<byte> band = stackalloc byte[250];
            for (var top = paper.FirstBand; top < paper.Height; top += 8)
            {
                Frame.Clear(band);
                Frame.Line(band, 250, 0, -top, 249, 121 - top, on: true);
                ok &= paper.Write(top, band);
            }

            ok &= paper.Refresh();
            paper.Sleep();
            """),
        new("Gc9a01", "SPI write, pins, waits", "var display = new Gc9a01(S, cs: CS, dc: DC, reset: RST, rotation: 1);\ndisplay.Open();\n" +
            Draw.Replace("DISPLAY", "display", StringComparison.Ordinal)),
        new("St7796", "SPI write, pins, waits", "var display = new St7796(S, cs: CS, dc: DC, reset: RST, rotation: 1);\ndisplay.Open();\n" +
            Draw.Replace("DISPLAY", "display", StringComparison.Ordinal)),
        new("Ili9488", "SPI write, pins, waits", "var display = new Ili9488(S, cs: CS, dc: DC, reset: RST, rotation: 1);\ndisplay.Open();\n" +
            Draw.Replace("DISPLAY", "display", StringComparison.Ordinal)),
    ];

    // displays.md's whole programs less its program with no display (pico 4452, uno 4881 bytes), and 10% (the E2 TFTs'
    // page gives whole programs only, in tenths of a KB: 7.0 and 7.1 KB on the Pico, 10.3 KB on the Uno)
    private static readonly Dictionary<string, (int Pico, int Uno)> Measured = new()
    {
        ["Pcd8544 text"] = (6036 - 4452, 6937 - 4881),
        ["Pcd8544 picture"] = (6332 - 4452, 7774 - 4881),
        ["Ssd1680 bands"] = (6684 - 4452, 11869 - 4881),
        ["Gc9a01"] = (7012 - 4452, 10755 - 4881),
        ["St7796"] = (7219 - 4452, 10598 - 4881),
        ["Ili9488"] = (7321 - 4452, 10598 - 4881),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    [RunsLong]
    public Task On_the_Pico_each_pack_display_takes_at_most_what_its_page_says() =>
        PicoPartSizes.MeasureAsync(output, _scratch, PartBoard.Pico, Bases, Parts, part => (Measured[part].Pico * 11 / 10, 0));

    [AvrFact]
    [RunsLong]
    public Task On_the_Uno_each_pack_display_takes_at_most_what_its_page_says() =>
        PicoPartSizes.MeasureAsync(output, _scratch, PartBoard.Uno, Bases, Parts, part => (Measured[part].Uno * 11 / 10, 64));
}
