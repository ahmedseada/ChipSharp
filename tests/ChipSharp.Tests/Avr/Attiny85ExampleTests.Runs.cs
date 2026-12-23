using System.Globalization;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The ATtiny85's and the Digispark's examples run in the ATtiny85's model (run.mjs --chip attiny85), each built as its
/// README says (dotnet build, then chipsharp build) and run with its README's own command for each of its targets: the
/// blinks toggle their LED (PB4, P1) every half second, the buttons on PB2 toggle the LED through INT0, the serial
/// examples print their count on the console's pin (PB3, P0) at the bit width the runtime times, read with no console
/// error; the knob on PB2 sets PB1's pulse, the LCD shows a count, the 74HC595 the digits, the boot count blinks one more
/// each start-up on one EEPROM file. Each run goes on for the whole time.
/// </summary>
public sealed partial class Attiny85ExampleTests
{
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blinks_toggle_their_LED_every_half_second()
    {
        foreach (var (example, pin) in new[] { ("attiny85-blink", "PB4"), ("digispark-blink", "PB1") })
        {
            var run = await RunReadmeAsync(example);

            var led = Levels(run, pin);
            Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
            Assert.InRange(led[1].Milliseconds, 0, 1); // Pin.Output (off), then the first toggle at once
            for (var i = 2; i < led.Count; i++)
            {
                Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
            }
        }
    }

