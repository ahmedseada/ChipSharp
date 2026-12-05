using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// What <c>chipsharp check</c> and the build refuse on <c>esp32c6-supermini</c>, before the program runs: a pin the board
/// keeps (the USB port's 12 and 13) or the package does not have (10, 11, 24-30), an analog input outside GPIO0-GPIO6, a
/// clock the chip's timers or buses do not make with its 40 MHz crystal, UART0 off its own pins, and a program that does
/// not fit in the SRAM. A <c>Pull.Down</c> is the chip's own and is allowed, as are the board's LED, RGB LED and BOOT pins.
/// </summary>
public sealed class Esp32c6CheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string Problems(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
        var check = Esp32c6Build.Check(assembly, "Refused", Esp32c6Build.Board);
        Assert.False(check.IsSupported);
        return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
    }

    [Fact]
    public void A_pull_down_and_the_pins_the_board_leaves_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Input(9, Pull.Up);
            Pin.Input(14, Pull.Down);
            Pin.Output(15);
            Pin.Output(8);
            Pin.Output(23);
            Adc.Input(0);
            Adc.Input(6);
            Pwm.Output(18, 1_000_000);
            Pwm.Output(2, 1);
            I2c.Open(0, 20, 19, 1_000_000);
            Spi.Open(0, 7, 5, 6, 20_000_000, 0);
            Uart.Open(0, 16, 17, 115200);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");

        var check = Esp32c6Build.Check(assembly, "Allowed", Esp32c6Build.Board);
        Assert.True(check.IsSupported, string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line))));
    }

    [Fact]
    public void The_USB_pins_the_pins_the_package_lacks_and_an_analog_input_past_GPIO6_are_refused()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(12);
            Pin.Output(13);
            Pin.Output(10);
            Pin.Input(24, Pull.Down);
            Pin.Watch(11);
            Adc.Input(7);
            Pwm.Output(30, 50);
            Uart.Open(0, 4, 5, 9600);
            """);

        Assert.Contains("12 cannot be a pin a program uses", problems);
        Assert.Contains("13 cannot be a pin a program uses", problems);
        Assert.Contains("10 cannot be a pin a program uses", problems);
        Assert.Contains("24 cannot be a pin a program uses", problems);
        Assert.Contains("11 cannot be watched", problems);
        Assert.Contains("GPIO 7 cannot be an analog input", problems);
        Assert.Contains("30 cannot be a PWM output", problems);
        Assert.DoesNotContain("needs a pull-down", problems);
    }

    [Fact]
    public void A_frequency_the_40_MHz_crystal_does_not_make_is_refused_with_the_range_it_makes()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pwm.Output(2, 0);
            I2c.Open(0, 20, 19, 100);
            Spi.Open(0, 7, 5, 6, 26_000_000, 0);
            Spi.Open(0, 7, 5, 6, 39_000, 0);
            Uart.Open(0, 16, 17, 99);
            """);

        Assert.Contains("It makes 1 to 1000000 Hz.", problems);
        Assert.Contains("It makes 200 to 1000000 Hz.", problems);
        Assert.Contains("an SPI clock of 26000000 Hz", problems);
        Assert.Contains("an SPI clock of 39000 Hz", problems);
        Assert.Contains("It makes 39062 to 20000000 Hz.", problems);
        Assert.Contains("It makes 100 to 3000000 baud.", problems);
    }

    [Fact]
    public void A_program_larger_than_the_SRAM_stops_the_build_saying_how_much_it_needs()
    {
        var error = Assert.Throws<ChipSharp.Abstractions.ChipSharpException>(() => Esp32c6Build.Build("""
            static class Program
            {
                static readonly int[] Table = new int[130_000];
                static volatile int sink;

                static void Main()
                {
                    Table[sink] = 1;
                    sink = Table[sink + 1];
                }
            }
            """, "Big", _scratch));

        Assert.Contains("Big does not fit in target 'esp32c6-supermini'", error.Message);
        Assert.Contains("and the stack (16 KB, link.stack) need ", error.Message);
    }
}
