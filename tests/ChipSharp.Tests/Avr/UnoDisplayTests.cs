using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' displays on the simulated Uno (avr8js), unchanged from the Pico's (<see cref="DisplaySimulatorTests"/>)
/// but for the pins, with what tools/avr-sim shares with rp2040js (no model of a display): the SSD1306 against the
/// BMP280 model at 0x3C, which takes every byte, on the Uno's I2C bus (A4, A5), its set-up, windows and glyphs in the
/// bus's log; the TM1637 on D2 and D3, its frames decoded from the pins' log; the MAX7219 and the ST7789 TFT on the
/// Uno's SPI (D13, D11), with the 74HC595 model's latch on their chip select D10, whose outputs show the last byte of
/// each transfer, and the TFT's DC (D9) low for each command byte only. On the 8-bit chip, with no heap; the results
/// said with <see cref="UnoSay"/>.
/// </summary>
public sealed class UnoDisplayTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task Ssd1306_sends_its_set_up_window_and_glyphs_byte_for_byte_on_the_Unos_bus()
    {
        var program = Build("UnoSsd1306", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            I2c.Open(0, sda: 18, scl: 19, frequency: 400_000);
            var oled = new Ssd1306(0);
            Say.Bool(oled.Open());
            oled.Write(0, 0, "Hi");
            oled.Write(19, 1, 42);
            Say.Bool(new Ssd1306(0, 0x3D).Open());
            Say.Line();
            """);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000, "--i2c", "0:0x3C=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("TF\n", Encoding.ASCII.GetString(run.Usart0));
        Span<byte> setup = stackalloc byte[Ssd1306.InitLength];
        List<string> expected =
        [
            DisplaySimulatorTests.Write(setup[..Ssd1306.Init(64, setup)]), DisplaySimulatorTests.Window(0, 127, 0, 7, false),
            .. DisplaySimulatorTests.Zeros(32), "write 00 af",
            DisplaySimulatorTests.Window(0, 127, 0, 0, false), DisplaySimulatorTests.Glyph('H'), DisplaySimulatorTests.Glyph('i'),
            DisplaySimulatorTests.Window(114, 127, 1, 1, false), DisplaySimulatorTests.Glyph('4'), DisplaySimulatorTests.Glyph('2'),
        ];
        Assert.Equal([.. expected.Select(line => "I2C0 0x3c " + line)], run.After("I2C0 0x3c"));
        Assert.Equal(["I2C0 0x3d write: no answer"], run.After("I2C0 0x3d"));
    }

    [AvrSimulatorFact]
    public async Task Tm1637_sends_its_three_frames_least_significant_bit_first_on_D2_and_D3()
    {
        var program = Build("UnoTm1637", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            var display = new Tm1637(clk: 2, dio: 3);
            Say.Bool(display.Number(42));
            Say.Bool(display.Time(12, 34));
            Say.Bool(display.Brightness(2));
            Say.Bool(display.Number(-5));
            Say.Line();
            """);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("FFFF\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(DisplaySimulatorTests.Tm1637Expected(),
            DisplaySimulatorTests.Tm1637Frames(run.Pins.Select(p => (p.Pin, p.State)), "D2", "D3"));
        Assert.DoesNotContain(run.Pins, p => p.Pin is "D2" or "D3" && p.State == "high");
    }

    [AvrSimulatorFact]
    public async Task Max7219_raises_load_after_each_chains_words_and_its_nearest_chip_gets_the_last_word()
    {
        var program = Build("UnoMax7219", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
            var matrix = new Max7219(bus: 0, cs: 10, count: 2);
            matrix.Open();
            matrix.Row(0, 0, 0x81);
            matrix.Row(1, 0, 0xFF);
            matrix.Text("Hi");
            matrix.Number(-42);
            matrix.Brightness(3);
            Say.Number(matrix.Count);
            Say.Line();
            """);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000, "--spi", "0=74hc595@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("2\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(["SPI0 mode 0, 1000000 Hz"], run.After("SPI0 mode"));
        var latched = DisplaySimulatorTests.Max7219Latched(count: 2);
        Assert.Equal([.. DisplaySimulatorTests.ShiftRegisterLines(latched).Select(line => "SPI0 " + line)], run.After("SPI0 74HC595"));
        // LOAD (D10, which SPI's Open makes an output too, then the driver) low and high around each of the transfers
        var load = run.Pins.Where(p => p.Pin == "D10").Select(p => p.State).ToList();
        Assert.Equal(Enumerable.Repeat<string[]>(["low", "high"], latched.Count).SelectMany(x => x), load.TakeLast(2 * latched.Count));
        Assert.InRange(load.Count - 2 * latched.Count, 1, 4);
    }

    [AvrSimulatorFact]
    public async Task Tft_holds_DC_low_for_each_command_byte_only_and_ends_each_transfer_with_its_last_byte()
    {
        var program = Build("UnoTft", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 8_000_000, mode: 0);
            var tft = new Tft(bus: 0, cs: 10, dc: 9, reset: 8, panel: TftPanel.St7789);
            tft.Open();
            tft.Rect(236, 316, 10, 10, 0x1234);
            tft.Pixel(5, 6, 0xF81F);
            tft.Write(0, 0, "A", Tft.White, 0x00AA);
            tft.Rect(240, 0, 5, 5, Tft.Red);
            Say.Number(tft.Width);
            Say.Space();
            Say.Number(tft.Height);
            Say.Line();
            """);

        var run = await AvrSimulator.RunAsync(program.Hex, 1500, "--spi", "0=74hc595@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("240 320\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(["SPI0 mode 0, 8000000 Hz"], run.After("SPI0 mode"));
        var (pins, latched) = DisplaySimulatorTests.TftExpected(TftPanel.St7789, rotation: 0, cs: "D10", dc: "D9", reset: "D8",
            drawings: 3, lastBytes: [0x34, 0x1F, 0xAA]);
        Assert.Equal(pins, DisplaySimulatorTests.TftPins(run.Pins.Select(p => (p.Pin, p.State)), "D10", "D9", "D8"));
        Assert.Equal([.. DisplaySimulatorTests.ShiftRegisterLines(latched).Select(line => "SPI0 " + line)], run.After("SPI0 74HC595"));
    }

    private AvrProgram Build(string name, string source) =>
        UnoProgram.BuildCSharp(_scratch, name, source + UnoSay.Source, PicoBuild.ComponentsAssembly);
}
