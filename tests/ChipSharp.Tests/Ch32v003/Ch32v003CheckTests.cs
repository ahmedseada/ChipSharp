using ChipSharp.Abstractions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// What <c>chipsharp check</c> refuses on <c>ch32v003-evt</c>, before the program runs: PD1 (SWIO) and PD7 (NRST), and
/// the board's crystal pins PA1 and PA2, as plain pins or watched, as analog inputs or PWM outputs; USART1 on other pins
/// than PD5 and PD6, at a speed it does not make, or a port other than 0; I2C1 on other pins than PC1 and PC2, SPI1 on
/// others than PC5, PC6 and PC7, a clock or a PWM frequency the chip does not make, a pin that is not an analog input or
/// a PWM output, and Adc.Temperature, as the chip has no temperature sensor; two pins of one EXTI line both watched (PC3
/// and PD3), two pins of one timer at different frequencies, and what needs a heap. A <c>Pull.Down</c>, the timer, pin
/// and uart events, the clock, the console, the buses, the analog inputs and PWM on their pins, <c>double</c> (in
/// software), one pin of a line at a time and one frequency a timer are the chip's and allowed. A program too big for
/// the flash or the SRAM stops the build, saying by how much (for the flash, naming its biggest functions).
/// </summary>
public sealed class Ch32v003CheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string Problems(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
        var check = Ch32v003Build.Check(assembly, "Refused", Ch32v003Build.Board);
        Assert.False(check.IsSupported);
        return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
    }

    private static void AssertAllowed(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");
        var check = Ch32v003Build.Check(assembly, "Allowed", Ch32v003Build.Board);
        Assert.True(check.IsSupported, string.Join("\n", check.Groups.Select(group => group.Line)));
    }

    [Fact]
    public void Two_pins_of_one_EXTI_line_both_watched_are_refused_where_the_second_is_watched()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pin.Input(19, Pull.Up);
            Pin.Input(27, Pull.Up);
            Pin.WatchFalling(19);
            Pin.WatchRising(27);
            Pin.Watch(16);
            Pin.Watch(20);
            Pin.Watch(26);
            Program.Later();

            partial class Program
            {
                public static void Later() => Pin.Watch(24);

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(23);
            }
            """);

        Assert.Contains("pin 27 (PD3) cannot be watched while pin 19 (PC3) is, on the target 'ch32v003-evt'", problems);
        Assert.Contains("Both are on EXTI line 3, which watches one pin at a time: watch pins of different lines, or " +
            "Pin.Unwatch pin 19 (PC3) before watching pin 27 (PD3).", problems);
        Assert.Contains("Program.Later() at IL_0002 (call): pin 24 (PD0) cannot be watched while pin 16 (PC0) is", problems);
        // PC4 and PD2 are lines 4 and 2, which no other pin of the program takes; the first pin of a line is not refused
        Assert.DoesNotContain("pin 20 (PC4) cannot be watched", problems);
        Assert.DoesNotContain("pin 26 (PD2) cannot be watched", problems);
        Assert.DoesNotContain("pin 19 (PC3) cannot be watched", problems);
        Assert.Equal(2, problems.Split('\n').Length);
    }

    [Fact]
    public void One_pin_of_a_line_at_a_time_a_pin_watched_again_and_pins_known_only_when_it_runs_are_allowed()
    {
        AssertAllowed("""
            using ChipSharp.Hardware;

            Pin.WatchFalling(19);
            Pin.Watch(19);
            Pin.Unwatch(19);
            Pin.WatchRising(27);

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(23);
            }
            """);
        AssertAllowed("""
            using ChipSharp.Hardware;

            Pin.Watch(19);
            Pin.WatchRising(19);
            Pin.Watch(Program.Button);
            Pin.Watch(20);
            Pin.Watch(28 - Program.Button);

            partial class Program
            {
                public static int Button = 27;

                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(23);
            }
            """);
    }

    [Fact]
    public void Two_pins_of_one_timer_at_different_frequencies_are_refused_where_the_second_starts()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pwm.Output(16, 1000);
            Pwm.Output(28, 50);
            Pwm.Output(27, 1000);
            Pwm.Output(26, 50);
            Pwm.Output(19, 50);
            Pwm.Output(20, 20_000);
            """);

        Assert.Contains("pin 28 (PD4) cannot run at 50 Hz (Pwm.Output's frequency) while pin 16 (PC0) runs at 1000 Hz, " +
            "on the target 'ch32v003-evt'", problems);
        Assert.Contains("Both are TIM2's, whose outputs have one frequency: give both the same, use a pin of another " +
            "timer, or Pwm.Stop pin 16 (PC0) first.", problems);
        Assert.Contains("pin 20 (PC4) cannot run at 20000 Hz (Pwm.Output's frequency) while pin 26 (PD2) runs at 50 Hz", problems);
        Assert.Contains("Both are TIM1's", problems);
        // PD3 at TIM2's 1000 Hz and PC3 at TIM1's 50 Hz are what their timers run at
        Assert.DoesNotContain("pin 27 (PD3) cannot run", problems);
        Assert.DoesNotContain("pin 19 (PC3) cannot run", problems);
        Assert.Equal(2, problems.Split('\n').Length);
    }

    [Fact]
    public void One_frequency_a_timer_a_PWM_output_stopped_first_and_a_frequency_known_only_when_it_runs_are_allowed()
    {
        AssertAllowed("""
            using ChipSharp.Hardware;

            Pwm.Output(16, 50);
            Pwm.Output(28, 50);
            Pwm.Output(27, 50);
            Pwm.Output(26, 1000);
            Pwm.Output(20, 1000);
            Pwm.Output(19, 1000);
            """);
        AssertAllowed("""
            using ChipSharp.Hardware;

            Pwm.Output(16, 1000);
            Pwm.Stop(16);
            Pwm.Output(28, 50);
            """);
        AssertAllowed("""
            using ChipSharp.Hardware;

            Pwm.Output(16, 1000);
            Pwm.Output(28, Program.Hertz);
            Pwm.Output(28, 50);
            Pwm.Output(16, 50);

            partial class Program
            {
                public static int Hertz = 1000;
            }
            """);
    }

    [Fact]
    public void Double_and_float_math_are_allowed_as_the_chip_computes_them_in_software()
    {
        AssertAllowed("""
            using System;

            double volts = 1.65;
            Console.WriteLine(volts * 1023 / 3.3);
            Console.WriteLine(Math.Sqrt(volts) + Math.Sin(volts));
            Console.WriteLine(MathF.Atan2(1f, 2f));
            Console.WriteLine((long)(volts * 1e9) + (float)volts);
            """);
    }

    [Fact]
    public void Objects_kept_text_and_collections_are_refused_as_the_chip_has_no_heap()
    {
        var problems = Problems("""
            using System;
            using System.Collections.Generic;

            var lanes = new List<int> { 1, 2 };
            string name = "lane " + lanes.Count;
            Console.WriteLine(name);
            Console.WriteLine(new Lane(3));

            sealed class Lane(int number)
            {
                public override string ToString() => $"lane {number}";
            }
            """);

        Assert.Contains("needs a heap, and the target 'ch32v003-evt' (2 KB RAM) has no heap", problems);
        Assert.Contains("creating objects (new ...) needs a heap", problems);
        Assert.DoesNotContain("cannot be", problems);
    }

    [PicoFact]
    public void A_program_too_big_for_the_flash_stops_the_build_naming_its_biggest_functions()
    {
        var error = Assert.Throws<ChipSharpException>(() => Ch32v003Build.Build("""
            using System;

            var now = new DateTime(2026, 11, 28, 18, 5, 9);
            Console.WriteLine($"{now:D} {now:F} {now:o} {now:R}");
            Console.WriteLine(Math.Pow(now.Hour, 1.5) + Math.Exp(now.Minute));
            """, "Big", _scratch));

        Assert.Matches(@"^Big does not fit in target 'ch32v003-evt': its code, constants and the starting values of its " +
            @"variables need [0-9.]+ KB of flash, [0-9.]+ KB more than the target's 16 KB\. The biggest functions: " +
            @"ChipSharp_Library_DateTimeFormat_WriteCustom \([0-9.]+ KB\), \w+ \([0-9.]+ (KB|bytes)\), \w+ \([0-9.]+ (KB|bytes)\)\. " +
            @"Make the program smaller, or build it for a chip with more memory\.$", error.Message);
    }

    [PicoFact]
    public void A_program_too_big_for_the_SRAM_stops_the_build_counting_the_stack()
    {
        var error = Assert.Throws<ChipSharpException>(() => Ch32v003Build.Build("""
            static class Program
            {
                static readonly int[] Table = new int[400];
                static volatile int sink;

                static void Main()
                {
                    Table[sink] = 1;
                    sink = Table[sink + 1];
                }
            }
            """, "Big", _scratch));

        Assert.Matches(@"^Big does not fit in target 'ch32v003-evt': its variables \(1\.6 KB\) and the stack \(512 bytes, " +
            @"link\.stack\) need 2\.\d KB of SRAM, \d+ bytes more than the target's 2 KB\. Make the program smaller, or " +
            @"build it for a chip with more memory\.$", error.Message);
    }

    [Fact]
    public void A_pull_down_the_boards_pins_the_events_the_clock_and_USART1_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Hardware;

            Pin.Input(27, Pull.Down);
            Pin.Input(16, Pull.Up);
            Pin.Output(24);
            Pin.Output(30);
            Pin.WatchRising(27);
            Timing.EveryMilliseconds(5);
            Uart.Open(0, 29, 30, 9600);
            Uart.Open(0, 29, 30, 733);
            Uart.Open(0, 29, 30, 3_000_000);
            Uart.Watch(0);
            Clock.Start(new DateTime(2026, 11, 28));
            Console.WriteLine(Console.Read());

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed() => Pin.Toggle(24);

                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(24);

                [Interrupt(Event.Uart)]
                static void Arrived() => Uart.ReadByte(0);
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");

        var check = Ch32v003Build.Check(assembly, "Allowed", Ch32v003Build.Board);

        Assert.True(check.IsSupported, string.Join("\n", check.Groups.Select(group => group.Line)));
    }

    [Fact]
    public void The_debug_wire_the_reset_pin_and_the_crystals_pins_are_refused_as_pins_and_as_watched()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(25);
            Pin.Input(31, Pull.Up);
            Pin.Write(1, true);
            Pin.Watch(2);
            Pin.WatchFalling(25);
            """);

        Assert.Contains("pin 25 (PD1) cannot be a pin a program uses on the target 'ch32v003-evt'", problems);
        Assert.Contains("pin 31 (PD7) cannot be a pin a program uses", problems);
        Assert.Contains("pin 1 (PA1) cannot be a pin a program uses", problems);
        Assert.Contains("pin 2 (PA2) cannot be watched", problems);
        Assert.Contains("pin 25 (PD1) cannot be watched", problems);
    }

    [Fact]
    public void USART1_on_other_pins_at_a_speed_it_does_not_make_or_another_port_is_refused()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Uart.Open(0, 24, 30, 9600);
            Uart.Open(1, 29, 30, 9600);
            Uart.Open(0, 29, 30, 732);
            Uart.Open(0, 29, 30, 3_000_001);
            """);

        Assert.Contains("pin 24 (PD0) cannot be UART0's TX", problems);
        Assert.Contains("has no UART1", problems);
        Assert.Contains("a speed of 732 baud (Uart.Open's baud) is not one the target 'ch32v003-evt' makes", problems);
        Assert.Contains("a speed of 3000001 baud", problems);
        Assert.Contains("It makes 733 to 3000000 baud.", problems);
    }

    [Fact]
    public void The_buses_the_analog_inputs_and_PWM_on_their_pins_and_clocks_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, 17, 18, 400_000);
            Spi.Open(0, 21, 22, -1, 24_000_000, 3);
            Spi.Open(0, 21, -1, 23, 187_500, 0);
            Adc.Input(28);
            Console.WriteLine(Adc.Read(28) + Adc.Volts(20));
            Pwm.Output(26, 1);
            Pwm.Output(16, 24_000_000);
            Pwm.Duty(16, 0.5);
            Pwm.PulseMicroseconds(26, 1500);
            Pwm.Stop(26);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Peripherals");

        var check = Ch32v003Build.Check(assembly, "Peripherals", Ch32v003Build.Board);

        Assert.True(check.IsSupported, string.Join("\n", check.Groups.Select(group => group.Line)));
    }

    [Fact]
    public void Other_pins_clocks_and_frequencies_the_crystals_pins_and_the_temperature_are_refused()
    {
        var problems = Problems("""
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, 18, 17, 1_000_000);
            I2c.Open(1, 17, 18, 100_000);
            Spi.Open(0, 22, 21, 24, 100_000, 4);
            Adc.Input(24);
            Adc.Input(2);
            Pwm.Output(1, 1000);
            Pwm.Output(21, 1000);
            Pwm.Output(26, 25_000_000);
            Console.WriteLine(Adc.Temperature());
            """);

        Assert.Contains("pin 18 (PC2) is not an SDA pin of I2C bus 0", problems);
        Assert.Contains("pin 17 (PC1) is not an SCL pin of I2C bus 0", problems);
        Assert.Contains("an I2C clock of 1000000 Hz", problems);
        Assert.Contains("I2C bus 1", problems);
        Assert.Contains("pin 22 (PC6) is not an SCK pin of SPI bus 0", problems);
        Assert.Contains("pin 21 (PC5) is not a TX pin of SPI bus 0", problems);
        Assert.Contains("pin 24 (PD0) is not an RX pin of SPI bus 0", problems);
        Assert.Contains("an SPI clock of 100000 Hz", problems);
        Assert.Contains("SPI mode 4", problems);
        Assert.Contains("pin 24 (PD0) cannot be an analog input", problems);
        Assert.Contains("pin 2 (PA2) cannot be an analog input", problems);
        Assert.Contains("pin 1 (PA1) cannot be a PWM output", problems);
        Assert.Contains("pin 21 (PC5) cannot be a PWM output", problems);
        Assert.Contains("a PWM frequency of 25000000 Hz", problems);
        Assert.Contains("Adc.Temperature needs the chip's temperature sensor, and the target 'ch32v003-evt' has none", problems);
    }
}
