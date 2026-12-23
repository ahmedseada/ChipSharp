using System.Text;
using ChipSharp.Tests.Stm32f411;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Black Pill's examples (examples/blackpill-*), built as their READMEs say and run in Renode's STM32F412 with the
/// STM32F411CE's memory (<see cref="RenodeMachine.BlackPill"/>) and what their circuit gives them (the KEY button
/// pressed, commands typed): the board's LED and the other pins as the F4 GPIO's registers drive them (the Stm32Gpio
/// model), what USART1 (the console) sends, the PWM pulses TIM1 makes, the bytes SPI1 sends. The LCD clock runs with
/// nothing on its bus, which Renode's I2C controller answers with a NACK: it says so and ends. The boot count runs across
/// resets of the core, its count kept by the STM32F4's flash interface; the knob is built only (Renode's STM32F412 has no
/// ADC).
/// </summary>
public sealed class BlackPillRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 45, Key = 0;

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
        var run = await RunAsync("blackpill-blink", 2600);

        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal("low", levels[0].State);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }
    }

    /// <summary>Each press of the KEY (PA0 to GND, its pull-up's high in between) toggles the LED through the pin event.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_KEY_toggles_the_LED_through_the_pin_event()
    {
        var run = await RunAsync("blackpill-button", 100, inputs:
        [
            new(Key, false, 20), new(Key, true, 30), new(Key, false, 50), new(Key, true, 60),
        ]);

        // PA0 an input with its pull-up, high, before the first press
        Assert.Contains(run.Pins, change => change.Pin == Key && change.State == "input pull-up" && change.Milliseconds < 20);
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
        var run = await RunAsync("blackpill-timer-blink", 3100);

        var lines = Lines(run);
        Assert.Equal("ChipSharp on a Black Pill: the LED blinks from the timer event", lines[0]);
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
        var run = await RunAsync("blackpill-serial", 1000, sends:
        [
            Typed("on\n", 100), Typed("blink 200\n", 200), Typed("status\n", 500), Typed("off\n", 600),
            Typed("hello world\n", 700), Typed("status\n", 800),
        ]);

        Assert.Equal(
            "ChipSharp on a Black Pill. Commands: on, off, blink <ms>, status\r\n" +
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

    /// <summary>The traffic light's first turn, the KEY cutting lane 1's green short at 2.5 s, and lane 2's turn.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_traffic_light_counts_down_each_lane_and_the_KEY_cuts_a_green_short()
    {
        var run = await RunAsync("blackpill-traffic-light", 9500, inputs: [new(Key, false, 2500), new(Key, true, 2700)]);

        Assert.Equal(
        [
            "road : 1", "    green 4", "    green 3", "    green 2", "lane : 1 interrupted, move to lane 2", "    yellow 1",
            "    red 2", "    red 1", "road : 2", "    green 4", "    green 3",
        ], Lines(run).Take(11));
        // the lights: green (PB15) low from Pin.Output, on with lane 1's turn, off when the KEY cut it, at 2.5 s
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
        var run = await RunAsync("blackpill-classes", 9500, inputs: [new(Key, false, 2500), new(Key, true, 2700)]);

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
        var run = await RunAsync("blackpill-servo", 1000);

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
        var run = await RunAsync("blackpill-lcd-clock", 200);

        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
        // I2c.Open's bus recovery, as the GPIO model sees OTYPER: PB7 (SDA) an open-drain output let go (an input's
        // level), driven low and let go again (a stop on the wire), then the controller's (AF4). (Not PB6: Renode's GPIO
        // keeps no OTYPER, which reads 0, so the runtime's read-modify-write of it for PB7's AF4 takes PB6's open-drain bit
        // off, and PB6 drives high a moment in Renode, which the chip, whose OTYPER reads back, does not.)
        Assert.Equal(["input", "low", "input", "alternate"], run.Pins.Where(p => p.Pin == 23).Select(p => p.State));
    }

    /// <summary>
    /// The 74HC595's digits with nothing on SPI1's bus (Renode has no 74HC595), for 1.2 s: the console says digit 0, 1
    /// and 2; SPI1 (SCK PA5, MOSI PA7) sends each digit's segments, 63, 6 and 91, a byte each half second, and after each
    /// PB0, the latch, goes high, then low again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_shift_register_example_sends_each_digits_segments_on_SPI1_and_latches_them()
    {
        const int Latch = 16;
        var run = await RunAsync("blackpill-spi-shift-register", 1200);

        Assert.Equal("digit 0\r\ndigit 1\r\ndigit 2\r\n", run.Text());
        Assert.All(new[] { 5, 7 }, pin => Assert.Equal("alternate", run.Pins.Last(p => p.Pin == pin).State));
        var sent = run.Events.Where(e => e.Kind == "spi").ToList();
        Assert.Equal(["3f", "06", "5b"], sent.Select(e => e.Value));
        Assert.All(sent, e => Assert.Equal(0, e.Number));
        for (var i = 0; i < sent.Count; i++)
        {
            if (i > 0)
            {
                Assert.InRange(sent[i].Milliseconds - sent[i - 1].Milliseconds, 500, 500.1);
            }

            var until = i + 1 < sent.Count ? sent[i + 1].Milliseconds : double.MaxValue;
            Assert.Equal(["high", "low"], run.Pins.Where(p => p.Pin == Latch && p.Milliseconds > sent[i].Milliseconds
                && p.Milliseconds < until).Select(p => p.State));
        }
    }

    /// <summary>
    /// The boot count, the core reset at 200 and 400 ms as the board's reset button does it: each start reads the count
    /// kept in the flash's storage area (Renode's STM32F4 flash interface erases its sectors and writes its bytes), adds
    /// one, keeps it there again and says it, then ends: boot 1, boot 2, boot 3, each start setting the console up again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_starts_in_the_flash_across_resets()
    {
        var run = await RunAsync("blackpill-storage", 600, resets: [200, 400]);

        Assert.Equal("boot 1\r\nboot 2\r\nboot 3\r\n", run.Text());
        Assert.Equal([200.0, 400.0], run.Events.Where(e => e.Kind == "reset").Select(e => Math.Round(e.Milliseconds, 3)));
        Assert.Equal(3, run.Events.Count(e => e.Kind == "baud"));
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    private async Task<RenodeResult> RunAsync(string example, double milliseconds, IReadOnlyList<RenodeInput>? inputs = null,
        IReadOnlyList<RenodeSend>? sends = null, IReadOnlyList<double>? resets = null)
    {
        var built = await BlackPillExampleTests.BuildAsync(example, _scratch);
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.BlackPill, built.Elf, milliseconds)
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
