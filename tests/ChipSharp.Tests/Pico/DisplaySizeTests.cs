using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Two of ChipSharp.Components' displays built for each chip they fit, as chipsharp build builds them: the SSD1306 OLED
/// in text mode (set up, lines, a number, contrast, inverse, on, clear) and with a picture drawn by
/// <see cref="Components.Frame"/> on a 128x32 buffer of the program's (a line, a rectangle, a pixel, text) and shown;
/// and the ILI9341 TFT (set up, filled, a rectangle, a line, text at two scales, a number). Each is held to what it was
/// measured to add over the same calls of <see cref="ChipSharp.Hardware.I2c"/>, <see cref="ChipSharp.Hardware.Spi"/>,
/// <see cref="ChipSharp.Hardware.Pin"/> and <see cref="ChipSharp.Hardware.Timing"/> with no part, a little above, flash
/// and RAM (<see cref="PartSizes"/>): on the Pico, the Uno, the CH32V003, the ESP32-C5, the ESP32 and the ESP32-S3; the
/// STM8S103 is not a goal for either. Each figure has the 475 bytes of <see cref="Components.Font5x7"/> in it (in DRAM
/// on the ESP32, with the set-up tables). What each takes is in the test's output and in docs/components/displays.md,
/// "OLED" and "Colour TFT". (DisplayLogicTests checks their byte streams on .NET, <see cref="DisplaySimulatorTests"/>
/// and UnoDisplayTests run them in the simulators.)
/// </summary>
public sealed class DisplaySizeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    // the bare programs: the calls each display makes, on the same pins
    private static readonly Dictionary<string, (string Body, bool I2c, bool Spi)> Bases = new()
    {
        ["I2C write"] = ("Span<byte> b = stackalloc byte[33]; var ok = I2c.Write(B, 0x3C, b);", true, false),
        ["SPI write, pins, waits"] = ("Pin.Output(CS); Pin.Write(CS, true); Pin.Output(DC); Pin.Write(DC, true); Pin.Output(RST); " +
            "Pin.Write(RST, true); Span<byte> b = stackalloc byte[64]; Spi.Write(S, b); Timing.DelayMilliseconds(b[0]); " +
            "var ok = b[1] == 1;", false, true),
    };

    private static readonly PartProgram[] Parts =
    [
        new("Ssd1306 text", "I2C write", """
            var oled = new Ssd1306(B);
            var ok = oled.Open();
            oled.Line(0, "Hello, OLED");
            oled.Write(0, 2, "count");
            oled.Write(6, 2, 42);
            oled.Contrast(128);
            oled.Invert(false);
            oled.On(true);
            oled.Clear();
            """),
        new("Ssd1306 picture", "I2C write", """
            var oled = new Ssd1306(B, height: 32);
            var ok = oled.Open();
            Span<byte> frame = stackalloc byte[512];
            Frame.Clear(frame);
            Frame.Line(frame, 128, 0, 0, 127, 31, on: true);
            Frame.Rect(frame, 128, 10, 5, 40, 20, fill: false, on: true);
            Frame.Pixel(frame, 128, 64, 16, true);
            Frame.Text(frame, 128, 10, 12, "Hello");
            ok = ok && oled.Show(frame) && Frame.Get(frame, 128, 0, 0);
            """),
        new("Tft", "SPI write, pins, waits", """
            var tft = new Tft(S, cs: CS, dc: DC, reset: RST, panel: TftPanel.Ili9341, rotation: 1);
            tft.Open();
            tft.Fill(Tft.Black);
            tft.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
            tft.Line(0, 0, 50, 30, Tft.Green);
            tft.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);
            tft.Write(10, 100, 42, Tft.White, Tft.Black);
            var ok = tft.Width == 320;
            """),
    ];

    // what each part adds over its base, flash and RAM in bytes, as measured, a little above (PartSizes)
    private static readonly string[] Targets = ["pico", "uno", "ch32v003-evt", "esp32c5-devkitc", "esp32-devkitc", "esp32s3-devkitc"];

    private static readonly Dictionary<string, (int Flash, int Ram)[]> Budgets = new()
    {
        //                       pico   uno  ch32v003 esp32c5 esp32 esp32s3
        ["Ssd1306 text"] = [(1824, 0), (3600, 64), (2032, 0), (2016, 2016), (1984, 736), (1984, 2704)],
        ["Ssd1306 picture"] = [(2544, 0), (4640, 64), (2528, 0), (2480, 2480), (2224, 736), (2224, 2960)],
        ["Tft"] = [(2640, 0), (7552, 64), (3104, 0), (2912, 2928), (2192, 960), (2192, 3152)],
    };

    [PicoFact]
    public Task On_the_Pico_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Pico);

    [AvrFact]
    public Task On_the_Uno_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Uno);

    [PicoFact]
    public Task On_the_CH32V003_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Ch32v003);

    [PicoFact]
    public Task On_the_ESP32_C5_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32c5);

    [XtensaFact]
    public Task On_the_ESP32_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32);

    [XtensaFact]
    public Task On_the_ESP32_S3_each_display_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32s3);

    private Task Measure(PartBoard board)
    {
        var column = Array.IndexOf(Targets, board.Target);
        return PartSizes.MeasureAsync(output, _scratch, board, Bases, Parts, part => Budgets[part][column]);
    }
}
