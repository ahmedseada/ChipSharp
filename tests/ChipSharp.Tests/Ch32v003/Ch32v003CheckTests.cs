using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// What <c>chipsharp check</c> refuses on <c>ch32v003-evt</c>, before the program runs: PD1 (SWIO) and PD7 (NRST), and
/// the board's crystal pins PA1 and PA2, as plain pins or watched, as analog inputs or PWM outputs; USART1 on other pins
/// than PD5 and PD6, or a port other than 0; I2C1 on other pins than PC1 and PC2, SPI1 on others than PC5, PC6 and PC7, a
/// clock or a PWM frequency the chip does not make, a pin that is not an analog input or a PWM output, and
/// Adc.Temperature, as the chip has no temperature sensor. A <c>Pull.Down</c>, the timer, pin and uart events, the clock,
/// the console, the buses, the analog inputs and PWM on their pins are the chip's and allowed.
/// </summary>
public sealed class Ch32v003CheckTests
{
    private static string Problems(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
        var check = Ch32v003Build.Check(assembly, "Refused", Ch32v003Build.Board);
        Assert.False(check.IsSupported);
        return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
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

        Assert.Contains("25 cannot be a pin a program uses", problems);
        Assert.Contains("31 cannot be a pin a program uses", problems);
        Assert.Contains("1 cannot be a pin a program uses", problems);
        Assert.Contains("2 cannot be watched", problems);
        Assert.Contains("25 cannot be watched", problems);
    }

    [Fact]
    public void USART1_on_other_pins_or_another_port_is_refused()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Uart.Open(0, 24, 30, 9600);
            Uart.Open(1, 29, 30, 9600);
            """);

        Assert.Contains("24 cannot be UART0's TX", problems);
        Assert.Contains("has no UART1", problems);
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

        Assert.Contains("18 is not an SDA pin of I2C bus 0", problems);
        Assert.Contains("17 is not an SCL pin of I2C bus 0", problems);
        Assert.Contains("an I2C clock of 1000000 Hz", problems);
        Assert.Contains("I2C bus 1", problems);
        Assert.Contains("22 is not an SCK pin of SPI bus 0", problems);
        Assert.Contains("21 is not a TX pin of SPI bus 0", problems);
        Assert.Contains("24 is not an RX pin of SPI bus 0", problems);
        Assert.Contains("an SPI clock of 100000 Hz", problems);
        Assert.Contains("SPI mode 4", problems);
        Assert.Contains("24 cannot be an analog input", problems);
        Assert.Contains("2 cannot be an analog input", problems);
        Assert.Contains("1 cannot be a PWM output", problems);
        Assert.Contains("21 cannot be a PWM output", problems);
        Assert.Contains("a PWM frequency of 25000000 Hz", problems);
        Assert.Contains("Adc.Temperature needs the chip's temperature sensor, and the target 'ch32v003-evt' has none", problems);
    }
}