    /// <summary>The timer event toggles PB1 (the Digispark's LED) every 500 ms, on the chip at 8 MHz and on the Digispark at 16.5 MHz.</summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("attiny85")]
    [InlineData("digispark")]
    public async Task The_timer_blink_toggles_PB1_from_the_timer_event_every_half_second(string target)
    {
        var run = await RunReadmeAsync("attiny85-timer-blink", target);

        var led = Levels(run, "PB1");
        Assert.Equal(["low", "high", "low", "high"], led.Select(p => p.State));
        Assert.InRange(led[0].Milliseconds, 0, 0.1); // Pin.Output (off)
        Assert.InRange(led[1].Milliseconds, 500, 500.2); // the event's first, 500 ms after its start
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.1);
        }
    }

    /// <summary>Each press of the button on PB2 (the README's two, at 200 and 500 ms) toggles PB4 through INT0, PB2's pull-up on.</summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_PB2_toggles_the_LED_through_INT0_with_the_pins_pull_up_on()
    {
        foreach (var (example, led) in new[] { ("attiny85-button", "PB4"), ("digispark-button", "PB1") })
        {
            var run = await RunReadmeAsync(example);

            Assert.Equal("input pull-up", Assert.Single(run.Pins, p => p.Pin == "PB2").State);
            var levels = Levels(run, led);
            Assert.Equal(["low", "high", "low"], levels.Select(p => p.State));
            Assert.InRange(levels[1].Milliseconds, 200, 200.05);
            Assert.InRange(levels[2].Milliseconds, 500, 500.05);
        }
    }

    /// <summary>
    /// The knob on PB2 sets PB1's pulse (the README's run: 0 V, 2.5 V from 400 ms, 5 V from 800 ms): PB1 low at 0 V, half
    /// of each 1024 us period at 2.5 V (976.56 Hz), held high at 5 V; on the chip and on the Digispark alike.
    /// </summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("attiny85")]
    [InlineData("digispark")]
    public async Task The_knob_on_PB2_sets_PB1s_pulse(string target)
    {
        var run = await RunReadmeAsync("attiny85-adc-pwm", target);

        Assert.Equal(["low"], Levels(run, "PB1").Select(p => p.State));
        var pwm = run.Pwm.Where(period => period.Pin == "PB1").ToList();
        Assert.True(pwm.Count > 0, run.ToString());
        Assert.All(pwm, period => Assert.Equal((976.56, 512.0), (period.Hertz, period.HighMicroseconds)));
        Assert.InRange(pwm[0].Milliseconds, 400, 410);
        Assert.InRange(Assert.Single(run.Times("PB1 PWM steady high")), 800, 815);
    }

    /// <summary>
    /// The LCD on the USI's two-wire mode (the README's run: an LCD at 39): its title and a count once a second, each
    /// time a row changes.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_LCD_shows_its_title_and_a_count_each_second()
    {
        var run = await RunReadmeAsync("attiny85-i2c-lcd1602");

        Assert.Equal(["LCD 0x27 backlight on"], run.After("LCD 0x27 backlight"));
        Assert.Equal(
        [
            "LCD 0x27: |Hello, ChipSharp|", "LCD 0x27: |count           |",
            "LCD 0x27: |Hello, ChipSharp|", "LCD 0x27: |count 0         |",
            "LCD 0x27: |Hello, ChipSharp|", "LCD 0x27: |count 1         |",
            "LCD 0x27: |Hello, ChipSharp|", "LCD 0x27: |count 2         |",
            "LCD 0x27: |Hello, ChipSharp|", "LCD 0x27: |count 3         |",
        ], run.After("LCD 0x27: |"));
        var counts = run.Times("LCD 0x27: |count ");
        Assert.InRange(counts[1], 105, 115);
        for (var i = 2; i < counts.Count; i++)
        {
            Assert.InRange(counts[i] - counts[i - 1], 1000, 1005); // a second, and the rows' own time
        }
    }

    /// <summary>
    /// The 74HC595 on the USI's three-wire mode, its latch on PB0 (the README's run; on the Digispark with --console none,
    /// P0 being its console's pin): the fastest clock at or below the 250 kHz asked for, then each digit's segments on the
    /// register's outputs, 0 at once and the next every 500 ms.
    /// </summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("attiny85", "SPI0 mode 0, 222222 Hz")]
    [InlineData("digispark", "SPI0 mode 0, 242647 Hz")]
    public async Task The_shift_register_shows_a_digit_each_half_second(string target, string mode)
    {
        var run = await RunReadmeAsync("attiny85-spi-shift-register", target);

        Assert.Equal([mode], run.After("SPI0 mode"));
        var latched = AvrExampleRuns.Latched(run);
        Assert.Equal([.. AvrExampleRuns.Digits[..4].Select(digit => (int)digit)], latched.Select(latch => latch.Outputs));
        for (var i = 0; i < latched.Count; i++)
        {
            Assert.InRange(latched[i].Milliseconds, 500 * i, 500 * i + 1);
        }
    }

    /// <summary>
    /// The boot count, the README's run twice on one EEPROM file: PB1 blinks once (high 200 ms, after the EEPROM's write),
    /// then twice, 500 ms apart; on the chip and on the Digispark alike.
    /// </summary>
    [AvrSimulatorTheory]
    [RunsLong]
    [InlineData("attiny85")]
    [InlineData("digispark")]
    public async Task The_storage_example_blinks_one_more_each_start_up(string target)
    {
        var first = await RunReadmeAsync("attiny85-storage", target);
        var second = await RunReadmeAsync("attiny85-storage", target);

        var once = Levels(first, "PB1");
        Assert.Equal(["low", "high", "low"], once.Select(p => p.State));
        Assert.InRange(once[1].Milliseconds, 3, 5); // after the EEPROM's write, 3.4 ms
        Assert.InRange(once[2].Milliseconds - once[1].Milliseconds, 199.9, 200.1);
        var twice = Levels(second, "PB1");
        Assert.Equal(["low", "high", "low", "high", "low"], twice.Select(p => p.State));
        Assert.InRange(twice[3].Milliseconds - twice[1].Milliseconds, 499.9, 500.1);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_examples_print_their_count_on_the_consoles_pin()
    {
        var chip = await RunReadmeAsync("attiny85-serial");

        Assert.Equal(["CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00 cycles, 0.6% fast)"],
            chip.After("CONSOLE 1"));
        Assert.Equal(
            ["ChipSharp on an ATtiny85: a count every second", "count 0, 25 C", "count 1, 25 C", "count 2, 25 C"],
            ConsoleLines(chip));
        var counts = chip.Times("CONSOLE: count");
        Assert.InRange(counts[1] - counts[0], 1000, 1005); // a second, and the line's own time

        var digispark = await RunReadmeAsync("digispark-serial");

        Assert.Equal(["CONSOLE 115385 baud, 8N1 on PB0 (bit 8.667 us = 143.00 cycles, 0.2% fast)"],
            digispark.After("CONSOLE 1"));
        var lines = ConsoleLines(digispark);
        Assert.Equal("ChipSharp on a Digispark: a count every second", lines[0]);
        Assert.Equal(["count 0", "count 1", "count 2"], lines.Skip(1).Select(line => line.Split(',')[0]));
        var up = lines.Skip(1).Select(line => int.Parse(line.Split(' ')[^2], CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(up[1] - up[0], 1000, 1005);
        Assert.Equal(["low", "high", "low", "high"], Levels(digispark, "PB1").Select(p => p.State));
    }

    /// <summary>
    /// Builds the example as its README says for <paramref name="target"/> (by default its first) and runs the README's
    /// simulator command for that target on the .hex, which the program's header gives too, its EEPROM file
    /// (--eeprom-file) one of the test's own, the same for each run; the run must go on for the whole time, with no console
    /// error.
    /// </summary>
    private async Task<AvrSimulatorRun> RunReadmeAsync(string example, string? target = null)
    {
        target ??= Targets(example)[0];
        var project = ExampleProjects.Project(example);
        var dll = await DllAsync(example);
        var output = Path.Combine(_scratch, target);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output);
        Assert.True(exitCode == 0, error);
        var hex = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");

        var command = SimulatorCommand(example, target);
        Assert.Contains(command, Program(example), StringComparison.Ordinal);
        var words = Words(command)[3..];
        var ms = Array.IndexOf(words, "--ms");
        Assert.True(ms >= 0, $"{example}: the simulator's command has no --ms");
        var milliseconds = int.Parse(words[ms + 1], CultureInfo.InvariantCulture);
        string[] options = [.. words[..ms], .. words[(ms + 2)..]];
        if (options.Contains("--eeprom-file"))
        {
            options = AvrExampleRuns.WithEepromFile(options, Path.Combine(_scratch, $"{example}-{target}.eeprom.bin"));
        }

        var run = await AvrSimulator.RunAsync(hex, milliseconds, options);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{milliseconds} ms of simulated time have passed", run.Stopped);
        Assert.Empty(run.After("CONSOLE error"));
        return run;
    }

    /// <summary>
    /// The README's simulator command for <paramref name="target"/>: the line of a code block that runs
    /// tools\avr-sim\run.mjs on the .hex that target's build writes (one for each target).
    /// </summary>
    private static string SimulatorCommand(string example, string target)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        return Readme(example).Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith(
            $@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\{target}\{project}.hex --chip attiny85 ",
            StringComparison.Ordinal));
    }

    /// <summary>The lines the console sent.</summary>
    private static List<string> ConsoleLines(AvrSimulatorRun run) =>
        [.. run.After("CONSOLE: ").Select(line => line["CONSOLE: ".Length..])];

    /// <summary>The pin's highs and lows.</summary>
    private static List<AvrPinChange> Levels(AvrSimulatorRun run, string pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low")];

    /// <summary>A command line's words: split at the spaces outside double quotes, the quotes taken away.</summary>
    private static string[] Words(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var (quoted, any) = (false, false);
        foreach (var c in line)
        {
            if (c == '"')
            {
                (quoted, any) = (!quoted, true);
            }
            else if (c == ' ' && !quoted)
            {
                if (any)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }
}
