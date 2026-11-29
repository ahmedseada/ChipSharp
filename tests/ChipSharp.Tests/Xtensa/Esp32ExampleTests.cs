using System.Globalization;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The example projects for the ESP32-DevKitC (examples/esp32-*), built the way their READMEs say (dotnet build of the
/// project, then <c>chipsharp build -t esp32-devkitc</c> of its .dll) and run in chipsim's esp32 with the README's own
/// chipsim command (a button pressed, commands typed on the console, UART0): each pin's timeline and what each prints,
/// and what each takes of IRAM and DRAM, in the test's output and its messages. They use the portable API alone (Pin,
/// Timing, [Interrupt], Console) on pins the board leaves a program and nothing else on it needs, and each README's
/// wiring table, circuit and program name the same pins (<see cref="XtensaExamples"/>).
/// </summary>
public sealed class Esp32ExampleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly XtensaExamples Board = XtensaExamples.Esp32;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The external LED on GPIO 23: Pin.Output, the first toggle at once, then a change every 500 ms.</summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_blink_toggles_GPIO23_every_half_second()
    {
        var example = await Board.BuildAsync("esp32-blink", _scratch, output);

        var run = Board.RunReadme(example);

        var led = XtensaExamples.Levels(run, 23);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.1);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }

        Assert.Empty(Board.Text(run));
    }

    /// <summary>
    /// The button to GND on GPIO 19, its pull-up on (a digital pad: the IO MUX's pull): each press (a fall) toggles GPIO
    /// 23, a release does not.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_button_on_GPIO19_toggles_GPIO23_on_each_press_with_the_pins_pull_up_on()
    {
        var example = await Board.BuildAsync("esp32-button", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Contains(run.Pins, p => p is { Pin: "GPIO19", State: "input pull-up" });
        var led = XtensaExamples.Levels(run, 23);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[0].Milliseconds, 0, 1);
        Assert.InRange(led[1].Milliseconds, 200, 200.1);
        Assert.InRange(led[2].Milliseconds, 600, 600.1);
    }

    /// <summary>
    /// The prompt on UART0: on, a blink from the timer event, status, off, a command it does not know and status again:
    /// each line is answered, GPIO 23 follows, and the run ends when the prompt waits for a line no one will send.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_serial_prompt_switches_and_blinks_the_LED_and_answers_each_command()
    {
        var example = await Board.BuildAsync("esp32-serial", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "ChipSharp on an ESP32. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 6 commands\r\n" +
            "> ",
            Board.Text(run));
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);

        // low at start, on once "on\n" has come in at 115200 baud (3 bytes, 0.26 ms), toggled 200 ms after "blink 200\n"
        // (10 bytes) to low; off, at 600 ms, stops the timer before its next toggle
        var led = XtensaExamples.Levels(run, 23);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds, 100.2, 100.5);
        Assert.InRange(led[2].Milliseconds, 400.8, 401.5);
    }

    /// <summary>The LED toggles every half second from the timer event and Main prints the uptime each second.</summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_from_the_timer_event_while_Main_prints_the_uptime()
    {
        var example = await Board.BuildAsync("esp32-timer-blink", _scratch, output);

        var run = Board.RunReadme(example);

        var led = XtensaExamples.Levels(run, 23);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low", "high", "low"]),
            $"{example}\n{run}");
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500.0 * i - 1, 500.0 * i + 1);
        }

        Assert.Equal(
            "ChipSharp on an ESP32: the LED blinks from the timer event\r\n" +
            "uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles\r\n" +
            "uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles\r\n" +
            "uptime 3 s (Stopwatch), 3 s (DateTime), 6 toggles\r\n",
            Board.Text(run));
    }

    /// <summary>
    /// The traffic light with classes, a record struct, an iterator and a list, its button pressed at 2.5 s during lane
    /// 1's green, for 16 s: the status lines, a second apart, the green the press cuts, which light is on at some times.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_classes_traffic_light_prints_its_turns_and_its_button_cuts_a_green()
    {
        var example = await Board.BuildAsync("esp32-classes", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "turn 1   signal: green 4\r\nturn 1   signal: green 3\r\nturn 1   signal: green 2\r\n" +
            "turn 1 : green cut short\r\n" +
            "turn 1   signal: yellow 1\r\nturn 1   signal: red 2\r\nturn 1   signal: red 1\r\n" +
            "turn 2   signal: green 4\r\nturn 2   signal: green 3\r\nturn 2   signal: green 2\r\nturn 2   signal: green 1\r\n" +
            "turn 2   signal: yellow 1\r\nturn 2   signal: red 2\r\nturn 2   signal: red 1\r\n" +
            "turn 3   signal: green 4\r\nturn 3   signal: green 3\r\nturn 3   signal: green 2\r\nturn 3   signal: green 1\r\n",
            Board.Text(run));

        // the lines are a second apart (10 ms delays, a few microseconds each more, and the line's 2 ms at 115200 baud), the
        // cut one at the press
        var times = run.Times("UART0: turn");
        Assert.InRange(times[1] - times[0], 999, 1003);
        Assert.InRange(times[3], 2500, 2510);      // the press at 2.5 s ends lane 1's green at once

        // which lights are on: a lane keeps red while the other has its turn (lane 1: red 25, yellow 26, green 27; lane 2:
        // red 21, yellow 22, green 23)
        (double At, string Lights)[] expected =
        [
            (500, "27 21"), (2400, "27 21"), (3000, "26 21"), (5000, "25 21"), (7000, "25 23"), (10000, "25 22"),
            (11000, "25 21"), (13000, "27 21"), (15000, "27 21"),
        ];
        foreach (var (at, lights) in expected)
        {
            var on = string.Join(' ', new[] { 25, 26, 27, 21, 22, 23 }.Where(pin => XtensaExamples.IsHigh(run, pin, at))
                .Select(pin => pin.ToString(CultureInfo.InvariantCulture)));
            Assert.Equal((at, lights), (at, on));
        }
    }

    /// <summary>
    /// What the Pico's PicoTrafficLightLcd prints in its simulator (rp2040js, the owner's simulate.ps1: the button pressed
    /// at 2.5 s, 15.5 s run), and so the Uno's, the STM8's, the CH32V003's and the ESP32-C5's traffic lights (the ESP32-S3's
    /// test takes them too).
    /// </summary>
    internal static readonly string[] PicoConsole =
    [
        "road : 1",
        "    green 4",
        "    green 3",
        "    green 2",
        "lane : 1 interrupted, move to lane 2",
        "    yellow 1",
        "    red 2",
        "    red 1",
        "road : 2",
        "    green 4",
        "    green 3",
        "    green 2",
        "    green 1",
        "    yellow 1",
        "    red 2",
        "    red 1",
        "road : 1",
        "    green 4",
    ];

    /// <summary>
    /// The heap-free traffic light, LEDs only, runs 15.5 s with the button on GPIO 19 pressed at 2.5 s, during lane 1's
    /// green: its console lines are the Pico version's; the lights and the heartbeat are on the pins the README says.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_traffic_light_prints_what_the_Pico_version_does_and_its_button_cuts_a_green()
    {
        var example = await Board.BuildAsync("esp32-traffic-light", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(PicoConsole, Board.Text(run).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO19", State: "input pull-up" });

        // the press at 2.5 s cuts the green: yellow within 10 ms
        var times = run.Times("UART0: lane : 1 interrupted");
        Assert.Single(times);
        Assert.InRange(times[0], 2500, 2515);
        Assert.InRange(XtensaExamples.Levels(run, 26)[1].Milliseconds, 2500, 2510);

        // the signal: lane 1 green on GPIO 27, then yellow (26), red (25), then lane 2's green; the heartbeat (23) toggles
        // every 500 ms
        Assert.True(XtensaExamples.IsHigh(run, 27, 1000) && !XtensaExamples.IsHigh(run, 25, 1000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 26, 3000) && !XtensaExamples.IsHigh(run, 27, 3000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 25, 5000) && !XtensaExamples.IsHigh(run, 26, 5000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 27, 8000) && !XtensaExamples.IsHigh(run, 25, 8000), $"{example}\n{run}");
        var heartbeat = XtensaExamples.Levels(run, 23);
        Assert.InRange(heartbeat.Count, 30, 32);
        Assert.InRange(heartbeat[2].Milliseconds - heartbeat[1].Milliseconds, 499.9, 500.2);
    }

    /// <summary>
    /// Each example has a README with the build, flash and chipsim commands (the program's header has the same chipsim
    /// command), a Wokwi circuit on the DevKitC's part that wires only safe pins, directly, the same pins as the README's
    /// wiring table, and a program of the portable API alone.
    /// </summary>
    [Fact]
    public void Each_example_has_a_README_a_circuit_and_a_program_of_the_portable_API_on_safe_pins()
    {
        Assert.Equal(["esp32-blink", "esp32-button", "esp32-classes", "esp32-serial", "esp32-timer-blink", "esp32-traffic-light"],
            Board.Examples());
        foreach (var example in Board.Examples())
        {
            Board.CheckFolder(example);
            Assert.Equal(XtensaExamples.ReadmePins(example).Order(), XtensaExamples.DiagramPins(example).Order());
        }
    }
}
