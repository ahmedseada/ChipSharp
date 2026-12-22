using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Wave 3's I2S and R1's LCD on direct pins in rp2040js: the I2s bus on the RP2040's PIO with DMA, against tools/rp2040-sim's
/// I2S parts (devices/i2s.mjs: an INMP441 microphone sending a 1000 Hz sine at half its scale in the left slot, a
/// MAX98357A that reports what it hears), and LcdPins (ChipSharp.Components: an HD44780 on RS, E and D4 to D7) against the
/// HD44780 on pins (devices/lcd-pins.mjs), which holds each pulse of E to the datasheet's bus timing. Never on a real board.
/// </summary>
public sealed partial class I2sLcdPinsSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task The_microphones_sine_comes_in_at_its_frequency_and_half_its_scale()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static readonly short[] Samples = new short[512];

                static void Main()
                {
                    I2s.Open(0, 14, 15, 16, -1, 16_000, 32, I2sChannels.Left);
                    I2s.Read(0, Samples);                   // the first, as the microphone starts
                    I2s.Read(0, Samples);
                    var peak = 0;
                    var rising = 0;
                    for (var i = 0; i < Samples.Length; i++)
                    {
                        peak = Math.Max(peak, Math.Abs((int)Samples[i]));
                        if (i > 0 && Samples[i - 1] < 0 && Samples[i] >= 0)
                        {
                            rising++;
                        }
                    }

                    Console.WriteLine($"peak {peak} rising {rising}");
                    I2s.Close(0);
                    while (true)
                    {
                    }
                }
            }
            """;
        var program = PicoBuild.Build(Source, "Microphone", Path.Combine(_scratch, "mic"));

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 150, "--i2s", "mic@14,15,16=1000");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("I2S microphone GPIO14/15/16: a 1000 Hz sine, left slot", run.Output);
        var line = PeakLine().Match(Encoding.ASCII.GetString(run.Uart0));
        Assert.True(line.Success, run.ToString());
        Assert.InRange(int.Parse(line.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 15_500, 16_500);
        // 512 samples at 16 kHz are 32 ms: 32 periods of 1000 Hz
        Assert.InRange(int.Parse(line.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 31, 33);
    }

    [SimulatorFact]
    public async Task The_speaker_hears_the_programs_500_Hz_in_its_left_slot_and_silence_in_the_right()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static readonly short[] Period = new short[64];

                static void Main()
                {
                    for (var i = 0; i < 32; i++)
                    {
                        Period[2 * i] = (short)(8000 * Math.Sin(2 * Math.PI * i / 32));
                    }

                    I2s.Open(0, 26, 27, -1, 15, 16_000, 32, I2sChannels.Stereo);
                    while (true)
                    {
                        I2s.Write(0, Period);
                    }
                }
            }
            """;
        var program = PicoBuild.Build(Source, "Speaker", Path.Combine(_scratch, "speaker"));

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 60, "--i2s", "speaker@26,27,15");

        Assert.True(run.ExitCode == 0, run.ToString());
        var heard = run.Output.Split('\n').Where(line => line.Contains("I2S speaker GPIO26/27/15:", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(heard);
        // past the first 10 ms, while the program's rings fill: whole periods of the sine
        // (the PIO's clock divider makes 15999 Hz of the 16 kHz asked for)
        Assert.True(heard.Skip(1).SkipLast(1).All(line => Regex.IsMatch(line,
            @"160 frames, (15999|16000) Hz, 32-bit slots; left peak (7999|8000), 500 Hz; right silent$")),
            string.Join("\n", heard));
    }

    [SimulatorFact]
    public async Task An_LCD_on_six_pins_shows_the_programs_rows_with_every_pulse_of_E_in_time()
    {
        const string Source = """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var lcd = new LcdPins(rs: 12, enable: 11, d4: 5, d5: 4, d6: 3, d7: 2);
            System.Console.WriteLine($"open {lcd.Open(16, 2)}");
            lcd.Write(0, 0, "Hello, pins");
            lcd.Write(0, 1, 2026);
            while (true)
            {
            }
            """;
        var program = PicoBuild.Build(Source, "LcdOnPins", Path.Combine(_scratch, "lcd"), PicoBuild.Pico,
            [PicoBuild.ComponentsAssembly]);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 400, "--lcd", "12,11,5,4,3,2=lcd1602");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("open True\r\n", Encoding.ASCII.GetString(run.Uart0));
        Assert.Contains("Hello, pins", run.Output);
        Assert.Contains("2026", run.Output);
        Assert.DoesNotContain("is at least", run.Output);       // no pulse of E, nor data, shorter than the datasheet's
        Assert.DoesNotContain("lost", run.Output);              // nor a write while it was busy
    }

    [GeneratedRegex(@"peak (\d+) rising (\d+)")]
    private static partial Regex PeakLine();
}
