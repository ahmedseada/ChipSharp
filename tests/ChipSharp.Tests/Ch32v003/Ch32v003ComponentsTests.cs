using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// ChipSharp.Components' drivers and the chip's peripherals on WCH's CH32V003 evaluation board, in chipsim's ch32v003:
/// the same C# as on the Pico, the Uno, the STM8 and the ESP32-C5 but for the pins. Lcd on I2C1 (SDA PC1, SCL PC2) with
/// the simulated 16x2 LCD on a PCF8574 at 0x27, Ds1307 with the simulated DS1307 (DateTime and all), SevenSegment on
/// seven pins and its patterns to a 74HC595 over SPI1 (SCK PC5, MOSI PC6, the latch on PC4); an analog input against
/// VDD, PWM on TIM2 and a servo's pulse on TIM1. What each takes of the chip's 16 KB of flash and 2 KB of SRAM is in
/// the test's output and its messages, and held to what it takes now with some room.
/// </summary>
public sealed class Ch32v003ComponentsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void The_Lcd_driver_shows_text_and_numbers_on_a_1602_on_I2C1()
    {
        var program = Build("Ch32Lcd", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 17, scl: 18, frequency: 100_000);
            if (Lcd.Open(0, 0x27, columns: 16, rows: 2))
            {
                Lcd.Line(0, "Hello, CH32!");
                Lcd.Write(0, 1, "count");
                for (var count = 0; count <= 2; count++)
                {
                    Lcd.Write(6, 1, count * 250);
                    Timing.DelayMilliseconds(100);
                }
            }

            Pin.Output(24);
            Pin.Write(24, Lcd.Open(0, 0x3F, 16, 2)); // nothing there: false at once
            """);

        var run = Run(program, 1000, "--i2c", "0:0x27=lcd1602");

        Assert.Empty(run.After("LCD 0x27 busy"));
        Assert.Equal(
            [
                "LCD 0x27: |Hello, CH32!    |", "LCD 0x27: |count 0         |",
                "LCD 0x27: |Hello, CH32!    |", "LCD 0x27: |count 250       |",
                "LCD 0x27: |Hello, CH32!    |", "LCD 0x27: |count 500       |",
            ],
            run.After("LCD 0x27: "));
        Assert.Equal(["LCD 0x27 backlight on"], run.After("LCD 0x27 backlight"));
        Assert.Equal(["I2C0 100000 Hz"], run.After("I2C0 1"));
        Assert.Equal(["I2C0 0x3f write: no answer"], run.After("I2C0 0x3f"));
        Assert.Equal("low", run.Pins.Last(p => p.Pin == "PD0").State);
        AssertSize(program, 7 * 1024, 128);
    }

    [PicoFact]
    public void The_Ds1307_driver_reads_the_clocks_date_sets_it_and_starts_a_halted_one()
    {
        var program = Build("Ch32Ds1307", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 17, scl: 18, frequency: 400_000);
            Console.WriteLine(Ds1307.Open(0) ? "open" : "no clock");
            Console.WriteLine(Ds1307.Running ? "running" : "halted");
            Show(Ds1307.Read());
            if (!Ds1307.Running)
            {
                Ds1307.Write(new DateTime(2026, 11, 28, 23, 59, 58));
            }

            Timing.DelayMilliseconds(2500);
            Show(Ds1307.Read());

            static void Show(DateTime time)
            {
                Console.Write(time.Year);
                Console.Write('-');
                Console.Write(time.Month);
                Console.Write('-');
                Console.Write(time.Day);
                Console.Write(' ');
                Console.Write(time.Hour);
                Console.Write(':');
                Console.Write(time.Minute);
                Console.Write(':');
                Console.WriteLine(time.Second);
            }
            """);

        var running = Run(program, 4000, "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00");
        var halted = Run(program, 4000, "--i2c", "0:0x68=ds1307@halted");
        var none = Run(program, 4000);

        Assert.Equal("open\r\nrunning\r\n2026-11-27 18:0:0\r\n2026-11-27 18:0:2\r\n", Text(running));
        Assert.Equal("open\r\nhalted\r\n2000-1-1 0:0:0\r\n2026-11-29 0:0:0\r\n", Text(halted));
        Assert.StartsWith("no clock\r\nhalted\r\n", Text(none), StringComparison.Ordinal);
        AssertSize(program, 14 * 1024, 128);
    }

    [PicoFact]
    public void SevenSegment_lights_its_pins_and_its_patterns_go_to_a_74HC595_over_SPI1()
    {
        var program = Build("Ch32SevenSegment", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            // A to G on PD0, PD2, PD3, PD4, PC0, PC1 and PC2
            var display = new SevenSegment(a: 24, b: 26, c: 27, d: 28, e: 16, f: 17, g: 18);
            display.Show(7);

            const int Latch = 20; // PC4
            Pin.Output(Latch);
            Spi.Open(0, sck: 21, tx: 22, rx: -1, frequency: 1_000_000, mode: 0);
            Span<byte> pattern = stackalloc byte[1];
            pattern[0] = SevenSegment.Pattern(4);
            Spi.Write(0, pattern);
            Pin.Write(Latch, true);
            """);

        var run = Run(program, 200, "--spi", "0=74hc595@PC4");

        // 7 is A, B and C
        string[] segments = ["PD0", "PD2", "PD3", "PD4", "PC0", "PC1", "PC2"];
        Assert.Equal(["high", "high", "high", "low", "low", "low", "low"],
            segments.Select(pin => run.Pins.Last(p => p.Pin == pin).State));
        // 48 MHz / 64, the fastest at or below 1 MHz; 4 is 0x66: B, C, F and G
        Assert.Equal(["SPI0 mode 0, 750000 Hz"], run.After("SPI0 mode"));
        Assert.Equal(["SPI0 74HC595 Q1 high", "SPI0 74HC595 Q2 high", "SPI0 74HC595 Q5 high", "SPI0 74HC595 Q6 high"],
            run.After("SPI0 74HC595"));
        AssertSize(program, 4 * 1024, 96);
    }

    [PicoFact]
    public void The_ADC_reads_against_VDD_and_TIM1_and_TIM2_make_a_duty_and_a_servos_pulse()
    {
        var program = Build("Ch32Analog", """
            using System;
            using ChipSharp.Hardware;

            Adc.Input(28);
            Console.WriteLine(Adc.Read(28));
            Console.WriteLine((int)(Adc.Volts(28) * 100));

            Pwm.Output(27, 2000);          // PD3, TIM2's channel 2
            Pwm.Duty(27, 0.25);
            Pwm.Output(26, 50);            // PD2, TIM1's channel 1: a servo
            Pwm.PulseMicroseconds(26, 1500);
            Timing.DelayMilliseconds(60);
            Pwm.Duty(27, 0.75);
            Pwm.PulseMicroseconds(26, 1000);
            Timing.DelayMilliseconds(60);
            """);

        var run = Run(program, 300, "--adc", "PD4=1.65V");

        Assert.Equal("512\r\n165\r\n", Text(run));
        var duty = run.After("PD3 PWM");
        Assert.Contains("PD3 PWM 2000.00 Hz, duty 25.00% (125.00 us high)", duty);
        Assert.Contains("PD3 PWM 2000.00 Hz, duty 75.00% (375.00 us high)", duty);
        var servo = run.After("PD2 PWM");
        Assert.Contains("PD2 PWM 50.00 Hz, duty 7.50% (1500.00 us high)", servo);
        Assert.Contains("PD2 PWM 50.00 Hz, duty 5.00% (1000.00 us high)", servo);
        AssertSize(program, 10 * 1024, 128);
    }

    /// <summary>
    /// A frequency only the running program knows: chipsharp check refuses two constants on one timer (see
    /// <see cref="Ch32v003CheckTests"/>), the runtime what it cannot see.
    /// </summary>
    [PicoFact]
    public void A_second_frequency_on_a_timer_stops_the_program_saying_so()
    {
        var program = Build("Ch32Mistakes", """
            using ChipSharp.Hardware;

            Pwm.Output(28, 1000);          // PD4, TIM2's channel 1
            Pwm.Output(16, Program.Hertz); // PC0, TIM2's channel 3: another frequency

            partial class Program
            {
                public static int Hertz = 2000;
            }
            """);

        var run = Simulation.Run(SimulationOptions.Parse("ch32v003", [program.OutputPath, "--ms", "100"]));

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains("Unhandled exception. System.InvalidOperationException: Pin 16 shares TIM2 with pin 28, which runs " +
            "at 1000 Hz: a timer's pins have one frequency. Give both the same, or stop pin 28 first.", Text(run));
    }

    /// <summary>
    /// A second pin of an EXTI line watched, a pin only the running program knows: chipsharp check refuses two
    /// constants (see <see cref="Ch32v003CheckTests"/>), the runtime what it cannot see.
    /// </summary>
    [PicoFact]
    public void A_second_pin_of_an_EXTI_line_watched_stops_the_program_saying_so()
    {
        var program = Build("Ch32Lines", """
            using ChipSharp.Hardware;

            Pin.WatchFalling(19);          // PC3: EXTI line 3
            Pin.Watch(Program.Other);      // PD3: line 3 too

            partial class Program
            {
                public static int Other = 27;

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(24);
            }
            """);

        var run = Simulation.Run(SimulationOptions.Parse("ch32v003", [program.OutputPath, "--ms", "100"]));

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains("Unhandled exception. System.InvalidOperationException: Pin 27 cannot be watched while pin 19 is: " +
            "the CH32V003 watches one pin of each number at a time (EXTI line 3). Unwatch pin 19 first.",
            Text(run));
    }

    /// <summary>Builds C# (with ChipSharp.Components) for the board, as chipsharp build -t ch32v003-evt does.</summary>
    private BuildResult Build(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(_scratch, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "ch32v003-evt",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            UseCache = false,
        });
    }

    private static SimulationResult Run(BuildResult program, double milliseconds, params string[] options)
    {
        var run = Simulation.Run(SimulationOptions.Parse("ch32v003",
            [program.OutputPath, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]));
        Assert.True(run.ExitCode == 0, $"{program.Memory}\n{run}");
        Assert.True(run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal), $"{program.Memory}\n{run}");
        return run;
    }

    /// <summary>The program takes at most <paramref name="flash"/> bytes of flash and <paramref name="sram"/> of SRAM.</summary>
    private void AssertSize(BuildResult program, ulong flash, ulong sram)
    {
        output.WriteLine($"{Path.GetFileName(program.OutputPath)}: {program.Memory}");
        Assert.True(program.Memory.Code!.Used <= flash && program.Memory.Data!.Used <= sram,
            $"{Path.GetFileName(program.OutputPath)}: {program.Memory}");
    }

    private static string Text(SimulationResult run) => Encoding.UTF8.GetString(run.SerialOf("USART1"));
}
