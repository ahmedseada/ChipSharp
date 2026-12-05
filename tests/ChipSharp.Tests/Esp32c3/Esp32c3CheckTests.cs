using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// What <c>chipsharp check</c> and the build refuse on <c>esp32c3-supermini</c>, before the program runs: a pin the board
/// keeps (the USB port's 18 and 19) or does not bring out (11, the flash's 12-17), an analog input outside GPIO0-GPIO4
/// (ADC2's GPIO5 too), a clock the chip's timers or buses do not make with its 40 MHz crystal, UART0 off its own pins, and
/// a program that does not fit in SRAM1. A <c>Pull.Down</c> is the chip's own and is allowed, as are the board's LED and
/// BOOT pins.
/// </summary>
public sealed class Esp32c3CheckTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string Problems(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
        var check = Esp32c3Build.Check(assembly, "Refused", Esp32c3Build.Board);
        Assert.False(check.IsSupported);
        return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
    }

    [Fact]
    public void A_pull_down_and_the_pins_the_board_leaves_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Input(9, Pull.Up);
            Pin.Input(10, Pull.Down);
            Pin.Output(8);
            Pin.Output(21);
            Pin.Input(20, Pull.Up);
            Adc.Input(0);
            Adc.Input(4);
            Pwm.Output(10, 1_000_000);
            Pwm.Output(2, 5);
            I2c.Open(0, 8, 9, 1_000_000);
            Spi.Open(0, 4, 6, 5, 20_000_000, 0);
            Uart.Open(0, 21, 20, 115200);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");

        var check = Esp32c3Build.Check(assembly, "Allowed", Esp32c3Build.Board);
        Assert.True(check.IsSupported, string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line))));
    }

    [Fact]
    public void The_USB_pins_the_flashs_pins_and_an_analog_input_past_GPIO4_are_refused()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(18);
            Pin.Output(19);
            Pin.Output(11);
            Pin.Input(12, Pull.Down);
            Pin.Watch(17);
            Adc.Input(5);
            Pwm.Output(16, 50);
            Uart.Open(0, 20, 21, 9600);
            """);

        Assert.Contains("18 cannot be a pin a program uses", problems);
        Assert.Contains("19 cannot be a pin a program uses", problems);
        Assert.Contains("11 cannot be a pin a program uses", problems);
        Assert.Contains("12 cannot be a pin a program uses", problems);
        Assert.Contains("17 cannot be watched", problems);
        Assert.Contains("GPIO 5 cannot be an analog input", problems);
        Assert.Contains("16 cannot be a PWM output", problems);
        Assert.DoesNotContain("needs a pull-down", problems);
    }

    [Fact]
    public void A_frequency_the_40_MHz_crystal_does_not_make_is_refused_with_the_range_it_makes()
    {
        var problems = Problems("""
            using ChipSharp.Hardware;

            Pwm.Output(2, 4);
            I2c.Open(0, 8, 9, 100);
            Spi.Open(0, 4, 6, 5, 26_000_000, 0);
            Spi.Open(0, 4, 6, 5, 39_000, 0);
            Uart.Open(0, 21, 20, 2_600_000);
            """);

        Assert.Contains("It makes 5 to 1000000 Hz.", problems);
        Assert.Contains("It makes 200 to 1000000 Hz.", problems);
        Assert.Contains("an SPI clock of 26000000 Hz", problems);
        Assert.Contains("an SPI clock of 39000 Hz", problems);
        Assert.Contains("It makes 39062 to 20000000 Hz.", problems);
        Assert.Contains("It makes 100 to 2500000 baud.", problems);
    }

    [Fact]
    public void A_program_larger_than_SRAM1_stops_the_build_saying_how_much_it_needs()
    {
        var error = Assert.Throws<ChipSharp.Abstractions.ChipSharpException>(() => Esp32c3Build.Build("""
            static class Program
            {
                static readonly int[] Table = new int[100_000];
                static volatile int sink;

                static void Main()
                {
                    Table[sink] = 1;
                    sink = Table[sink + 1];
                }
            }
            """, "Big", _scratch));

        Assert.Contains("Big does not fit in target 'esp32c3-supermini'", error.Message);
        Assert.Contains("and the stack (16 KB, link.stack) need ", error.Message);
    }
}
