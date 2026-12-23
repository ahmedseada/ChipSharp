using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Uno's examples on the ATmega328P on its own, run in the avr8js simulator (tools/avr-sim): each built with dotnet
/// build and chipsharp build for the board, then run as the Uno's are, the 8 MHz board's at that clock (run.mjs
/// --clock 8000000). Their times come out as the Uno's: the delays and the timer event, the console's lines (at 111111
/// baud at 8 MHz, 117647 at 16), the servo's pulses on D9, Timer0's PWM at half the Uno's frequencies, the I2C bus.
/// </summary>
public sealed partial class Atmega328pBareBoardTests
{
    /// <summary>The .dll of each example built, by the example's folder.</summary>
    private readonly Dictionary<string, string> _dlls = [];

    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("atmega328p-bare")]
    [InlineData("atmega328p-bare-16mhz")]
    public async Task The_blinks_toggle_D13_every_half_second_at_the_boards_clock(string board)
    {
        var blink = Led(await RunAsync(await BuildAsync("uno-blink", board), board, 1600));
        Assert.Equal(["low", "high", "low", "high", "low"], blink.Select(p => p.State));
        for (var i = 2; i < blink.Count; i++)
        {
            Assert.InRange(blink[i].Milliseconds - blink[i - 1].Milliseconds, 500, 500.1);
        }

        // the timer event every 500 ms from its start, which comes after the start-up's (some 0.1 ms at 8 MHz)
        var timer = Led(await RunAsync(await BuildAsync("uno-timer-blink", board), board, 1600));
        Assert.Equal(["low", "high", "low", "high"], timer.Select(p => p.State));
        Assert.InRange(timer[1].Milliseconds, 500, 500.2);
        for (var i = 2; i < timer.Count; i++)
        {
            Assert.InRange(timer[i].Milliseconds - timer[i - 1].Milliseconds, 499.99, 500.01);
        }
    }

    /// <summary>The serial example at 115200 baud: 111111 really at 8 MHz (UBRR0 8), 117647 at 16 (UBRR0 16).</summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("atmega328p-bare", 111_111)]
    [InlineData("atmega328p-bare-16mhz", 117_647)]
    public async Task The_serial_example_counts_every_second_and_sends_back_what_is_typed(string board, int baud)
    {
        var run = await RunAsync(await BuildAsync("uno-serial", board), board, 2500, "--send", @"hi\r\n@1300ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("ChipSharp on an Arduino Uno: a count every second; type, and it comes back\r\n" +
            "count 0\r\ncount 1\r\nhi\r\ncount 2\r\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.InRange(run.Usart0BaudRates[^1], baud - 1, baud + 1);
    }

    /// <summary>
    /// At 8 MHz the servo's pulses on D9 are 50 Hz and 1 to 2 ms to the microsecond (Timer1's compare A, a count each
    /// microsecond). Timer0's PWM on D5 asked for 490 Hz is 488.3 Hz (8 MHz / 64 / 256, the nearest by ratio), and a pulse
    /// of 1000 us is 125 of its counts of 8 us; Timer2's on D3 asked for 490 Hz is 490.2 Hz (8 MHz / 32 / 510, phase
    /// correct), and 1000 us is OCR 125, twice 125 counts of 4 us.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_servo_on_D9_and_Timer0s_PWM_keep_their_times_at_8_MHz()
    {
        const string board = "atmega328p-bare";
        var servo = await RunAsync(await BuildAsync("uno-servo", board), board, 300, "--adc", "A0=2.5V", "--adc", "A0=5V@150ms");
        Assert.True(servo.ExitCode == 0, servo.ToString());
        var d9 = servo.Pwm.Where(p => p.Pin == "D9").ToList();
        Assert.All(d9, period => Assert.InRange(period.Hertz, 49.99, 50.01));
        Assert.InRange(d9.First().HighMicroseconds, 1499.5, 1500.5);
        Assert.InRange(d9.Last().HighMicroseconds, 1999.5, 2000.5);

        var pwm = await RunAsync(Build("Pwm", board, """
            using ChipSharp.Hardware;

            Pwm.Output(5, 490);
            Pwm.PulseMicroseconds(5, 1000);
            Pwm.Output(3, 490);
            Pwm.PulseMicroseconds(3, 1000);
            while (true)
            {
                Timing.DelayMilliseconds(100);
            }
            """), board, 100);
        Assert.True(pwm.ExitCode == 0, pwm.ToString());
        var d5 = pwm.Pwm.Last(p => p.Pin == "D5");
        Assert.InRange(d5.Hertz, 488.2, 488.4);
        // the simulator ends a fast PWM's pulse one count before the chip does (at OCR, not OCR + 1): 124 counts here
        Assert.InRange(d5.HighMicroseconds, 991.9, 1000.1);
        var d3 = pwm.Pwm.Last(p => p.Pin == "D3");
        Assert.InRange(d3.Hertz, 490.1, 490.3);
        Assert.InRange(d3.HighMicroseconds, 999.9, 1000.1);
    }

    /// <summary>
    /// At 8 MHz a pulse longer than the period (65280 us at 15 Hz) is the whole period too, the pin held high: past 80 ms
    /// as well, whose 640000 clocks an AVR's 16-bit unsigned int made 50176, a pulse of 6.4 ms.
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_pulse_longer_than_the_period_holds_the_pin_high_past_80_ms_too_at_8_MHz()
    {
        const string board = "atmega328p-bare";
        var run = await RunAsync(Build("PwmLong", board, """
            using ChipSharp.Hardware;

            Pwm.Output(5, 15);                  // Timer0: 8 MHz / 1024 / 510, 15.32 Hz, 65280 us a period
            Pwm.Output(3, 15);                  // Timer2: the same
            Pwm.PulseMicroseconds(5, 32_640);   // half the period: OCR 128, 2 * 128 counts of 128 us
            Pwm.PulseMicroseconds(3, 32_640);
            Timing.DelayMilliseconds(400);
            Pwm.PulseMicroseconds(5, 100_000);  // longer than the period, and than 80 ms
            Pwm.PulseMicroseconds(3, 2_000_000);
            Timing.DelayMilliseconds(400);
            """), board, 1500);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        foreach (var pin in new[] { "D5", "D3" })
        {
            var periods = run.Pwm.Where(p => p.Pin == pin).ToList();
            Assert.NotEmpty(periods);
            Assert.All(periods, period => Assert.InRange(period.HighMicroseconds, 32_767, 32_769));
            Assert.Contains(run.After(pin + " ")[^1], new[] { $"{pin} high", $"{pin} PWM steady high" });
        }
    }

    /// <summary>
    /// D9 at 8 MHz, where a count of Timer1 is a microsecond: a pulse and a gap of 40 us (MIN_EDGE, 40 counts) and of 45 us
    /// are made at their counts, to the simulator's resolution; a pulse of 30 us, under 40 counts, is not made (D9 low).
    /// </summary>
    [AvrSimulatorFact]
    public async Task D9_makes_pulses_and_gaps_of_40_microseconds_and_up_at_their_counts_at_8_MHz()
    {
        const string board = "atmega328p-bare";
        var run = await RunAsync(Build("PwmD9Short", board, """
            using ChipSharp.Hardware;

            Pwm.Output(9, 1000);
            foreach (var pulse in new[] { 40, 45, 960, 955, 30 })
            {
                Pwm.PulseMicroseconds(9, pulse);
                Timing.DelayMilliseconds(20);
            }
            """), board, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        UnoAnalogPwmSimulatorTests.D9AtTheirCounts(run, [40, 45, 960, 955], 2 * UnoAnalogPwmSimulatorTests.Resolution16MHz); // 4 cycles of 8 MHz
        Assert.Equal("D9 PWM steady low", run.After("D9 PWM steady")[^1]);
    }

    /// <summary>The clock example at 8 MHz: the DS1307's time on the LCD over I2C (100 kHz: TWBR 32), once a second.</summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_LCD_clock_reads_its_DS1307_and_writes_the_LCD_over_I2C_at_8_MHz()
    {
        const string board = "atmega328p-bare";
        var run = await RunAsync(await BuildAsync("uno-lcd-clock", board), board, 2500,
            "--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-12-19T18:00:00");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("The time from the DS1307: 2026-12-19 18:00:00", run.Usart0Lines);
        var rows = run.After("LCD 0x27: |18:00:");
        Assert.Equal(["LCD 0x27: |18:00:00        |", "LCD 0x27: |18:00:01        |", "LCD 0x27: |18:00:02        |"],
            rows.Take(3));
        var seconds = run.Times("LCD 0x27: |18:00:");
        Assert.InRange(seconds[2] - seconds[1], 999, 1001);
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build (once) and chipsharp build -t <paramref name="board"/>;
    /// returns the .hex.
    /// </summary>
    private async Task<string> BuildAsync(string example, string board)
    {
        if (!_dlls.TryGetValue(example, out var dll))
        {
            dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(_scratch, example));
            _dlls[example] = dll;
        }

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o",
            Path.Combine(_scratch, board), "--quiet-notes");
        Assert.True(exitCode == 0, error);
        return printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[0];
    }

    /// <summary>Runs <paramref name="hex"/> in the simulator at <paramref name="board"/>'s clock.</summary>
    private static Task<AvrSimulatorRun> RunAsync(string hex, string board, int milliseconds, params string[] options) =>
        AvrSimulator.RunAsync(hex, milliseconds, board == "atmega328p-bare" ? ["--clock", "8000000", .. options] : options);

    /// <summary>D13's changes in a run that went on for the whole time.</summary>
    private static List<AvrPinChange> Led(AvrSimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith(" ms of simulated time have passed", run.Stopped);
        return [.. run.Pins.Where(p => p.Pin == "D13")];
    }
}
