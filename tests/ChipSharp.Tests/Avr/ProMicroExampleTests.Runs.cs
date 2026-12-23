using System.Globalization;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Pro Micro's examples run in the ATmega32U4 simulator, each built as its README says (dotnet build, then
/// chipsharp build -t promicro) and run with its README's own command, which the program's header gives too: the blinks
/// toggle the RX LED (D17, PB0), the button on D2 toggles it through INT1, the serial example answers over the USB
/// console, the knob on A0 sets D9's pulse, the LCD clock shows the DS1307's time, the 74HC595 shows the digits, the boot
/// count counts on one EEPROM file. Each run goes on for the whole time with no USB error, the PC having enumerated the
/// board.
/// </summary>
public sealed partial class ProMicroExampleTests
{
    /// <summary>The .hex of each example built, by the example's folder.</summary>
    private readonly Dictionary<string, string> _hexes = [];

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_blink_toggles_the_RX_LED_on_PB0_every_half_second()
    {
        var run = await RunReadmeAsync("promicro-blink");

        var led = Levels(run, "D17");
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 0, 2); // Pin.Output (the LED lit), then the first toggle at once
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 500, 500.1);
        }
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_button_on_D2_toggles_the_RX_LED_through_INT1_with_the_pins_pull_up_on()
    {
        var run = await RunReadmeAsync("promicro-button");

        Assert.Equal("input pull-up", Assert.Single(run.Pins, p => p.Pin == "D2").State);
        var led = Levels(run, "D17");
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 200, 200.05);
        Assert.InRange(led[2].Milliseconds, 500, 500.05);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_serial_example_answers_its_commands_over_the_USB_console()
    {
        var run = await RunReadmeAsync("promicro-serial");

        Assert.Equal(
            ["", "ChipSharp on a Pro Micro. Commands: on, off, status", "> on", "LED on", "> status", "LED on, 2 commands"],
            ProMicroSimulatorTests.ConsoleLines(run));
        var lit = Assert.Single(Levels(run, "D17"), p => p.State == "low" && p.Milliseconds > 100);
        Assert.InRange(lit.Milliseconds, 400, 402);
        Assert.Empty(run.Usart0); // USART1 is not the console
    }

    /// <summary>
    /// The RX LED (D17) from the timer event, every 500 ms from the event's start; Main does nothing.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_timer_blink_toggles_the_RX_LED_from_the_timer_event_every_half_second()
    {
        var run = await RunReadmeAsync("promicro-timer-blink");

        var led = Levels(run, "D17");
        Assert.Equal(["low", "high", "low", "high"], led.Select(p => p.State));
        Assert.InRange(led[0].Milliseconds, 0, 2); // Pin.Output: the LED lit
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds, 500 * i + 1, 500 * i + 1.2); // the event's start, after the USB's set-up
        }
    }

    /// <summary>
    /// The knob on A0 sets the LED's brightness on D9 (the README's run: 0 V, 2.5 V from 400 ms, 5 V from 800 ms): no
    /// pulse at 0 V (its line comes before the PC opens the port, and is dropped), then half of each 1000 us period, then
    /// D9 held high; each change on the USB console.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_knob_on_A0_sets_the_LEDs_pulse_on_D9_and_says_it_on_the_USB_console()
    {
        var run = await RunReadmeAsync("promicro-adc-pwm");

        Assert.Equal(["knob 2.500 V, LED 50%", "knob 4.995 V, LED 100%"], ProMicroSimulatorTests.ConsoleLines(run));
        var d9 = run.Pwm.Where(period => period.Pin == "D9").ToList();
        Assert.True(d9.Count > 0, run.ToString());
        Assert.All(d9, period => Assert.InRange(period.Milliseconds, 400, 820)); // the knob is read every 50 ms or so
        Assert.All(d9, period => Assert.InRange(period.Hertz, 999.9, 1000.1));
        Assert.All(d9, period => Assert.InRange(period.HighMicroseconds, 499.8, 500.2));
        Assert.InRange(d9[0].Milliseconds, 400, 410);
        Assert.InRange(Assert.Single(run.Times("D9 PWM steady high")), 800, 820);
    }

    /// <summary>
    /// The LCD clock (the README's run: an LCD at 39 and a DS1307 two seconds before 19:00): the date and the time on the
    /// LCD, each second when it starts; the console's line comes before the PC opens the port, so none on USB.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_LCD_clock_shows_the_DS1307s_time_each_second()
    {
        var run = await RunReadmeAsync("promicro-lcd-clock");

        Assert.Equal(
        [
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |18:59:58        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |18:59:59        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |19:00:00        |",
            "LCD 0x27: |Fri 27 Nov 2026 |", "LCD 0x27: |19:00:01        |",
        ], run.After("LCD 0x27: |").Where(line => line != "LCD 0x27: |                |"));
        var seconds = run.Times("LCD 0x27: |1");
        Assert.Equal(4, seconds.Count);
        for (var i = 1; i < seconds.Count; i++)
        {
            Assert.InRange(seconds[i] - seconds[i - 1], 990, 1010);
        }

        Assert.Empty(ProMicroSimulatorTests.ConsoleLines(run));
    }

    /// <summary>
    /// The 74HC595 on SPI0, its latch on D10 (the README's run): SPI0 at 1 MHz in mode 0, then each digit's segments on
    /// the register's outputs, 0 at once and the next every 500 ms, each said on the USB console (digit 0 before the PC
    /// opens the port).
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_shift_register_shows_a_digit_each_half_second()
    {
        var run = await RunReadmeAsync("promicro-spi-shift-register");

        Assert.Equal(["SPI0 mode 0, 1000000 Hz"], run.After("SPI0 mode"));
        var latched = AvrExampleRuns.Latched(run);
        Assert.Equal([.. AvrExampleRuns.Digits[..4].Select(digit => (int)digit)], latched.Select(latch => latch.Outputs));
        for (var i = 0; i < latched.Count; i++)
        {
            Assert.InRange(latched[i].Milliseconds, 500 * i + 1, 500 * i + 2);
        }

        Assert.Equal(["digit 1", "digit 2", "digit 3"], ProMicroSimulatorTests.ConsoleLines(run));
    }

    /// <summary>
    /// The boot count, the README's run twice on one EEPROM file: `boot 1` once a second on the USB console (the first
    /// at 1076 ms, after the PC opens the port), then `boot 2`.
    /// </summary>
    [AvrSimulatorFact]
    [RunsLong]
    public async Task The_storage_example_counts_its_start_ups_in_the_EEPROM()
    {
        var first = await RunReadmeAsync("promicro-storage");
        var second = await RunReadmeAsync("promicro-storage");

        Assert.Equal(["boot 1", "boot 1"], ProMicroSimulatorTests.ConsoleLines(first));
        Assert.Equal(["boot 2", "boot 2"], ProMicroSimulatorTests.ConsoleLines(second));
        var times = first.Times("USB: boot 1");
        Assert.InRange(times[0], 1000, 1100);
        Assert.InRange(times[1] - times[0], 999, 1001);
    }

    /// <summary>
    /// Builds the example as its README says (once) and runs the README's simulator command on the .hex, its EEPROM file
    /// (--eeprom-file) one of the test's own, the same for each run; the run must go on for the whole time, with the
    /// board enumerated and no USB error.
    /// </summary>
    private async Task<AvrSimulatorRun> RunReadmeAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        if (!_hexes.TryGetValue(example, out var hex))
        {
            var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(_scratch, example));
            var output = Path.Combine(_scratch, "promicro");
            var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "promicro", "-o", output);
            Assert.True(exitCode == 0, error);
            hex = _hexes[example] = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");
        }

        var command = SimulatorCommand(example);
        Assert.Contains(command, Program(example), StringComparison.Ordinal);
        var words = Words(command)[3..];
        var ms = Array.IndexOf(words, "--ms");
        Assert.True(ms >= 0, $"{example}: the simulator's command has no --ms");
        var milliseconds = int.Parse(words[ms + 1], CultureInfo.InvariantCulture);
        string[] options = [.. words[..ms], .. words[(ms + 2)..]];
        if (options.Contains("--eeprom-file"))
        {
            options = AvrExampleRuns.WithEepromFile(options, Path.Combine(_scratch, example + ".eeprom.bin"));
        }

        var run = await AvrSimulator.RunAsync(hex, milliseconds, options);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith($"{milliseconds} ms of simulated time have passed", run.Stopped);
        Assert.Contains("USB SET_CONFIGURATION 1", run.After("USB SET_CONFIGURATION"));
        Assert.Empty(run.After("USB error"));
        return run;
    }

    /// <summary>The README's simulator command: the line of a code block that runs tools\avr-sim\run.mjs on the .hex.</summary>
    private static string SimulatorCommand(string example)
    {
        var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
        return Readme(example).Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith(
            $@"node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\{project}.hex --chip atmega32u4 ", StringComparison.Ordinal));
    }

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
