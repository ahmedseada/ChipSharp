using System.Text;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The nRF52840 SuperMini's examples (examples/nrf52840-*), built as their READMEs say (with chipsharp build's --keep,
/// which keeps the .elf beside the .uf2) and run in Renode's nRF52840 with what their circuit gives them (a button
/// pressed, commands typed): the board's LED and the other pins as the GPIO's registers drive them, what UARTE0 (the
/// console) sends. Renode has no PWM, so the servo's pulses are not there, only its console; the LCD clock runs with
/// nothing on its bus, whose address Renode's TWI answers with a NACK: it says so and ends. The boot count runs across
/// resets of the core, its count kept by the overlay's model of the NVMC; the knob and the 74HC595 are built only
/// (Renode's nRF52840 has no SAADC and no PWM, and the runtime's SPIM transfer never ends on its SPI model).
/// </summary>
public sealed class Nrf52840RenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 15, Button = 22;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>P0.15 made an output (low: dark), then the other way every 500 ms.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_blink_toggles_the_LED_every_half_second()
    {
        var run = await RunAsync("nrf52840-blink", 2600);

        var levels = Levels(run, Led);
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal("low", levels[0].State);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }
    }

    /// <summary>Each press (P0.22 to GND, its pull-up's high in between) toggles the LED through the pin event.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_button_toggles_the_LED_through_the_pin_event()
    {
        var run = await RunAsync("nrf52840-button", 100, inputs:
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
        var run = await RunAsync("nrf52840-timer-blink", 3100);

        var lines = Lines(run);
        Assert.Equal("ChipSharp on an nRF52840 SuperMini: the LED blinks from the timer event", lines[0]);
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
        var run = await RunAsync("nrf52840-serial", 1000, sends:
        [
            Typed("on\n", 100), Typed("blink 200\n", 200), Typed("status\n", 500), Typed("off\n", 590),
            Typed("hello world\n", 700), Typed("status\n", 800),
        ]);

        Assert.Equal(
            "ChipSharp on an nRF52840 SuperMini. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 6 commands\r\n" +
            "> ",
            run.Text());
        // the LED (P0.15) low (dark) from the start, high (lit) with "on"; "blink 200", whose bytes Renode's UARTE takes
        // at once at 200 ms (it gives them no baud rate's time), toggles it 200 ms later; "off", typed at 590 ms, stops
        // the timer before its next toggle and leaves it low
        var levels = Levels(run, Led);
        Assert.Equal(["low", "high", "low"], levels.Select(level => level.State));
        Assert.InRange(levels[1].Milliseconds, 100, 100.1);
        Assert.InRange(levels[2].Milliseconds, 399.9, 401);
    }

    /// <summary>The traffic light's first turn, the button cutting lane 1's green short at 2.5 s, and lane 2's turn.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_traffic_light_counts_down_each_lane_and_the_button_cuts_a_green_short()
    {
        var run = await RunAsync("nrf52840-traffic-light", 9500, inputs: [new(Button, false, 2500), new(Button, true, 2700)]);

        Assert.Equal(
        [
            "road : 1", "    green 4", "    green 3", "    green 2", "lane : 1 interrupted, move to lane 2", "    yellow 1",
            "    red 2", "    red 1", "road : 2", "    green 4", "    green 3",
        ], Lines(run).Take(11));
        // the lights: green (P0.11) low from Pin.Output, on with lane 1's turn, off when the button cut it, at 2.5 s
        var green = Levels(run, 11);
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
        var run = await RunAsync("nrf52840-classes", 9500, inputs: [new(Button, false, 2500), new(Button, true, 2700)]);

        Assert.Equal(
        [
            "turn 1   signal: green 4", "turn 1   signal: green 3", "turn 1   signal: green 2", "turn 1 : green cut short",
            "turn 1   signal: yellow 1", "turn 1   signal: red 2", "turn 1   signal: red 1", "turn 2   signal: green 4",
        ], Lines(run).Take(8));
    }

    /// <summary>
    /// The servo's sweep as its console says it: Renode has no PWM, so the pulses themselves are not there; the program
    /// runs, setting PWM0's registers, which Renode does not have.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_servo_says_its_sweep_on_the_console()
    {
        var run = await RunAsync("nrf52840-servo", 1000);

        Assert.StartsWith("servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\n", run.Text());
        Assert.Equal(RenodeStop.TimeUp, run.Stop);
    }

    /// <summary>The LCD clock with nothing on its bus: TWIM0's address 0x27 is not acknowledged, and it says so.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_LCD_clock_says_when_no_LCD_answers_on_its_bus()
    {
        var run = await RunAsync("nrf52840-lcd-clock", 200);

        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", run.Text());
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    /// <summary>
    /// The boot count, run from the .elf --keep writes, the core reset at 200 and 400 ms as the board's reset button does
    /// it: each start reads the count kept in the flash's storage area (the overlay's model of the NVMC erases its pages
    /// and writes its words), adds one, keeps it there again and says it, then ends: boot 1, boot 2, boot 3, each start
    /// setting the console up again.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_starts_in_the_flash_across_resets()
    {
        var run = await RunAsync("nrf52840-storage", 600, resets: [200, 400]);

        Assert.Equal("boot 1\r\nboot 2\r\nboot 3\r\n", run.Text());
        Assert.Equal([200.0, 400.0], run.Events.Where(e => e.Kind == "reset").Select(e => Math.Round(e.Milliseconds, 3)));
        Assert.Equal(3, run.Events.Count(e => e.Kind == "baud"));
        Assert.Equal(RenodeStop.Finished, run.Stop);
    }

    private async Task<RenodeResult> RunAsync(string example, double milliseconds, IReadOnlyList<RenodeInput>? inputs = null,
        IReadOnlyList<RenodeSend>? sends = null, IReadOnlyList<double>? resets = null)
    {
        var built = await Nrf52840ExampleTests.BuildAsync(example, _scratch, keepElf: true);
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.Nrf52840SuperMini, built.Elf!, milliseconds)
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
