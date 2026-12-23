using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Nano's examples run: each built as its README says (dotnet build of the project, then chipsharp build -t nano of
/// its .dll, which must print the size the README gives) and run in the avr8js simulator with its README's own command,
/// which plays what the Wokwi circuit would give it (a button pressed, a knob turned, an LCD and a DS1307 on the I2C
/// bus). A run must go on for the whole time, and change only the pins the README's wiring table names (or D13, the LED
/// "L" on the board).
/// </summary>
public sealed partial class NanoExampleTests
{
    /// <summary>The segments each digit lights, bit 0 = A (SevenSegment's shapes).</summary>
    private static readonly byte[] Digits = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    /// <summary>The traffic light's turn display: the Nano pins of its segments A to G.</summary>
    private static readonly string[] TurnSegments = ["D3", "D4", "D7", "D8", "D9", "D11", "D10"];

    /// <summary>The .dll of each example built, by the example's folder.</summary>
    private readonly Dictionary<string, string> _dlls = [];

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blink_toggles_D13_every_half_second()
    {
        var run = await RunReadmeAsync("nano-blink");

        var led = Levels(run, "D13");
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 0, 0.1); // Pin.Output, then the first toggle at once
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_D13_from_the_timer_event_every_half_second()
    {
        var run = await RunReadmeAsync("nano-timer-blink");

        var led = Levels(run, "D13");
        Assert.Equal(["low", "high", "low", "high"], led.Select(p => p.State));
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500 * i, 500 * i + 0.1);
        }
    }

    /// <summary>The button on D2 (the README's run: pressed at 200 and 500 ms) toggles D13 at once, through INT0.</summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_D2_toggles_D13_on_each_press_with_the_pins_pull_up_on()
    {
        var run = await RunReadmeAsync("nano-button");

        Assert.Equal("input pull-up", Assert.Single(run.Pins, p => p.Pin == "D2").State);
        var led = Levels(run, "D13");
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 200, 200.05);
        Assert.InRange(led[2].Milliseconds, 500, 500.05);
    }

    /// <summary>
    /// The serial example: its first line and a count each second on USART0 at 115200 baud (U2X: 117647 really), and
    /// what is typed (sent to D0 at 1.3 s) comes straight back, between two counts.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_example_counts_every_second_and_sends_back_what_is_typed()
    {
        var run = await RunReadmeAsync("nano-serial");

        Assert.Equal("ChipSharp on an Arduino Nano: a count every second; type, and it comes back\r\n" +
            "count 0\r\ncount 1\r\nhi Nano\r\ncount 2\r\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.InRange(run.Usart0BaudRates[^1], 115_200 * 0.97, 115_200 * 1.03);
        Assert.InRange(run.Time("USART0: count 1") - run.Time("USART0: count 0"), 1000, 1010);
    }

    /// <summary>
    /// The Nano's own example: A6 and A7, the analog inputs the Uno does not have, read as the simulator sets them (the
    /// README's run: 1 V and 4 V, then A6 at 2.5 V from 400 ms and A7 at 0 V from 700 ms; then readings given as
    /// numbers), a line each time one moves; and the Uno refuses the program, as its chip has no A6 and A7.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_analog_example_reads_A6_and_A7_as_the_simulator_sets_them()
    {
        var run = await RunReadmeAsync("nano-analog");

        Assert.Equal("ChipSharp on an Arduino Nano: the knobs on A6 and A7\r\n" +
            "A6 204 (996 mV), A7 819 (3999 mV)\r\n" +
            "A6 512 (2500 mV), A7 819 (3999 mV)\r\n" +
            "A6 512 (2500 mV), A7 0 (0 mV)\r\n", Encoding.ASCII.GetString(run.Usart0));
        // each change on the console within one turn of the loop (two readings and 50 ms)
        Assert.InRange(run.Time("USART0: A6 512") - 400, 0, 60);
        Assert.InRange(run.Time("USART0: A6 512 (2500 mV), A7 0") - 700, 0, 60);

        var ends = await AvrSimulator.RunAsync(BuiltHex("nano-analog"), 300, "--adc", "A6=0", "--adc", "A7=1023");
        Assert.True(ends.ExitCode == 0, ends.ToString());
        Assert.Equal(["ChipSharp on an Arduino Nano: the knobs on A6 and A7", "A6 0 (0 mV), A7 1023 (4995 mV)"], ends.Usart0Lines);

        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", Dll("nano-analog"), "-t", "uno", "-o", Path.Combine(_scratch, "uno"));
        Assert.NotEqual(0, exitCode);
        Assert.Contains("GPIO 20 cannot be an analog input on the target 'uno'", error, StringComparison.Ordinal);
        Assert.Contains("GPIO 21 cannot be an analog input on the target 'uno'", error, StringComparison.Ordinal);
        Assert.Contains("An analog input can be pins 14 to 19 (A0 to A5).", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The servo follows the knob: 0 V, 2.5 V and 5 V on A0 are 0, 90 and 180 degrees, pulses of 1, 1.5 and 2 ms on D9,
    /// 50 times a second, each angle once on the console.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_servo_on_D9_follows_the_knob_on_A0()
    {
        var run = await RunReadmeAsync("nano-servo");

        Assert.Equal("knob 0, servo at 0 degrees\r\nknob 512, servo at 90 degrees\r\nknob 1023, servo at 180 degrees\r\n",
            Encoding.ASCII.GetString(run.Usart0));
        var pulses = run.Pwm.Where(period => period.Pin == "D9").ToList();
        Assert.All(pulses, period => Assert.InRange(period.Hertz, 49.99, 50.01));
        foreach (var (from, to, high) in new[] { (100.0, 400.0, 1000.0), (450.0, 800.0, 1500.0), (850.0, 1200.0, 2000.0) })
        {
            var during = pulses.Where(period => period.Milliseconds > from && period.Milliseconds < to).ToList();
            Assert.NotEmpty(during);
            Assert.All(during, period => Assert.InRange(period.HighMicroseconds, high - 0.1, high + 0.1));
        }
    }

    /// <summary>
    /// The clock: the time from a running DS1307 (the README's run: two seconds before 19:00) on the Nano's clock, then
    /// the date and the time on the LCD each second; and a halted DS1307 set to the date it starts from.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_clock_shows_the_DS1307s_time_on_the_LCD_and_sets_a_halted_one()
    {
        var running = await RunReadmeAsync("nano-lcd-clock");
        var halted = await AvrSimulator.RunAsync(BuiltHex("nano-lcd-clock"), 1500, "--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@halted");

        Assert.Equal("The time from the DS1307: 2026-11-27 18:59:58\r\n", Encoding.ASCII.GetString(running.Usart0));
        // (a blank screen first: the LCD is cleared while the DS1307 is read)
        Assert.Equal(
        [
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |18:59:58        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |18:59:59        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |19:00:00        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |19:00:01        |",
        ], running.After("LCD 0x27: |").Where(line => line != "LCD 0x27: |                |"));
        var seconds = running.Times("LCD 0x27: |1");
        Assert.Equal(4, seconds.Count);
        for (var i = 1; i < seconds.Count; i++)
        {
            Assert.InRange(seconds[i] - seconds[i - 1], 990, 1010);
        }

        Assert.True(halted.ExitCode == 0, halted.ToString());
        Assert.Equal("No DS1307 running: the clock starts at 2026-11-27 18:00:00\r\n", Encoding.ASCII.GetString(halted.Usart0));
        Assert.Equal(["DS1307 0x68 set to 2026-11-27 18:00:00 (Friday, day 6), running"], halted.After("DS1307 0x68 set to"));
        Assert.Contains("LCD 0x27: |18:00:01        |", halted.After("LCD 0x27: "));
    }

    /// <summary>The fade, as the README runs it: the Uno's D9, its pulse grown to the whole period and shrunk back (<see cref="AtmegaPwmFade"/>).</summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_fade_grows_D9s_pulse_to_the_whole_period_and_shrinks_it_back()
    {
        var run = await RunReadmeAsync("nano-pwm-fade");

        Assert.Equal(AtmegaPwmFade.Milliseconds, SimulatorOptions("nano-pwm-fade").Milliseconds);
        AtmegaPwmFade.Check(run);
    }

    /// <summary>The boot count, the README's run twice on one EEPROM file: `boot 1`, then `boot 2`, as the Uno's.</summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_start_ups_in_the_EEPROM()
    {
        var first = await RunReadmeAsync("nano-storage");
        var second = await RunReadmeAsync("nano-storage");

        Assert.Equal("boot 1\r\n", Encoding.ASCII.GetString(first.Usart0));
        Assert.Equal("boot 2\r\n", Encoding.ASCII.GetString(second.Usart0));
        Assert.InRange(first.Time("USART0: boot 1"), 74.3, 76.3);
        Assert.InRange(second.Time("USART0: boot 2"), 44.4, 46.4);
    }

    /// <summary>
    /// The traffic light, its button pressed at 2.5 s (the README's run), for 16 s: over the serial port exactly what the
    /// Pico's traffic lights print, on the LCD what the Uno's shows, its lights and turn display as the Uno's at the same
    /// times, the press ending the green within one 10 ms wait, the LED "L" blinking from the timer event.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_traffic_light_runs_as_the_Unos_on_the_serial_port_the_LCD_the_lights_and_the_display()
    {
        var run = await RunReadmeAsync("nano-traffic-light");
        var pins = run.Pins;

        Assert.Equal(TrafficLightExampleTests.Expected, Encoding.ASCII.GetString(run.Usart0));
        (int Lane, int Turn, string Step)[] screens =
        [
            (1, 8, "green         4s"), (1, 7, "green         3s"), (1, 6, "green         2s"),
            (1, 4, "yellow        1s"), (1, 3, "red           2s"), (1, 2, "red           1s"), (1, 1, "switching       "),
            (2, 8, "green         4s"), (2, 7, "green         3s"), (2, 6, "green         2s"), (2, 5, "green         1s"),
            (2, 4, "yellow        1s"), (2, 3, "red           2s"), (2, 2, "red           1s"), (2, 1, "switching       "),
            (1, 8, "green         4s"), (1, 7, "green         3s"),
        ];
        Assert.Equal(
            [.. screens.SelectMany(screen => new[] { $"LCD 0x27: |Road {screen.Lane}   turn {screen.Turn}s|", $"LCD 0x27: |{screen.Step}|" })],
            run.After("LCD 0x27: "));
        Assert.Empty(run.After("LCD 0x27 busy"));

        (double At, string Light, int Turn)[] expected =
        [
            (500, "A2", 8), (2400, "A2", 6), (2600, "A1", 4), (4000, "A0", 3), (6000, "A0", 1),
            (7000, "A2", 8), (11000, "A1", 4), (13000, "A0", 2), (15000, "A2", 8),
        ];
        foreach (var (at, light, turn) in expected)
        {
            var on = string.Join(' ', new[] { "A0", "A1", "A2" }.Where(pin => IsHigh(pins, pin, at)));
            Assert.Equal((at, light, turn), (at, on, Shown(pins, at)));
        }

        Assert.InRange(pins.First(p => p.Pin == "A2" && p.State == "low" && p.Milliseconds > 1000).Milliseconds, 2500, 2511);
        Assert.Equal("input pull-up", pins.Single(p => p.Pin == "D2").State);
        var heartbeat = pins.Where(p => p.Pin == "D13" && p.State is "high" or "low").Skip(1).ToList();
        Assert.InRange(heartbeat.Count, 30, 32);
        for (var i = 1; i < heartbeat.Count; i++)
        {
            Assert.InRange(heartbeat[i].Milliseconds - heartbeat[i - 1].Milliseconds, 499.95, 500.05);
        }
    }

    /// <summary>
    /// Builds the example as its README says (once) and runs the README's simulator command on the .hex, its EEPROM file
    /// (--eeprom-file) one of the test's own, the same for each run; the run must go on for the whole time and change
    /// only the pins the README's wiring table names, or D13 (the LED "L").
    /// </summary>
    private async Task<AvrSimulatorRun> RunReadmeAsync(string example)
    {
        if (!_dlls.ContainsKey(example))
        {
            await BuildAsync(example);
        }

        var (milliseconds, options) = SimulatorOptions(example);
        if (options.Contains("--eeprom-file"))
        {
            options = AvrExampleRuns.WithEepromFile(options, Path.Combine(_scratch, example + ".eeprom.bin"));
        }

        var run = await AvrSimulator.RunAsync(BuiltHex(example), milliseconds, options);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{milliseconds} ms of simulated time have passed", run.Stopped);
        var changed = run.Pins.Select(p => p.Pin).Concat(run.Pwm.Select(period => period.Pin)).ToHashSet();
        Assert.Subset(ReadmePins(example).Union(["D13"]).ToHashSet(), changed);
        return run;
    }

    /// <summary>
    /// Builds examples/<paramref name="example"/> with dotnet build and chipsharp build -t nano, which must print the
    /// .hex and the line the README gives for its size, a part of the Nano's 30 KB, and for a program that keeps values
    /// (nano-storage) where they are kept, the EEPROM.
    /// </summary>
    private async Task BuildAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        _dlls[example] = dll;

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "nano", "-o", Path.Combine(_scratch, "nano"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(example.EndsWith("-storage", StringComparison.Ordinal) ? 3 : 2, lines.Length);
        Assert.True(lines.Length == 2 || lines[2] == AvrExampleRuns.Eeprom1Kb, lines[^1]);
        Assert.Equal(Path.GetFullPath(BuiltHex(example)), Path.GetFullPath(lines[0]));
        Assert.Matches(@"^flash [1-9]\d?\.\d KB of 30 KB \(\d+\.\d%\), RAM \d{2,3} bytes of 2 KB \(stack 512 bytes reserved\)$", lines[1]);
        Assert.True(Readme(example).Contains($"`{lines[1]}`", StringComparison.Ordinal),
            $"{example}: the README does not give the size the build printed: `{lines[1]}`");
    }

    /// <summary>Where <see cref="BuildAsync"/> puts the example's .hex.</summary>
    private string BuiltHex(string example) =>
        Path.Combine(_scratch, "nano", Path.GetFileNameWithoutExtension(ExampleProjects.Project(example)) + ".hex");

    /// <summary>The example's .dll, as <see cref="BuildAsync"/> built it.</summary>
    private string Dll(string example) => _dlls[example];

    /// <summary>The pin's highs and lows, in a run that went on for the whole time.</summary>
    private static List<AvrPinChange> Levels(AvrSimulatorRun run, string pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low")];

    /// <summary>True when the last high or low of the pin at or before <paramref name="at"/> ms was high.</summary>
    private static bool IsHigh(IReadOnlyList<AvrPinChange> pins, string pin, double at) =>
        pins.LastOrDefault(p => p.Pin == pin && p.Milliseconds <= at && p.State is "high" or "low")?.State == "high";

    /// <summary>The digit the turn display shows at <paramref name="at"/> ms; -1 when it is blank.</summary>
    private static int Shown(IReadOnlyList<AvrPinChange> pins, double at)
    {
        var pattern = Enumerable.Range(0, 7).Where(segment => IsHigh(pins, TurnSegments[segment], at))
            .Aggregate(0, (bits, segment) => bits | 1 << segment);
        if (pattern == 0)
        {
            return -1;
        }

        var digit = Array.IndexOf(Digits, (byte)pattern);
        Assert.True(digit >= 0, $"the turn display shows 0x{pattern:X2} at {at} ms, which is no digit");
        return digit;
    }
}
