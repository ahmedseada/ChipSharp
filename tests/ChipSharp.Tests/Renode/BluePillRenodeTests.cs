using System.Text;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Blue Pill's examples (examples/bluepill-*), built as their READMEs say and run in Renode's STM32F103 with what their
/// circuit gives them (a button pressed, commands typed): the board's LED and the other pins as the GPIO's registers drive
/// them, what USART1 (the console) sends, the PWM pulses TIM1 makes. The LCD clock runs with nothing on its bus, which
/// Renode's I2C controller answers with a NACK: it says so and ends. The boot count runs across resets of the core, its
/// count kept by the overlay's model of the flash interface; the knob and the 74HC595 are built only (Renode's STM32F103
/// has no ADC and no SPI).
/// </summary>
public sealed class BluePillRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 45, Button = 28;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>PC13 made an output (low: lit), then the other way every 500 ms.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_blink_toggles_the_LED_every_half_second()
    {
        var run = await RunAsync("bluepill-blink", 2600);

        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal("low", levels[0].State);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }
    }

    /// <summary>Each press (PB12 to GND, its pull-up's high in between) toggles the LED through the pin event.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_button_toggles_the_LED_through_the_pin_event()
    {
        var run = await RunAsync("bluepill-button", 100, inputs:
        [
            new(Button, false, 20), new(Button, true, 30), new(Button, false, 50), new(Button, true, 60),
        ]);

        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 20, 20.05);
        Assert.InRange(levels[2].Milliseconds, 50, 50.05);
    }

    /// <summary>The timer event toggles the LED every 500 ms; Main prints the uptime once a second.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_from_the_timer_event_while_Main_prints_the_uptime()
    {
        var run = await RunAsync("bluepill-timer-blink", 3100);

        var lines = Lines(run);
        Assert.Equal("ChipSharp on a Blue Pill: the LED blinks from the timer event", lines[0]);
        Assert.Equal("uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles", lines[1]);
        Assert.Equal("uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles", lines[2]);
        Assert.Equal("uptime 3 s (Stopwatch), 3 s (DateTime), 6 toggles", lines[3]);
        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.InRange(levels[2].Milliseconds - levels[1].Milliseconds, 499.98, 500.02);
    }

    /// <summary>The prompt runs each command typed, and the timer blinks the LED meanwhile.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_serial_prompt_runs_the_commands_typed()
    {
        static RenodeSend Typed(string text, double at) => new(0, Encoding.ASCII.GetBytes(text), at);
        var run = await RunAsync("bluepill-serial", 1000, sends:
        [
            Typed("on\n", 100), Typed("blink 200\n", 200), Typed("status\n", 500), Typed("off\n", 600),
            Typed("hello world\n", 700), Typed("status\n", 800),
        ]);

        Assert.Equal(
            "ChipSharp on a Blue Pill. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 6 commands\r\n" +
            "> ",
            run.Text());
        // the LED (PC13) low (lit) from the start; "blink 200", whose last byte comes 0.87 ms after 200 ms at 115200 baud,
        // toggles it 200 ms later; "off" stops the timer before its next toggle and leaves it high (dark)
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 400.8, 401);
    }

    /// <summary>The traffic light's first turn, the button cutting lane 1's green short at 2.5 s, and lane 2's turn.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_traffic_light_counts_down_each_lane_and_the_button_cuts_a_green_short()
    {
        var run = await RunAsync("bluepill-traffic-light", 9500, inputs: [new(Button, false, 2500), new(Button, true, 2700)]);

        Assert.Equal(
        [
            "road : 1", "    green 4", "    green 3", "    green 2", "lane : 1 interrupted, move to lane 2", "    yellow 1",
            "    red 2", "    red 1", "road : 2", "    green 4", "    green 3",
        ], Lines(run).Take(11));
        // the lights: green (PB15) low from Pin.Output, on with lane 1's turn, off when the button cut it, at 2.5 s
        var green = Levels(run, 31);
        Assert.Equal(["low", "high", "low"], green.Take(3).Select(level => level.State));
        Assert.InRange(green[2].Milliseconds, 2500, 2511);
        // the heartbeat: the board's LED toggled every 500 ms by the timer event
        var heartbeat = Levels(run, Led);
        Assert.True(heartbeat.Count >= 18, run.ToString());
    }

    /// <summary>The classes' traffic light: the same turns, from records, classes, an iterator and a List on the heap.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_classes_traffic_light_runs_its_turns_from_the_heap()
    {
        var run = await RunAsync("bluepill-classes", 9500, inputs: [new(Button, false, 2500), new(Button, true, 2700)]);

        Assert.Equal(
        [
            "turn 1   signal: green 4", "turn 1   signal: green 3", "turn 1   signal: green 2", "turn 1 : green cut short",
            "turn 1   signal: yellow 1", "turn 1   signal: red 2", "turn 1   signal: red 1", "turn 2   signal: green 4",
        ], Lines(run).Take(8));
    }

    /// <summary>The servo's pulses on PA8: 50 a second (TIM1's PWM), from 1000 us at 0 degrees up.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_servo_sweeps_with_pulses_of_1_to_2_ms_fifty_times_a_second()
    {
        var run = await RunAsync("bluepill-servo", 1000);

        var periods = Conformance.RenodeChipSimulator.Periods(run).Where(period => period.Pin == 8).ToList();
        Assert.True(periods.Count > 10, run.ToString());
        Assert.All(periods, period => Assert.InRange(period.Hertz, 49.9, 50.1));
        // a step of 2 degrees (11.1 us) a period: the first pulse whose period is measured, the next's
        Assert.InRange(periods[0].HighMicroseconds, 999, 1013);
        Assert.All(periods, period => Assert.InRange(period.HighMicroseconds, 999, 2001));
        Assert.Contains(periods, period => period.HighMicroseconds > 1300);
        Assert.StartsWith("servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\n", run.Text());
    }

    /// <summary>The LCD clock with nothing on its bus: I2C1's address byte to 0x27 is not acknowledged, and it says so.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_LCD_clock_says_when_no_LCD_answers_on_its_bus()
    {
        var run = await RunAsync("bluepill-lcd-clock", 200);

        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    /// <summary>
    /// The boot count, the core reset at 200 and 400 ms as the board's reset button does it: each start reads the count
    /// kept in the flash's storage area (the overlay's model of the flash interface erases and writes the flash's memory), adds one, keeps it there again and says it, then ends: boot 1,
    /// boot 2, boot 3, each start setting the console up again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_starts_in_the_flash_across_resets()
    {
        var run = await RunAsync("bluepill-storage", 600, resets: [200, 400]);

        Assert.Equal("boot 1\r\nboot 2\r\nboot 3\r\n", run.Text());
        Assert.Equal([200.0, 400.0], run.Events.Where(e => e.Kind == "reset").Select(e => Math.Round(e.Milliseconds, 3)));
        Assert.Equal(3, run.Events.Count(e => e.Kind == "baud"));
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    private async Task<RenodeResult> RunAsync(string example, double milliseconds, IReadOnlyList<RenodeInput>? inputs = null,
        IReadOnlyList<RenodeSend>? sends = null, IReadOnlyList<double>? resets = null)
    {
        var built = await BluePillExampleTests.BuildAsync(example, _scratch);
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.BluePill, built.Elf, milliseconds)
        {
            Inputs = inputs ?? [],
            Sends = sends ?? [],
            Resets = resets ?? [],
        }, Path.Combine(_scratch, example, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>The levels <paramref name="pin"/> was driven to, each change once.</summary>
    private static List<(double Milliseconds, string State)> Levels(RenodeResult run, int pin)
    {
        var levels = new List<(double Milliseconds, string State)>();
        foreach (var (ms, _, state) in run.Pins.Where(p => p.Pin == pin && p.State is "low" or "high"))
        {
            if (levels.Count == 0 || levels[^1].State != state)
            {
                levels.Add((ms, state));
            }
        }

        return levels;
    }

    private static List<string> Lines(RenodeResult run) =>
        [.. run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries)];
}
