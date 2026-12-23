using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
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
    /// The knob on GPIO 2 (ADC1's channel 1) at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms, as the
    /// README's chipsim command turns it: 4095 is about 3.1 V on the S3, so 1.65 V is 53%; the LED's PWM on GPIO 4 (the
    /// LEDC at 1 kHz) follows each reading within a few milliseconds, and each new voltage is one line on both console
    /// ports. The README quotes the build's memory line.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_knob_on_GPIO2_sets_the_PWM_duty_of_the_LED_on_GPIO4_and_each_new_voltage_is_a_console_line()
    {
        var example = await Board.BuildAsync("esp32s3-adc-pwm", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal("knob 1.649 V, LED 53%\r\nknob 2.999 V, LED 96%\r\nknob 0.499 V, LED 16%\r\n", Board.Text(run));
        var periods = XtensaExamples.PwmPeriods(run, 4);
        Assert.Equal([("1000.00", "53.21"), ("1000.00", "96.75"), ("1000.00", "16.11")], periods.Select(p => (p.Hz, p.Duty)));
        Assert.All(periods.Zip(new[] { 0.0, 300.0, 600.0 }), pair => Assert.InRange(pair.First.At - pair.Second, 0, 10));   // the turns
        Assert.Contains($"`{example.Size}`", XtensaExamples.Readme(example.Name), StringComparison.Ordinal);
    }

    /// <summary>
    /// The counter on GP-SPI2 (FSPI: SCK 12, MOSI 11) with chipsim's 74HC595, its latch on GPIO 10, as the README's command
    /// runs it: SPI2 is chipsim's bus 0 in mode 0 at 1 MHz; each digit, half a second apart, is on the shift register's
    /// outputs (Q0 to Q6 the segments A to G) when the console says it, on both ports, and the latch pulses once for each.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_counter_puts_each_digit_on_the_74HC595_on_SPI2_every_half_second()
    {
        var example = await Board.BuildAsync("esp32s3-spi-shift-register", _scratch, output);

        var run = Board.RunReadme(example);

        Assert.Equal(["SPI0 mode 0, 1000000 Hz"], run.After("SPI0 mode"));
        Assert.Equal("digit 0\r\ndigit 1\r\ndigit 2\r\ndigit 3\r\ndigit 4\r\n", Board.Text(run));
        var digits = XtensaExamples.ShiftRegisterDigits(run, "USB");
        Assert.Equal(Enumerable.Range(0, 5).Select(n => (n, XtensaExamples.DigitSegments[n])), digits.Select(d => (d.Digit, d.Outputs)));
        Assert.All(digits.Zip(digits.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, 499.9, 500.2));
        Assert.Equal(["low", "high", "low", "high", "low", "high", "low", "high", "low", "high", "low"],
            XtensaExamples.Levels(run, 10).Select(p => p.State));
        Assert.Contains($"`{example.Size}`", XtensaExamples.Readme(example.Name), StringComparison.Ordinal);
    }

    /// <summary>The storage example: nothing to wire, booted twice from one flash file in Espressif's QEMU (chipsim cannot).</summary>
    private const string StorageExample = "esp32s3-storage";

    /// <summary>
    /// The storage example as its README's "In QEMU" runs it, on the DevKitC-1 and, as its N16R8 section says, on the
    /// ESP32-S3 N16R8: built as the README says (the memory and Storage's lines the README quotes: the area from the first
    /// sector after the image to the end of the board's 8 or 16 MB), its ROM-direct image at the start of a flash file of
    /// 255s of the board's size, booted twice: boot 1, then boot 2 from the flash the first boot left.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData("esp32s3-devkitc", 8, "storage 8176 KB: SPI flash 0x4000-0x7fffff, erased 4096 bytes at a time")]
    [InlineData("esp32s3-n16r8", 16, "storage 16368 KB: SPI flash 0x4000-0xffffff, erased 4096 bytes at a time")]
    public async Task The_storage_example_counts_one_more_boot_from_the_flash_QEMU_keeps_between_two_starts(string target,
        int megabytes, string area)
    {
        var example = await (Board with { Target = target }).BuildAsync(StorageExample, _scratch, output, keep: true);

        var (first, second) = await Board.BootTwiceInQemuAsync(example, QemuMachine.Esp32s3, megabytes, Path.Combine(_scratch, "qemu"));

        Assert.Equal(area, example.Storage);
        var readme = XtensaExamples.Readme(StorageExample);
        Assert.Contains($"`{example.Size}`, then `{example.Storage}`", readme, StringComparison.Ordinal);
        var kilobytes = area.Split(' ')[1];
        Assert.True(first.Stop == QemuStop.Finished, first.ToString());
        Assert.Equal($"boot 1\r\nkept in the flash's storage area ({kilobytes} KB): press RST to count again\r\n", first.Text);
        Assert.True(second.Stop == QemuStop.Finished, second.ToString());
        Assert.Equal($"boot 2\r\nkept in the flash's storage area ({kilobytes} KB): press RST to count again\r\n", second.Text);
    }

    /// <summary>
    /// The storage example's README is the owner's checklist and its QEMU page: the build and flash commands, the boots on
    /// the board one at a time, QEMU from setup's --with-emulators with the 8 MB file of 255s and the image at its start as
    /// the test makes it, the two boots it prints, the N16R8's 16 MB; no chipsim command and no circuit (nothing to wire).
    /// </summary>
    [Fact]
    public void The_storage_examples_README_is_the_checklist_and_its_QEMU_page()
    {
        var readme = XtensaExamples.Readme(StorageExample).ReplaceLineEndings("\n");
        foreach (var text in new[]
        {
            @"chipsharp build bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-devkitc",
            @"chipsharp flash bin\Release\net10.0\Esp32s3Storage.dll -t esp32s3-devkitc", "**Not yet tried on a real board**",
            "## On the board: the checklist", "Press **RST** again: `boot 2`", "chipsharp setup -t esp32s3-devkitc --with-emulators",
            "$flash = [byte[]]((,255) * 8MB)",
            @"[IO.File]::ReadAllBytes(""$PWD\chipsharp-output\esp32s3-devkitc\Esp32s3Storage.rom.bin"").CopyTo($flash, 0)",
            "qemu-system-xtensa -machine esp32s3 -nographic -drive file=flash.bin,if=mtd,format=raw",
            "boot 1\nkept in the flash's storage area (8176 KB): press RST to count again\n",
            "boot 2\nkept in the flash's storage area (8176 KB): press RST to count again\n",
            "with a 16 MB file (`16MB` in the first line, `chipsharp-output\\esp32s3-n16r8` in the second): `boot 1`, then `boot 2`, `storage area (16368 KB)`",
        })
        {
            Assert.Contains(text, readme, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("chipsim esp32s3 ", readme, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Repository.Examples, StorageExample, "diagram.json")));
        Assert.DoesNotMatch(@"Registers\.\w+\(", XtensaExamples.Program(StorageExample));
    }

    /// <summary>
    /// Each example's README ends with a section for the owner's ESP32-S3 N16R8 board (its own target, 16 MB of flash, the
    /// heap in its PSRAM): the same program built and flashed with <c>-t esp32s3-n16r8</c>.
    /// </summary>
    [Fact]
    public void Each_examples_README_ends_with_the_N16R8_boards_section_and_its_build_and_flash_commands()
    {
        Assert.Equal(19, Board.Examples().Length);
        foreach (var example in Board.Examples())
        {
            var readme = XtensaExamples.Readme(example).ReplaceLineEndings("\n");
            var start = readme.IndexOf("\n## On the ESP32-S3 N16R8 board\n", StringComparison.Ordinal);
            Assert.True(start >= 0, $"{example}: the README has no section '## On the ESP32-S3 N16R8 board'");
            var section = readme[start..];
            Assert.DoesNotContain("\n## ", section[1..], StringComparison.Ordinal);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t esp32s3-n16r8", section, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t esp32s3-n16r8", section, StringComparison.Ordinal);
        }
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
        // and the ESP-IDF apps since (Bluetooth LE step 7's esp32s3-ble-serial, the networking's esp32s3-web-get, the
        // network examples' access point, clock, ESP-NOW pair and MQTT), which chipsim cannot run either and which have no
        // Wokwi circuit; and the storage example, which QEMU runs and which has nothing to wire
        string[] apps =
        [
            WifiExample, "esp32s3-ble-serial", "esp32s3-web-get", "esp32s3-access-point", "esp32s3-clock-sync", "esp32s3-espnow-pair",
            "esp32s3-mqtt", StorageExample,
        ];
        Assert.Equal(
            [
                "esp32s3-access-point", "esp32s3-adc-pwm", "esp32s3-ble-serial", "esp32s3-blink", "esp32s3-button", "esp32s3-classes",
                "esp32s3-clock-sync", "esp32s3-espnow-pair", "esp32s3-lcd-clock", "esp32s3-lcd-traffic-light", "esp32s3-mqtt",
                "esp32s3-serial", "esp32s3-servo", "esp32s3-spi-shift-register", StorageExample, "esp32s3-timer-blink",
                "esp32s3-traffic-light", "esp32s3-web-get", WifiExample,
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
