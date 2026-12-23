using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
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
public sealed partial class Esp32ExampleTests(ITestOutputHelper output) : IDisposable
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
    /// The servo on GPIO 18 sweeps 0 to 180 degrees and back: pulses of 1 to 2 ms, 50 times a second, from the LEDC. A step
    /// takes two periods on the ESP32 (a duty waits until the one before is taken), so the whole sweep takes 7.2 s.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_servo_sweeps_with_pulses_of_1_to_2_ms_at_50_Hz_on_GPIO18()
    {
        var example = await Board.BuildAsync("esp32-servo", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(
            "servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\nservo at 60 degrees: pulse 1333 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 120 degrees: pulse 1666 us\r\nservo at 150 degrees: pulse 1833 us\r\n" +
            "servo at 180 degrees: pulse 2000 us\r\nservo at 150 degrees: pulse 1833 us\r\nservo at 120 degrees: pulse 1666 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 60 degrees: pulse 1333 us\r\nservo at 30 degrees: pulse 1166 us\r\n" +
            "servo at 0 degrees: pulse 1000 us\r\n",
            Board.Text(run));

        // 30 degrees, 15 steps of two 20 ms periods, between the lines
        var times = run.Times("UART0: servo");
        Assert.InRange(times[2] - times[1], 599, 601);

        // the pin's measured pulses: 50 Hz, from 1 ms up to 2 ms (16 bits: a count is 0.305 us)
        var pulses = run.After("GPIO18 PWM").Select(line => PulseLine().Match(line)).Where(m => m.Success).ToList();
        Assert.NotEmpty(pulses);
        Assert.All(pulses, m => Assert.InRange(double.Parse(m.Groups["hz"].Value, CultureInfo.InvariantCulture), 49.9, 50.2));
        var lengths = pulses.Select(m => double.Parse(m.Groups["us"].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(lengths.Min(), 999, 1001);
        Assert.InRange(lengths.Max(), 1999, 2001);
    }

    /// <summary>
    /// The triangle on GPIO 25 (DAC1): from 0 V, a step every 2 ms up to 255 (3.3 V) and down to 0, the console counting
    /// the cycles, each 510 steps.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_triangle_climbs_and_falls_on_DAC1_a_step_every_2_ms()
    {
        var example = await Board.BuildAsync("esp32-dac-triangle", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal("a triangle on GPIO 25: 0 V to 3.3 V and back, 2 ms a step\r\ncycle 1\r\ncycle 2\r\n", Board.Text(run));
        var steps = run.After("GPIO25 DAC ").Select(line => DacStep().Match(line)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups["step"].Value, CultureInfo.InvariantCulture)).ToList();
        int[] cycle = [.. Enumerable.Range(1, 255), .. Enumerable.Range(0, 255).Reverse()];
        Assert.Equal([0, .. cycle, .. cycle], steps.Take(1 + 2 * cycle.Length));
        Assert.Contains(run.After("GPIO25 DAC "), line => line.EndsWith("GPIO25 DAC 3.300 V (step 255)", StringComparison.Ordinal));
        var times = run.Times("GPIO25 DAC ");
        Assert.InRange(times[100] - times[99], 2.0, 2.05);
        var cycles = run.Times("UART0: cycle");
        Assert.InRange(cycles[1] - cycles[0], 1020, 1030);
    }

    /// <summary>
    /// The clock reads the DS1307's date (halted: the program sets one), shows the date and the time on the LCD and counts
    /// the seconds from its own clock; without an LCD it says so.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_LCD_clock_shows_the_DS1307s_date_and_time_each_second()
    {
        var example = await Board.BuildAsync("esp32-lcd-clock", _scratch, output);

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
    /// What PicoTrafficLightLcd's LCD shows in its simulator (rp2040js, the owner's simulate.ps1: the button pressed at
    /// 2.5 s, 15.5 s run), each time it changes: the ESP32-C5's LCD traffic light shows it too.
    /// </summary>
    internal static readonly string[] PicoLcd =
    [
        "LCD 0x27: |Road 1   turn 8s|", "LCD 0x27: |green         4s|", "LCD 0x27: |Road 1   turn 7s|",
        "LCD 0x27: |green         3s|", "LCD 0x27: |Road 1   turn 6s|", "LCD 0x27: |green         2s|",
        "LCD 0x27: |Road 1   turn 4s|", "LCD 0x27: |yellow        1s|", "LCD 0x27: |Road 1   turn 3s|",
        "LCD 0x27: |red           2s|", "LCD 0x27: |Road 1   turn 2s|", "LCD 0x27: |red           1s|",
        "LCD 0x27: |Road 1   turn 1s|", "LCD 0x27: |switching       |", "LCD 0x27: |Road 2   turn 8s|",
        "LCD 0x27: |green         4s|", "LCD 0x27: |Road 2   turn 7s|", "LCD 0x27: |green         3s|",
        "LCD 0x27: |Road 2   turn 6s|", "LCD 0x27: |green         2s|", "LCD 0x27: |Road 2   turn 5s|",
        "LCD 0x27: |green         1s|", "LCD 0x27: |Road 2   turn 4s|", "LCD 0x27: |yellow        1s|",
        "LCD 0x27: |Road 2   turn 3s|", "LCD 0x27: |red           2s|", "LCD 0x27: |Road 2   turn 2s|",
        "LCD 0x27: |red           1s|", "LCD 0x27: |Road 2   turn 1s|", "LCD 0x27: |switching       |",
        "LCD 0x27: |Road 1   turn 8s|", "LCD 0x27: |green         4s|",
    ];

    /// <summary>
    /// The owner's LCD traffic light, its Pico program with only the pins and the I2C bus changed, runs 15.5 s with the
    /// button on GPIO 19 pressed at 2.5 s, during lane 1's green: its console lines and each text its LCD shows are those
    /// the Pico version prints; the lights, the heartbeat and the turn display are on the pins the README says.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_LCD_traffic_light_prints_and_shows_what_the_Pico_version_does()
    {
        var example = await Board.BuildAsync("esp32-lcd-traffic-light", _scratch, output);

        var run = Board.RunReadme(example);

        // the same lines and the same screens, in the same order, as the Pico's
        Assert.Equal(PicoConsole, Board.Text(run).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(PicoLcd, run.After("LCD 0x27: "));
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO19", State: "input pull-down" });

        // the press at 2.5 s cuts the green, as on the Pico
        var times = run.Times("UART0: lane : 1 interrupted");
        Assert.Single(times);
        Assert.InRange(times[0], 2500, 2515);

        // the signal: lane 1 green on GPIO 27, then yellow (26), red (25); the heartbeat (23) toggles every 500 ms
        Assert.True(XtensaExamples.IsHigh(run, 27, 1000) && !XtensaExamples.IsHigh(run, 25, 1000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 26, 3000) && !XtensaExamples.IsHigh(run, 27, 3000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 25, 5000) && !XtensaExamples.IsHigh(run, 26, 5000), $"{example}\n{run}");
        Assert.True(XtensaExamples.IsHigh(run, 27, 8000), $"{example}\n{run}");
        var heartbeat = XtensaExamples.Levels(run, 23);
        Assert.InRange(heartbeat.Count, 30, 32);
        Assert.InRange(heartbeat[2].Milliseconds - heartbeat[1].Milliseconds, 499.9, 500.2);

        // the turn display (A to G on GPIO 32, 33, 4, 18, 2, 12, 13) at 1 s into lane 1's turn shows 7: A, B and C
        int[] segments = [32, 33, 4, 18, 2, 12, 13];
        Assert.Equal([true, true, true, false, false, false, false], segments.Select(pin => XtensaExamples.IsHigh(run, pin, 1500)).ToArray());
    }

    /// <summary>
    /// The ESP32's LCD traffic light is the ESP32-C5's, and so the Pico's, as it is: after the header comment the two
    /// programs are the same line for line but for numbers (the pins).
    /// </summary>
    [Fact]
    public void The_LCD_traffic_light_is_the_C5s_program_but_for_the_pin_numbers()
    {
        static string[] Body(string example)
        {
            var program = XtensaExamples.Program(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            return program[program.IndexOf("using System;", StringComparison.Ordinal)..].Split('\n');
        }

        var esp32 = Body("esp32-lcd-traffic-light");
        var c5 = Body("esp32c5-lcd-traffic-light");

        Assert.Equal(c5.Select(line => Digits().Replace(line, "#")), esp32.Select(line => Digits().Replace(line, "#")));
        Assert.Equal(5, esp32.Zip(c5).Count(pair => pair.First != pair.Second));   // the signal, the LCD, the display, the button (2)
    }

    /// <summary>
    /// The knob on GPIO 32 (ADC1's channel 4) at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms, as the
    /// README's chipsim command turns it: the LED's PWM on GPIO 23 (the LEDC at 1 kHz) is steady low until the first
    /// reading, then follows each one within a few milliseconds, and each new voltage is one console line, the volts from
    /// the chip's own calibration. The README quotes the build's memory line.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_knob_on_GPIO32_sets_the_PWM_duty_of_the_LED_on_GPIO23_and_each_new_voltage_is_a_console_line()
    {
        var example = await Board.BuildAsync("esp32-adc-pwm", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal("knob 1.649 V, LED 50%\r\nknob 2.999 V, LED 90%\r\nknob 0.499 V, LED 15%\r\n", Board.Text(run));
        Assert.Equal("GPIO23 PWM steady low", run.After("GPIO23 PWM")[0]);
        var periods = XtensaExamples.PwmPeriods(run, 23);
        Assert.Equal([("1000.00", "50.01"), ("1000.00", "90.92"), ("1000.00", "15.14")], periods.Select(p => (p.Hz, p.Duty)));
        Assert.All(periods.Zip(new[] { 0.0, 300.0, 600.0 }), pair => Assert.InRange(pair.First.At - pair.Second, 0, 10));   // the turns
        Assert.All(periods.Zip(run.Times("UART0: knob")), pair => Assert.InRange(pair.Second - pair.First.At, 0, 2));
        Assert.Contains($"`{example.Size}`", XtensaExamples.Readme(example.Name), StringComparison.Ordinal);
    }

    /// <summary>
    /// The counter on SPI3 (VSPI: SCK 18, MOSI 23) with chipsim's 74HC595, its latch on GPIO 19, as the README's command
    /// runs it: SPI3 is chipsim's bus 1 in mode 0 at 1 MHz; each digit, half a second apart, is on the shift register's
    /// outputs (Q0 to Q6 the segments A to G) when the console says it, and the latch pulses once for each.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_counter_puts_each_digit_on_the_74HC595_on_SPI3_every_half_second()
    {
        var example = await Board.BuildAsync("esp32-spi-shift-register", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(["SPI1 mode 0, 1000000 Hz"], run.After("SPI1 mode"));
        Assert.Equal("digit 0\r\ndigit 1\r\ndigit 2\r\ndigit 3\r\ndigit 4\r\n", Board.Text(run));
        var digits = XtensaExamples.ShiftRegisterDigits(run, "UART0");
        Assert.Equal(Enumerable.Range(0, 5).Select(n => (n, XtensaExamples.DigitSegments[n])), digits.Select(d => (d.Digit, d.Outputs)));
        Assert.All(digits.Zip(digits.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, 499.9, 500.2));
        Assert.Equal(["low", "high", "low", "high", "low", "high", "low", "high", "low", "high", "low"],
            XtensaExamples.Levels(run, 19).Select(p => p.State));
        Assert.Contains($"`{example.Size}`", XtensaExamples.Readme(example.Name), StringComparison.Ordinal);
    }

    /// <summary>The storage example: nothing to wire, booted twice from one flash file in Espressif's QEMU (chipsim cannot).</summary>
    private const string StorageExample = "esp32-storage";

    /// <summary>
    /// The storage example as its README's "In QEMU" runs it: built as the README says (the memory and Storage's lines the
    /// README quotes: the area from the first sector after the image at 0x1000 to the module's 4 MB), its ROM-direct image
    /// at 4096 in a 4 MB flash file of 255s, booted twice: boot 1, then boot 2 from the flash the first boot left.
    /// </summary>
    [QemuFact]
    [RunsLong]
    public async Task The_storage_example_counts_one_more_boot_from_the_flash_QEMU_keeps_between_two_starts()
    {
        var example = await Board.BuildAsync(StorageExample, _scratch, output, keep: true);

        var (first, second) = await Board.BootTwiceInQemuAsync(example, QemuMachine.Esp32, 4, Path.Combine(_scratch, "qemu"));

        Assert.Equal("storage 4076 KB: SPI flash 0x5000-0x3fffff, erased 4096 bytes at a time", example.Storage);
        var readme = XtensaExamples.Readme(StorageExample);
        Assert.Contains($"`{example.Size}`, then `{example.Storage}`", readme, StringComparison.Ordinal);
        Assert.True(first.Stop == QemuStop.Finished, first.ToString());
        Assert.Equal("boot 1\r\nkept in the flash's storage area (4076 KB): press EN to count again\r\n", first.Text);
        Assert.True(second.Stop == QemuStop.Finished, second.ToString());
        Assert.Equal("boot 2\r\nkept in the flash's storage area (4076 KB): press EN to count again\r\n", second.Text);
    }

    /// <summary>
    /// The storage example's README is the owner's checklist and its QEMU page: the build and flash commands, the boots on
    /// the board one at a time, QEMU from setup's --with-emulators with the 4 MB file of 255s and the image at 4096 as
    /// the test makes it, the two boots it prints; no chipsim command and no circuit (nothing to wire). The program counts
    /// with Settings, the portable API alone.
    /// </summary>
    [Fact]
    public void The_storage_examples_README_is_the_checklist_and_its_QEMU_page()
    {
        var readme = XtensaExamples.Readme(StorageExample);
        foreach (var text in new[]
        {
            @"chipsharp build bin\Release\net10.0\Esp32Storage.dll -t esp32-devkitc",
            @"chipsharp flash bin\Release\net10.0\Esp32Storage.dll -t esp32-devkitc", "**Not yet tried on a real board**",
            "## On the board: the checklist", "Press **EN** again: `boot 2`", "chipsharp setup -t esp32-devkitc --with-emulators",
            "$flash = [byte[]]((,255) * 4MB)",
            @"[IO.File]::ReadAllBytes(""$PWD\chipsharp-output\esp32-devkitc\Esp32Storage.rom.bin"").CopyTo($flash, 4096)",
            "qemu-system-xtensa -machine esp32 -nographic -drive file=flash.bin,if=mtd,format=raw",
            "boot 1\nkept in the flash's storage area (4076 KB): press EN to count again\n",
            "boot 2\nkept in the flash's storage area (4076 KB): press EN to count again\n",
        })
        {
            Assert.Contains(text, readme.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("chipsim esp32 ", readme, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Repository.Examples, StorageExample, "diagram.json")));
        var program = XtensaExamples.Program(StorageExample);
        Assert.Contains("Settings.SetInt(Boots, boots);", program, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);
    }

    /// <summary>
    /// Each example has a README with the build, flash and chipsim commands (the program's header has the same chipsim
    /// command), a Wokwi circuit on the DevKitC's part that wires only safe pins, directly, the same pins as the README's
    /// wiring table, and a program of the portable API alone; but the ESP-IDF apps, which chipsim cannot run, whose READMEs
    /// are the owner's checklists (<see cref="EspIdf.EspIdfEsp32ExampleTests"/>), and the storage example, which QEMU runs.
    /// </summary>
    [Fact]
    public void Each_example_has_a_README_a_circuit_and_a_program_of_the_portable_API_on_safe_pins()
    {
        string[] others = [.. EspIdf.EspIdfEsp32ExampleTests.Examples, StorageExample];
        Assert.Equal(
            [
                "esp32-adc-pwm", "esp32-ble-serial", "esp32-blink", "esp32-button", "esp32-classes", "esp32-dac-triangle",
                "esp32-lcd-clock", "esp32-lcd-traffic-light", "esp32-serial", "esp32-servo", "esp32-spi-shift-register",
                StorageExample, "esp32-timer-blink", "esp32-traffic-light", "esp32-wifi",
            ],
            Board.Examples());
        foreach (var example in Board.Examples().Where(example => !others.Contains(example)))
        {
            Board.CheckFolder(example);
            Assert.Equal(XtensaExamples.ReadmePins(example).Order(), XtensaExamples.DiagramPins(example).Order());
        }
    }

    [GeneratedRegex(@"PWM (?<hz>[\d.]+) Hz, duty [\d.]+% \((?<us>[\d.]+) us high\)")]
    private static partial Regex PulseLine();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"DAC [0-9.]+ V \(step (?<step>\d+)\)$")]
    private static partial Regex DacStep();
}
