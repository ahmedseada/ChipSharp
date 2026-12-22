using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The example projects for the ESP32-S3-DevKitC-1 (examples/esp32s3-*), built the way their READMEs say (dotnet build of
/// the project, then <c>chipsharp build -t esp32s3-devkitc</c> of its .dll) and run in chipsim's esp32s3 with the
/// README's own chipsim command (a button pressed, commands typed on either console port): each pin's timeline and what
/// each prints on the USB Serial/JTAG port and, the same, on UART0, and what each takes of SRAM1, in the test's output
/// and its messages. They use the portable API alone (Pin, Timing, [Interrupt], Console) on pins the board leaves a
/// program and nothing else on it needs, and each README's wiring table, circuit and program name the same pins
/// (<see cref="XtensaExamples"/>).
/// </summary>
public sealed partial class Esp32s3ExampleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly XtensaExamples Board = XtensaExamples.Esp32s3;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The external LED on GPIO 4: Pin.Output, the first toggle at once, then a change every 500 ms.</summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_blink_toggles_GPIO4_every_half_second()
    {
        var example = await Board.BuildAsync("esp32s3-blink", _scratch, output);

        var run = Board.RunReadme(example);

        var led = XtensaExamples.Levels(run, 4);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.1);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }

        Assert.Empty(Board.Text(run));
    }

    /// <summary>The button to GND on GPIO 5, its pull-up on: each press (a fall) toggles GPIO 4, a release does not.</summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_button_on_GPIO5_toggles_GPIO4_on_each_press_with_the_pins_pull_up_on()
    {
        var example = await Board.BuildAsync("esp32s3-button", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Contains(run.Pins, p => p is { Pin: "GPIO5", State: "input pull-up" });
        var led = XtensaExamples.Levels(run, 4);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[0].Milliseconds, 0, 1);
        Assert.InRange(led[1].Milliseconds, 200, 200.1);
        Assert.InRange(led[2].Milliseconds, 600, 600.1);
    }

    /// <summary>
    /// The prompt on both ports: on, a blink from the timer event and status typed on USB, off and a command it does not
    /// know on UART0, status on USB again: each line is answered on both ports, GPIO 4 follows, and the run ends when the
    /// prompt waits for a line no one will send.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_serial_prompt_answers_each_command_from_either_port_on_both()
    {
        var example = await Board.BuildAsync("esp32s3-serial", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "ChipSharp on an ESP32-S3. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 6 commands\r\n" +
            "> ",
            Board.Text(run));
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.Single(run.Times("input: UART0 \"off"));

        // low at start, on at once with "on\n" on USB, toggled 200 ms after "blink 200\n" to low; off, at 550 ms on
        // UART0, stops the timer before its next toggle
        var led = XtensaExamples.Levels(run, 4);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds, 100, 100.1);
        Assert.InRange(led[2].Milliseconds, 400, 400.2);
    }

    /// <summary>The LED toggles every half second from the timer event and Main prints the uptime each second.</summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_from_the_timer_event_while_Main_prints_the_uptime()
    {
        var example = await Board.BuildAsync("esp32s3-timer-blink", _scratch, output);

        var run = Board.RunReadme(example);

        var led = XtensaExamples.Levels(run, 4);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low", "high", "low"]),
            $"{example}\n{run}");
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500.0 * i - 1, 500.0 * i + 1);
        }

        Assert.Equal(
            "ChipSharp on an ESP32-S3: the LED blinks from the timer event\r\n" +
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
        var example = await Board.BuildAsync("esp32s3-classes", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "turn 1   signal: green 4\r\nturn 1   signal: green 3\r\nturn 1   signal: green 2\r\n" +
            "turn 1 : green cut short\r\n" +
            "turn 1   signal: yellow 1\r\nturn 1   signal: red 2\r\nturn 1   signal: red 1\r\n" +
            "turn 2   signal: green 4\r\nturn 2   signal: green 3\r\nturn 2   signal: green 2\r\nturn 2   signal: green 1\r\n" +
            "turn 2   signal: yellow 1\r\nturn 2   signal: red 2\r\nturn 2   signal: red 1\r\n" +
            "turn 3   signal: green 4\r\nturn 3   signal: green 3\r\nturn 3   signal: green 2\r\nturn 3   signal: green 1\r\n",
            Board.Text(run));

        // the lines are a second apart (10 ms delays, a few microseconds each more, and UART0's 2 ms a line), the cut
        // one at the press
        var times = run.Times("USB: turn");
        Assert.InRange(times[1] - times[0], 999, 1003);
        Assert.InRange(times[3], 2500, 2510);      // the press at 2.5 s ends lane 1's green at once

        // which lights are on: a lane keeps red while the other has its turn (lane 1: red 4, yellow 5, green 6; lane 2:
        // red 10, yellow 11, green 12)
        (double At, string Lights)[] expected =
        [
            (500, "6 10"), (2400, "6 10"), (3000, "5 10"), (5000, "4 10"), (7000, "4 12"), (10000, "4 11"),
            (11000, "4 10"), (13000, "6 10"), (15000, "6 10"),
        ];
        foreach (var (at, lights) in expected)
        {
            var on = string.Join(' ', new[] { 4, 5, 6, 10, 11, 12 }.Where(pin => XtensaExamples.IsHigh(run, pin, at))
                .Select(pin => pin.ToString(CultureInfo.InvariantCulture)));
            Assert.Equal((at, lights), (at, on));
        }
    }

    /// <summary>
    /// The heap-free traffic light, LEDs only, runs 15.5 s with the button on GPIO 9 pressed at 2.5 s, during lane 1's
    /// green: its console lines are the Pico version's; the lights and the heartbeat are on the pins the README says.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_traffic_light_prints_what_the_Pico_version_does_and_its_button_cuts_a_green()
    {
        var example = await Board.BuildAsync("esp32s3-traffic-light", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(Esp32ExampleTests.PicoConsole, Board.Text(run).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO9", State: "input pull-up" });

        // the press at 2.5 s cuts the green: yellow within 10 ms
        var times = run.Times("USB: lane : 1 interrupted");
        Assert.Single(times);
        Assert.InRange(times[0], 2500, 2515);
        Assert.InRange(XtensaExamples.Levels(run, 5)[1].Milliseconds, 2500, 2510);

        // the signal: lane 1 green on GPIO 6, then yellow (5), red (4), then lane 2's green; the heartbeat (7) toggles
        // every 500 ms
        Assert.True(XtensaExamples.IsHigh(run, 6, 1000) && !XtensaExamples.IsHigh(run, 4, 1000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 5, 3000) && !XtensaExamples.IsHigh(run, 6, 3000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 4, 5000) && !XtensaExamples.IsHigh(run, 5, 5000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 6, 8000) && !XtensaExamples.IsHigh(run, 4, 8000), $"{example}\n{run}");
        var heartbeat = XtensaExamples.Levels(run, 7);
        Assert.InRange(heartbeat.Count, 30, 32);
        Assert.InRange(heartbeat[2].Milliseconds - heartbeat[1].Milliseconds, 499.9, 500.2);
    }

    /// <summary>
    /// The servo on GPIO 6 sweeps 0 to 180 degrees and back: pulses of 1 to 2 ms, 50 times a second, from the LEDC (14
    /// bits from the crystal), a step every 20 ms as on the C5.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_servo_sweeps_with_pulses_of_1_to_2_ms_at_50_Hz_on_GPIO6()
    {
        var example = await Board.BuildAsync("esp32s3-servo", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\nservo at 60 degrees: pulse 1333 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 120 degrees: pulse 1666 us\r\nservo at 150 degrees: pulse 1833 us\r\n" +
            "servo at 180 degrees: pulse 2000 us\r\nservo at 150 degrees: pulse 1833 us\r\nservo at 120 degrees: pulse 1666 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 60 degrees: pulse 1333 us\r\nservo at 30 degrees: pulse 1166 us\r\n" +
            "servo at 0 degrees: pulse 1000 us\r\n",
            Board.Text(run));

        // 30 degrees, 15 steps of 20 ms, between the lines
        var times = run.Times("USB: servo");
        Assert.InRange(times[2] - times[1], 299, 302);

        // the pin's measured pulses: 50 Hz, from 1 ms up to 2 ms (13 bits: a count is 2.44 us)
        var pulses = run.After("GPIO6 PWM").Select(line => PulseLine().Match(line)).Where(m => m.Success).ToList();
        Assert.NotEmpty(pulses);
        Assert.All(pulses, m => Assert.InRange(double.Parse(m.Groups["hz"].Value, CultureInfo.InvariantCulture), 49.9, 50.2));
        var lengths = pulses.Select(m => double.Parse(m.Groups["us"].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(lengths.Min(), 998, 1002);
        Assert.InRange(lengths.Max(), 1998, 2002);
    }

    /// <summary>
    /// The clock reads the DS1307's date (halted: the program sets one), shows the date and the time on the LCD and counts
    /// the seconds from its own clock; without an LCD it says so.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_LCD_clock_shows_the_DS1307s_date_and_time_each_second()
    {
        var example = await Board.BuildAsync("esp32s3-lcd-clock", _scratch, output);

        var running = Board.RunReadme(example);
        var halted = Board.Run(example, ["--ms", "2500", "--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@halted"]);
        var noLcd = Board.Run(example, ["--ms", "500"]);

        Assert.Equal("The time from the DS1307: 2026-11-27 18:00:00\r\n", Board.Text(running));
        Assert.Equal(
            [
                "|Fri 27 Nov 2026 |", "|18:00:00        |", "|Fri 27 Nov 2026 |", "|18:00:01        |",
                "|Fri 27 Nov 2026 |", "|18:00:02        |", "|Fri 27 Nov 2026 |", "|18:00:03        |",
            ],
            running.After("LCD 0x27: ").Select(line => line[10..]));
        var seconds = running.Times("LCD 0x27: |18:00");
        Assert.InRange(seconds[1] - seconds[0], 999, 1002);

        Assert.Equal("No DS1307 running: the clock starts at 2026-11-27 18:00:00\r\n", Board.Text(halted));
        Assert.Equal("|18:00:02        |", halted.After("LCD 0x27: ")[^1][10..]);
        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", Board.Text(noLcd));
    }

    /// <summary>
    /// The owner's LCD traffic light, its Pico program with only the pins and the I2C bus changed, runs 15.5 s with the
    /// button on GPIO 10 pressed at 2.5 s, during lane 1's green: its console lines (on USB and UART0) and each text its
    /// LCD shows are those the Pico version prints; the lights, the heartbeat and the turn display are on the pins the
    /// README says.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_LCD_traffic_light_prints_and_shows_what_the_Pico_version_does()
    {
        var example = await Board.BuildAsync("esp32s3-lcd-traffic-light", _scratch, output);

        var run = Board.RunReadme(example);

        // the same lines and the same screens, in the same order, as the Pico's
        Assert.Equal(Esp32ExampleTests.PicoConsole, Board.Text(run).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(Esp32ExampleTests.PicoLcd, run.After("LCD 0x27: "));
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO10", State: "input pull-down" });

        // the press at 2.5 s cuts the green, as on the Pico
        var times = run.Times("USB: lane : 1 interrupted");
        Assert.Single(times);
        Assert.InRange(times[0], 2500, 2515);

        // the signal: lane 1 green on GPIO 9, then yellow (8), red (6); the heartbeat (7) toggles every 500 ms
        Assert.True(XtensaExamples.IsHigh(run, 9, 1000) && !XtensaExamples.IsHigh(run, 6, 1000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 8, 3000) && !XtensaExamples.IsHigh(run, 9, 3000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 6, 5000) && !XtensaExamples.IsHigh(run, 8, 5000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 9, 8000), $"{example}\n{run}");
        var heartbeat = XtensaExamples.Levels(run, 7);
        Assert.InRange(heartbeat.Count, 30, 32);
        Assert.InRange(heartbeat[2].Milliseconds - heartbeat[1].Milliseconds, 499.9, 500.2);

        // the turn display (A to G on GPIO 15, 16, 17, 18, 11, 12, 13) at 1 s into lane 1's turn shows 7: A, B and C
        int[] segments = [15, 16, 17, 18, 11, 12, 13];
        Assert.Equal([true, true, true, false, false, false, false], segments.Select(pin => XtensaExamples.IsHigh(run, pin, 1500)).ToArray());
    }

    /// <summary>
    /// The S3's servo and LCD clock are the ESP32-C5's C# as it is (their code the same, only the comments the S3's), and
    /// its LCD traffic light the C5's, and so the Pico's, line for line but for numbers (the pins) after the header comment.
    /// </summary>
    [Fact]
    public void The_servo_and_the_clock_are_the_C5s_code_and_the_LCD_traffic_light_the_C5s_but_for_the_pin_numbers()
    {
        static string[] Body(string example)
        {
            var program = XtensaExamples.Program(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            return program[program.IndexOf("using System;", StringComparison.Ordinal)..].Split('\n');
        }

        static string[] Code(string example) =>
            [.. Body(example).Select(line => Comment().Replace(line, "")).Where(line => line.Length > 0)];

        Assert.Equal(Code("esp32c5-servo"), Code("esp32s3-servo"));
        Assert.Equal(Code("esp32c5-lcd-clock"), Code("esp32s3-lcd-clock"));

        var s3 = Body("esp32s3-lcd-traffic-light");
        var c5 = Body("esp32c5-lcd-traffic-light");
        Assert.Equal(c5.Select(line => Digits().Replace(line, "#")), s3.Select(line => Digits().Replace(line, "#")));
        Assert.Equal(3, s3.Zip(c5).Count(pair => pair.First != pair.Second));   // the display, the heartbeat (2)
    }

    /// <summary>
    /// Each example has a README with the build, flash and chipsim commands (the program's header has the same chipsim
    /// command), a Wokwi circuit on the DevKitC-1's part that wires only safe pins, directly, the same pins as the README's
    /// wiring table, and a program of the portable API alone; but the Wi-Fi example, an ESP-IDF app chipsim cannot run,
    /// whose README is the owner's checklist (Esp32s3ExampleTests.Wifi.cs).
    /// </summary>
    [Fact]
    public void Each_example_has_a_README_a_circuit_and_a_program_of_the_portable_API_on_safe_pins()
    {
        // and the ESP-IDF apps since (Bluetooth LE step 7's esp32s3-ble-serial, the networking's esp32s3-web-get), which
        // chipsim cannot run either and which have no Wokwi circuit
        string[] apps = [WifiExample, "esp32s3-ble-serial", "esp32s3-web-get"];
        Assert.Equal(
            [
                "esp32s3-ble-serial", "esp32s3-blink", "esp32s3-button", "esp32s3-classes", "esp32s3-lcd-clock",
                "esp32s3-lcd-traffic-light", "esp32s3-serial", "esp32s3-servo", "esp32s3-timer-blink", "esp32s3-traffic-light",
                "esp32s3-web-get", WifiExample,
            ],
            Board.Examples());
        foreach (var example in Board.Examples().Where(example => !apps.Contains(example)))
        {
            Board.CheckFolder(example);
            Assert.Equal(XtensaExamples.ReadmePins(example).Order(), XtensaExamples.DiagramPins(example).Order());
        }
    }

    [GeneratedRegex(@"PWM (?<hz>[\d.]+) Hz, duty [\d.]+% \((?<us>[\d.]+) us high\)")]
    private static partial Regex PulseLine();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    // a comment to the end of the line, and the spaces before it and at the end
    [GeneratedRegex(@"\s*//.*$|\s+$")]
    private static partial Regex Comment();
}
