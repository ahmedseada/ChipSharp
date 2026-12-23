using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using PinChange = ChipSharp.Simulators.PinChange;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// The SuperMini's examples run in chipsim's esp32c3 (the ROM-direct image, as the ROM starts it) with what their circuit
/// gives them (a button pressed, commands typed on the USB console, an LCD and a DS1307 on I2C0): each pin's timeline and
/// what each prints on the console, as the C6's examples are checked; the board itself has not yet been tried. The board's
/// LED (GPIO 8) is lit when the pin is low.
/// </summary>
public sealed partial class Esp32c3ExampleTests
{
    /// <summary>The board's LED on GPIO 8: Pin.Output, the first toggle at once, then a change every 500 ms.</summary>
    [PicoFact]
    [RunsLong]
    public async Task The_blink_toggles_GPIO8_every_half_second_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-blink");

        var run = Run(example, 1600);

        var led = Led(run, 8);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.1);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }

        Assert.Empty(Text(run));
    }

    /// <summary>The BOOT button on GPIO 9, its pull-up on: each press (a fall) toggles GPIO 8, a release does not.</summary>
    [PicoFact]
    [RunsLong]
    public async Task The_BOOT_button_on_GPIO9_toggles_GPIO8_on_each_press_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-button");

        var run = Run(example, 1600, "--input", "GPIO9=high", "--input", "GPIO9=low@200ms", "--input", "GPIO9=high@400ms",
            "--input", "GPIO9=low@600ms", "--input", "GPIO9=high@800ms", "--input", "GPIO9=low@1000ms");

        Assert.Contains(run.Pins, p => p is { Pin: "GPIO9", State: "input pull-up" });
        var led = Led(run, 8);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high"]), $"{example}\n{run}");
        Assert.InRange(led[0].Milliseconds, 0, 1);
        Assert.InRange(led[1].Milliseconds, 200, 200.1);
        Assert.InRange(led[2].Milliseconds, 600, 600.1);
        Assert.InRange(led[3].Milliseconds, 1000, 1000.1);
    }

    /// <summary>
    /// The prompt on the USB console: each command is answered, and GPIO 8 follows, low for "on" (the LED lit when the pin
    /// is low), high from the start and for "off".
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_serial_prompt_switches_and_blinks_the_LED_and_answers_each_command_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-serial");

        var run = Run(example, 1000, "--send", @"USB=on\n@100ms", "--send", @"USB=blink 200\n@200ms",
            "--send", @"USB=status\n@500ms", "--send", @"USB=off\n@600ms", "--send", @"USB=blink x\n@700ms",
            "--send", @"USB=hello world\n@800ms", "--send", @"USB=status\n@900ms");

        Assert.Equal(
            "ChipSharp on an ESP32-C3. Commands: on, off, blink <ms>, status\r\n" +
            "> LED on\r\n" +
            "> LED blinking every 200 ms\r\n" +
            "> LED blinking, 3 commands\r\n" +
            "> LED off\r\n" +
            "> blink needs a number of milliseconds: blink 200\r\n" +
            "> you said: hello world\r\n" +
            "> LED off, 7 commands\r\n" +
            "> ",
            Text(run));

        var led = Led(run, 8);
        Assert.True(led.Select(p => p.State).SequenceEqual(["high", "low", "high"]), $"{example}\n{run}");
        Assert.InRange(led[0].Milliseconds, 0, 1);
        Assert.InRange(led[1].Milliseconds, 100, 100.2);
        Assert.InRange(led[2].Milliseconds, 400, 400.2);
    }

    /// <summary>The LED toggles every half second from the timer event and Main prints the uptime each second.</summary>
    [PicoFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_from_the_timer_event_while_Main_prints_the_uptime_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-timer-blink");

        var run = Run(example, 3500);

        var led = Led(run, 8);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low", "high", "low"]),
            $"{example}\n{run}");
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500.0 * i - 1, 500.0 * i + 1);
        }

        Assert.Equal(
            "ChipSharp on an ESP32-C3: the LED blinks from the timer event\r\n" +
            "uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles\r\n" +
            "uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles\r\n" +
            "uptime 3 s (Stopwatch), 3 s (DateTime), 6 toggles\r\n",
            Text(run));
    }

    /// <summary>
    /// The traffic light with classes, its BOOT button pressed at 2.5 s during lane 1's green, for 16 s: the status lines,
    /// a second apart, the green the press cuts, which light is on at some times (lane 1: red 0, yellow 1, green 3; lane 2:
    /// red 4, yellow 5, green 6).
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_classes_traffic_light_prints_its_turns_and_its_button_cuts_a_green_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-classes");

        var run = Run(example, 16_000, "--input", "GPIO9=high", "--input", "GPIO9=low@2500ms", "--input", "GPIO9=high@2700ms");

        Assert.Equal(
            "turn 1   signal: green 4\r\nturn 1   signal: green 3\r\nturn 1   signal: green 2\r\n" +
            "turn 1 : green cut short\r\n" +
            "turn 1   signal: yellow 1\r\nturn 1   signal: red 2\r\nturn 1   signal: red 1\r\n" +
            "turn 2   signal: green 4\r\nturn 2   signal: green 3\r\nturn 2   signal: green 2\r\nturn 2   signal: green 1\r\n" +
            "turn 2   signal: yellow 1\r\nturn 2   signal: red 2\r\nturn 2   signal: red 1\r\n" +
            "turn 3   signal: green 4\r\nturn 3   signal: green 3\r\nturn 3   signal: green 2\r\nturn 3   signal: green 1\r\n",
            Text(run));

        var lines = run.ToString().Split('\n').Where(line => line.Contains("USB: turn", StringComparison.Ordinal)).ToList();
        var times = lines.Select(line => double.Parse(line[1..line.IndexOf(" ms]", StringComparison.Ordinal)].Trim(),
            CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(times[1] - times[0], 999, 1003);
        Assert.InRange(times[3], 2500, 2504);

        (double At, string Lights)[] expected =
        [
            (500, "GPIO3 GPIO4"), (2400, "GPIO3 GPIO4"), (3000, "GPIO1 GPIO4"), (5000, "GPIO0 GPIO4"),
            (7000, "GPIO0 GPIO6"), (10000, "GPIO0 GPIO5"), (11000, "GPIO0 GPIO4"), (13000, "GPIO3 GPIO4"),
            (15000, "GPIO3 GPIO4"),
        ];
        foreach (var (at, lights) in expected)
        {
            var on = string.Join(' ', new[] { "GPIO0", "GPIO1", "GPIO3", "GPIO4", "GPIO5", "GPIO6" }
                .Where(pin => IsHigh(run.Pins, pin, at)));
            Assert.Equal((at, lights), (at, on));
        }
    }

    /// <summary>
    /// The LCD traffic light, 15.5 s with the button on GPIO 2 pressed at 2.5 s: its console lines and each text its LCD
    /// shows are those the Pico version prints; the lights (0, 1, 3) and the turn display (A to G on GPIO 4, 5, 6, 7, 10, 20,
    /// 21) are on the pins the README says, and nothing blinks a heartbeat (the board's LED, GPIO 8, is the bus's SDA).
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_LCD_traffic_light_prints_and_shows_what_the_Pico_version_does_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-lcd-traffic-light");

        var run = Run(example, 15_500, "--i2c", "0:0x27=lcd1602", "--input", "GPIO2=high@2500ms", "--input", "GPIO2=low@2700ms");

        Assert.Equal(Xtensa.Esp32ExampleTests.PicoConsole, Text(run).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(Xtensa.Esp32ExampleTests.PicoLcd, run.After("LCD 0x27: "));
        Assert.Contains(run.Pins, p => p is { Pin: "GPIO2", State: "input pull-down" });

        var times = run.Times("USB: lane : 1 interrupted");
        Assert.Single(times);
        Assert.InRange(times[0], 2500, 2520);

        Assert.True(IsHigh(run.Pins, "GPIO3", 1000) && !IsHigh(run.Pins, "GPIO0", 1000), $"{example}\n{run}");
        Assert.True(IsHigh(run.Pins, "GPIO1", 3000) && !IsHigh(run.Pins, "GPIO3", 3000), $"{example}\n{run}");
        Assert.True(IsHigh(run.Pins, "GPIO0", 5000) && !IsHigh(run.Pins, "GPIO1", 5000), $"{example}\n{run}");
        Assert.True(IsHigh(run.Pins, "GPIO3", 8000), $"{example}\n{run}");
        Assert.Empty(Led(run, 8));

        // 1 s into lane 1's turn the display shows 7: 0x07 is A, B and C
        var segments = new[] { 4, 5, 6, 7, 10, 20, 21 };
        Assert.Equal(
            [true, true, true, false, false, false, false],
            segments.Select(pin => IsHigh(run.Pins, "GPIO" + pin.ToString(CultureInfo.InvariantCulture), 1500)).ToArray());
    }

    /// <summary>The servo on GPIO 10 sweeps 0 to 180 degrees and back: pulses of 1 to 2 ms, 50 times a second (the LEDC).</summary>
    [PicoFact]
    [RunsLong]
    public async Task The_servo_sweeps_with_pulses_of_1_to_2_ms_at_50_Hz_on_GPIO10_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-servo");

        var run = Run(example, 3800);

        Assert.Equal(
            "servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\nservo at 60 degrees: pulse 1333 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 120 degrees: pulse 1666 us\r\nservo at 150 degrees: pulse 1833 us\r\n" +
            "servo at 180 degrees: pulse 2000 us\r\nservo at 150 degrees: pulse 1833 us\r\nservo at 120 degrees: pulse 1666 us\r\n" +
            "servo at 90 degrees: pulse 1500 us\r\nservo at 60 degrees: pulse 1333 us\r\nservo at 30 degrees: pulse 1166 us\r\n" +
            "servo at 0 degrees: pulse 1000 us\r\n",
            Text(run));

        var pulses = run.After("GPIO10 PWM").Select(line => PulseLine().Match(line)).Where(m => m.Success).ToList();
        Assert.NotEmpty(pulses);
        Assert.All(pulses, m => Assert.InRange(double.Parse(m.Groups["hz"].Value, CultureInfo.InvariantCulture), 49.9, 50.2));
        var lengths = pulses.Select(m => double.Parse(m.Groups["us"].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(lengths.Min(), 990, 1010);
        Assert.InRange(lengths.Max(), 1990, 2010);
    }

    /// <summary>The clock reads the DS1307's date on I2C0 (SDA 8, SCL 9), shows it on the LCD and counts the seconds.</summary>
    [PicoFact]
    [RunsLong]
    public async Task The_LCD_clock_shows_the_DS1307s_date_and_time_each_second_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-lcd-clock");

        var running = Run(example, 3500, "--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00");
        var halted = Run(example, 2500, "--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@halted");
        var noLcd = Run(example, 500);

        Assert.Equal("The time from the DS1307: 2026-11-27 18:00:00\r\n", Text(running));
        Assert.Equal(
            [
                "|Fri 27 Nov 2026 |", "|18:00:00        |", "|Fri 27 Nov 2026 |", "|18:00:01        |",
                "|Fri 27 Nov 2026 |", "|18:00:02        |", "|Fri 27 Nov 2026 |", "|18:00:03        |",
            ],
            running.After("LCD 0x27: ").Select(line => line[10..]));
        var seconds = running.Times("LCD 0x27: |18:00");
        Assert.InRange(seconds[1] - seconds[0], 999, 1003);

        Assert.Equal("No DS1307 running: the clock starts at 2026-11-27 18:00:00\r\n", Text(halted));
        Assert.Equal("|18:00:02        |", halted.After("LCD 0x27: ")[^1][10..]);
        Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", Text(noLcd));
    }

    /// <summary>
    /// The knob on GPIO 3 at 0 V, then 1.65 V at 100 ms and 3.3 V at 300 ms, as the README's chipsim command turns it: one
    /// console line for each voltage (the C3's nominal 4.4 V scale, the knob's 3.3 V its top), and the LED's PWM on GPIO 10
    /// (the LEDC at 1 kHz) steady low, then half, then all but the last count, each a few milliseconds after its turn.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_knob_on_GPIO3_sets_the_PWM_duty_of_the_LED_on_GPIO10_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-adc-pwm");

        var run = Run(example, ReadmeOptions(example));

        Assert.Equal("knob 0.000 V, LED 0%\r\nknob 1.649 V, LED 50%\r\nknob 3.299 V, LED 100%\r\n", Text(run));
        Assert.Equal("GPIO10 PWM steady low", run.After("GPIO10 PWM")[0]);
        var periods = Xtensa.XtensaExamples.PwmPeriods(run, 10);
        Assert.Equal(["49.98", "99.97"], periods.Select(p => p.Duty).Distinct());
        Assert.All(periods, p => Assert.Equal("1000.00", p.Hz));
        Assert.InRange(periods.First(p => p.Duty == "49.98").At, 100, 110);
        Assert.InRange(periods.First(p => p.Duty == "99.97").At, 300, 310);
        Assert.Contains($"`{example.Size}`", Readme(example), StringComparison.Ordinal);
    }

    /// <summary>
    /// The counter on GP-SPI2 (chipsim's bus 0: SCK 4, MOSI 6) with chipsim's 74HC595, its latch on GPIO 7, as the README's
    /// command runs it for 2 s: mode 0 at 1 MHz; each digit, half a second apart, is on the shift register's outputs (Q0
    /// to Q6 the segments A to G) when the console says it, and the latch pulses once for each.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_counter_puts_each_digit_on_the_74HC595_every_half_second_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-spi-shift-register");

        var run = Run(example, ReadmeOptions(example));

        Assert.Equal(["SPI0 mode 0, 1000000 Hz"], run.After("SPI0 mode"));
        Assert.Equal("digit 0\r\ndigit 1\r\ndigit 2\r\ndigit 3\r\n", Text(run));
        var digits = Xtensa.XtensaExamples.ShiftRegisterDigits(run, "USB");
        Assert.Equal(Enumerable.Range(0, 4).Select(n => (n, Xtensa.XtensaExamples.DigitSegments[n])), digits.Select(d => (d.Digit, d.Outputs)));
        Assert.All(digits.Zip(digits.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, 499.9, 500.2));
        Assert.Equal(["low", "high", "low", "high", "low", "high", "low", "high", "low"], Led(run, 7).Select(p => p.State));
        Assert.Contains($"`{example.Size}`", Readme(example), StringComparison.Ordinal);
    }

    /// <summary>
    /// The storage example as the README runs it: twice with the same --flash-file, 500 ms each: the first boot erases
    /// Settings' first sector (at the end of the 4 MB) and prints boot 1, the second finds the count and prints boot 2, with
    /// no erase. The README quotes the build's memory and Storage's lines.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_storage_example_counts_one_more_boot_on_the_same_flash_file_in_chipsim()
    {
        var example = await BuildAsync("esp32c3-storage");
        var flash = Path.Combine(_scratch, "boots.bin");
        string[] options = [.. ReadmeOptions(example).Select(option => option == "boots.bin" ? flash : option)];

        var first = Run(example, options);
        var second = Run(example, options);

        Assert.Equal("storage 4084 KB: SPI flash 0x3000-0x3fffff, erased 4096 bytes at a time", example.Storage);
        Assert.Equal("boot 1\r\n", Text(first));
        Assert.Equal(["flash: erased 4096 bytes at 0x003fe000"], first.After("flash: erased"));
        Assert.Equal("boot 2\r\n", Text(second));
        Assert.Empty(second.After("flash: erased"));
        Assert.Equal(4 << 20, new FileInfo(flash).Length);
        Assert.Contains($"`{example.Size}`", Readme(example), StringComparison.Ordinal);
        Assert.Contains($"`{example.Storage}`", Readme(example), StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs the example's ROM-direct image in chipsim's ESP32-C3 with the command line's options; it must still be running
    /// when the time is up (each loops forever, or waits for a line), never stopped by a failure.
    /// </summary>
    private static SimulationResult Run(BuiltExample example, double milliseconds, params string[] options) =>
        Run(example, ["--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]);

    /// <summary>Runs the example's ROM-direct image in chipsim's ESP32-C3 with these options (chipsim's own, after the image).</summary>
    private static SimulationResult Run(BuiltExample example, IReadOnlyList<string> options)
    {
        var run = Simulation.Run(SimulationOptions.Parse("esp32c3", [example.Rom, .. options]));
        Assert.True(run.ExitCode == 0, $"{example}\n{run}");
        Assert.DoesNotContain("failed", run.Stopped, StringComparison.Ordinal);
        return run;
    }

    /// <summary>
    /// The options of the README's chipsim command (the line of its code block that starts with "chipsim esp32c3
    /// chipsharp-output", which the program's header gives too) after its image, which must be the ROM-direct one the
    /// build writes.
    /// </summary>
    private static string[] ReadmeOptions(BuiltExample example)
    {
        var command = Readme(example).Split('\n').Select(line => line.Trim())
            .Where(line => line.StartsWith("chipsim esp32c3 chipsharp-output", StringComparison.Ordinal)).Distinct().Single();
        Assert.Contains(command, File.ReadAllText(Path.Combine(Repository.Examples, example.Name, "Program.cs")), StringComparison.Ordinal);
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal($@"chipsharp-output\esp32c3-supermini\{Path.GetFileName(example.Rom)}", words[2]);
        return words[3..];
    }

    private static string Readme(BuiltExample example) => File.ReadAllText(Path.Combine(Repository.Examples, example.Name, "README.md"));

    /// <summary>The pin's highs and lows.</summary>
    private static List<PinChange> Led(SimulationResult run, int gpio) =>
        [.. run.Pins.Where(p => p.Pin == "GPIO" + gpio.ToString(CultureInfo.InvariantCulture) && p.State is "low" or "high")];

    /// <summary>What the program printed on the USB console.</summary>
    private static string Text(SimulationResult run) => Encoding.ASCII.GetString(run.SerialOf("USB"));

    /// <summary>True when the pin's last high or low at or before <paramref name="at"/> ms was high.</summary>
    private static bool IsHigh(IReadOnlyList<PinChange> pins, string pin, double at) =>
        pins.LastOrDefault(p => p.Pin == pin && p.Milliseconds <= at && p.State is "low" or "high")?.State == "high";

    [GeneratedRegex(@"PWM (?<hz>[\d.]+) Hz, duty [\d.]+% \((?<us>[\d.]+) us high\)")]
    private static partial Regex PulseLine();
}
