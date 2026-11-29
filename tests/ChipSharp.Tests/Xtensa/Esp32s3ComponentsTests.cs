using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ChipSharp.Components' drivers on the simulated ESP32-S3-DevKitC-1, unchanged from the other boards' but for the pins:
/// Lcd on I2C0 (SDA GPIO8, SCL GPIO9) with the simulated 16x2 LCD at 0x27, Ds1307 with the simulated DS1307 on I2C1 (SDA
/// GPIO1, SCL GPIO2), SevenSegment's patterns to a 74HC595 over SPI3 (bus 1) through the GPIO matrix, in chipsim's
/// esp32s3, which runs the S3's I2C and SPI controllers on the ESP32-C5's models (the same generation: Esp32c5I2c,
/// Esp32c5Spi) with the S3's clocks. Espressif's QEMU models none of the S3's I2C or SPI controllers.
/// </summary>
public sealed class Esp32s3ComponentsTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void The_Lcd_driver_shows_chars_and_numbers_on_a_1602_on_the_S3s_I2C_bus()
    {
        var image = Build("S3Lcd", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 8, scl: 9, frequency: 100_000);
            if (Lcd.Open(0, 0x27, columns: 16, rows: 2))
            {
                Lcd.Line(0, "Hello, S3!");
                Lcd.Write(0, 1, "count");
                for (var count = 0; count <= 3; count++)
                {
                    Lcd.Write(6, 1, count * 250);
                    Timing.DelayMilliseconds(100);
                }
            }

            Pin.Output(4);
            Pin.Write(4, Lcd.Open(0, 0x3F, 16, 2)); // nothing there: false at once
            """);

        var run = Run(image, 1000, "--i2c", "0:0x27=lcd1602");

        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(
            [
                "LCD 0x27: |Hello, S3!      |", "LCD 0x27: |count 0         |",
                "LCD 0x27: |Hello, S3!      |", "LCD 0x27: |count 250       |",
                "LCD 0x27: |Hello, S3!      |", "LCD 0x27: |count 500       |",
                "LCD 0x27: |Hello, S3!      |", "LCD 0x27: |count 750       |",
            ],
            run.After("LCD 0x27: "));
        Assert.Equal(["I2C0 0x3f write: no answer"], run.After("I2C0 0x3f"));
        Assert.Contains("I2C0 100000 Hz", run.After("I2C0 100000"));
        Assert.Equal("low", run.Pins.Last(p => p.Pin == "GPIO4").State);
    }

    [XtensaFact]
    public void The_Ds1307_driver_reads_the_clocks_date_sets_it_and_starts_a_halted_one_on_I2C1()
    {
        var image = Build("S3Ds1307", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 1, scl: 2, frequency: 400_000);
            Console.WriteLine(Ds1307.Open(1) ? "open" : "no clock");
            Console.WriteLine(Ds1307.Running ? "running" : "halted");
            Show(Ds1307.Read());
            if (!Ds1307.Running)
            {
                Ds1307.Write(new DateTime(2026, 11, 28, 23, 59, 58));
            }

            Timing.DelayMilliseconds(2500);
            Show(Ds1307.Read());

            static void Show(DateTime time) => Console.WriteLine($"{time.Year}-{time.Month}-{time.Day} {time.Hour}:{time.Minute}:{time.Second}");
            """);

        var running = Run(image, 4000, "--i2c", "1:0x68=ds1307@2026-11-27T18:00:00");
        var halted = Run(image, 4000, "--i2c", "1:0x68=ds1307@halted");

        // the console's text, on the USB port and on UART0 both
        Assert.Equal("open\r\nrunning\r\n2026-11-27 18:0:0\r\n2026-11-27 18:0:2\r\n", Text(running, "USB"));
        Assert.Equal("open\r\nrunning\r\n2026-11-27 18:0:0\r\n2026-11-27 18:0:2\r\n", Text(running, "UART0"));
        Assert.Equal("open\r\nhalted\r\n2000-1-1 0:0:0\r\n2026-11-29 0:0:0\r\n", Text(halted, "USB"));
        Assert.Contains("I2C1 400000 Hz", running.After("I2C1 400000"));
    }

    [XtensaFact]
    public void SevenSegment_patterns_go_to_a_74HC595_over_SPI3_through_the_GPIO_matrix()
    {
        var image = Build("S3SevenSegment", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            const int Latch = 41;
            Pin.Output(Latch);
            Spi.Open(1, sck: 39, tx: 40, rx: -1, frequency: 10_000_000, mode: 0);
            Span<byte> pattern = stackalloc byte[1];
            pattern[0] = SevenSegment.Pattern(4);
            Spi.Write(1, pattern);
            Pin.Write(Latch, true);
            """);

        var run = Run(image, 200, "--spi", "1=74hc595@GPIO41");

        // 4 is 0x66: B, C, F and G; 10 MHz is the 40 MHz crystal over 4
        Assert.Equal(["SPI1 74HC595 Q1 high", "SPI1 74HC595 Q2 high", "SPI1 74HC595 Q5 high", "SPI1 74HC595 Q6 high"],
            run.After("SPI1 74HC595"));
        Assert.Contains("SPI1 mode 0, 10000000 Hz", run.After("SPI1 mode"));
    }

    /// <summary>Builds C# (with ChipSharp.Components) for the board; the image's path.</summary>
    private string Build(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(_scratch, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            UseCache = false,
        }).FlashPath;
    }

    private static SimulationResult Run(string image, double milliseconds, params string[] options)
    {
        var run = Simulation.Run(SimulationOptions.Parse("esp32s3",
            [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]));
        Assert.True(run.ExitCode == 0, run.ToString());
        return run;
    }

    private static string Text(SimulationResult run, string port) => Encoding.UTF8.GetString(run.SerialOf(port));
}
