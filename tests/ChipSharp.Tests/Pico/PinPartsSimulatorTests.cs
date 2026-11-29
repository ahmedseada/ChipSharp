using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' pin, PWM, stepper and GPS parts on the simulated Pico (rp2040js), with nothing but what
/// tools/rp2040-sim has: pins driven on a schedule (--input) for a bouncing button and a turning encoder (the encoder
/// from the program's pin event, kept in a static field the handler alone uses), the pin log with its times for a
/// relay, a ULN2003's coils and an A4988's STEP and DIR, the PWM measured on its pin for a buzzer, two servos and a
/// motor's speed, and NMEA sentences sent to UART1 (--send) for the GPS parser.
/// </summary>
public sealed partial class PinPartsSimulatorTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task A_bouncing_button_on_GPIO_2_is_pressed_once_10_ms_after_its_last_bounce_and_released_once()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var button = new Button(pin: 2);              // to GND, the pull-up on
            Pin.Output(25);
            var presses = 0;
            var releases = 0;
            while (presses + releases < 2)
            {
                if (button.Update())
                {
                    Pin.Write(25, button.Down);
                    if (button.Pressed) presses++;
                    if (button.Released) releases++;
                }

                Timing.DelayMicroseconds(100);
            }

            System.Console.WriteLine($"{presses} pressed, {releases} released, down {button.Down}");
            """, "PicoButton");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, Bounces("2"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["1 pressed, 1 released, down False"], Uart0(run));
        var led = Levels(run, 25);
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 111.8, 112.0);     // 10 ms after the last bounce, at 101.8 ms
        Assert.InRange(led[2].Milliseconds, 310.0, 310.2);
        Assert.Contains(run.Pins, p => p is { Pin: 2, State: "input pull-up" });
    }

    [SimulatorFact]
    public async Task An_encoder_on_GPIO_4_and_5_counts_three_detents_clockwise_and_one_back_from_the_pin_event()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            partial class Program
            {
                static Encoder knob = new Encoder(a: 4, b: 5);   // made before Main, used by the handler alone
                static volatile int position;
                static volatile int events;

                static void Main()
                {
                    Pin.Watch(4);
                    Pin.Watch(5);
                    var shown = 0;
                    while (Millis.Now() < 200)
                    {
                        if (position != shown)
                        {
                            shown = position;
                            System.Console.WriteLine(shown);
                        }
                    }

                    System.Console.WriteLine($"{events} changes");
                }

                [Interrupt(Event.Pin)]
                static void Turned()
                {
                    events++;
                    position += knob.Update();
                }
            }

            static class Millis
            {
                public static long Now() => System.Diagnostics.Stopwatch.GetTimestamp() / 1000;
            }
            """, "PicoEncoder");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 300, Quadrature("4", "5"));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["1", "2", "3", "2", "16 changes"], Uart0(run));
    }

    [SimulatorFact]
    public async Task A_relay_starts_off_and_switches_at_the_times_the_program_says_active_low_and_active_high()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var low = new Relay(6);                       // IN low is on
            var high = new Relay(7, activeLow: false);
            Timing.DelayMilliseconds(10);
            low.On();
            high.On();
            Timing.DelayMilliseconds(10);
            low.Off();
            high.Set(false);
            Timing.DelayMilliseconds(10);
            low.Toggle();
            high.Toggle();
            Timing.DelayMilliseconds(10);
            low.Set(false);
            high.Off();
            System.Console.WriteLine($"{low.IsOn} {high.IsOn}");
            """, "PicoRelay");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 100);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["False False"], Uart0(run));
        // the off level from the start: a runtime whose Pin.Output starts the pin low shows that low for a call's time
        // first (a few microseconds), one that keeps the level written before it does not
        var low = WithoutStartingLow(Levels(run, 6), output);
        var high = Levels(run, 7);
        Assert.Equal(["high", "low", "high", "low", "high"], low.Select(p => p.State));
        Assert.Equal(["low", "high", "low", "high", "low"], high.Select(p => p.State));
        Assert.InRange(low[0].Milliseconds, 0, 5);
        Assert.Equal([10, 20, 30, 40], low.Skip(1).Select(p => Math.Round(p.Milliseconds)));
        Assert.Equal([10, 20, 30, 40], high.Skip(1).Select(p => Math.Round(p.Milliseconds)));
    }

    [SimulatorFact]
    public async Task A_buzzer_on_GPIO_15_plays_440_Hz_then_523_Hz_high_half_of_each_period_and_is_low_when_off()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var buzzer = new Buzzer(pin: 15);
            buzzer.Tone(Note.A4);
            Timing.DelayMilliseconds(50);
            buzzer.Tone(Note.A4);                         // the same: it goes on as it was
            Timing.DelayMilliseconds(50);
            buzzer.Play(Note.C5, 100);
            Timing.DelayMilliseconds(50);
            buzzer.Play(Note.Rest, 20);
            buzzer.Tone(2000);
            Timing.DelayMilliseconds(30);
            buzzer.Off();
            Timing.DelayMilliseconds(30);
            """, "PicoBuzzer");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 400);

        Assert.True(run.ExitCode == 0, run.ToString());
        var pwm = Pwm(run, "GPIO15");
        Measured(pwm, 0, 100, 440, 1136);
        Measured(pwm, 100, 200, 523, 956);
        Measured(pwm, 270, 300, 2000, 250);
        Assert.Single(pwm, line => line.Hertz is { } hertz && Math.Abs(hertz - 440) < 1);   // one tone, not restarted
        var pin = Levels(run, 15);
        Assert.Contains(pin, p => p is { State: "low" } && p.Milliseconds is > 200 and < 201);
        Assert.Equal("low", pin[^1].State);
        Assert.InRange(pin[^1].Milliseconds, 300, 301);
    }

    [SimulatorFact]
    public async Task Two_servos_on_one_PWM_slice_make_50_Hz_pulses_of_their_angles_until_stopped()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var arm = new Servo(pin: 22);                 // 1000 to 2000 us: in the middle, 1500
            var wide = new Servo(23, minMicroseconds: 544, maxMicroseconds: 2400);
            Timing.DelayMilliseconds(100);
            arm.Angle(0);
            wide.Angle(90);
            Timing.DelayMilliseconds(100);
            arm.Angle(180);
            wide.Angle(-30);
            Timing.DelayMilliseconds(100);
            arm.Pulse(5000);                              // beyond its end: 2000
            wide.Pulse(1500);
            Timing.DelayMilliseconds(100);
            arm.Stop();
            wide.Stop();
            Timing.DelayMilliseconds(50);
            arm.Angle(90);                                // the pulses again
            Timing.DelayMilliseconds(100);
            """, "PicoServo");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 700);

        Assert.True(run.ExitCode == 0, run.ToString());
        var arm = Pwm(run, "GPIO22");
        var wide = Pwm(run, "GPIO23");
        Measured(arm, 0, 100, 50, 1500);
        Measured(arm, 100, 200, 50, 1000);
        Measured(arm, 200, 300, 50, 2000);
        Measured(arm, 450, 550, 50, 1500);
        Measured(wide, 0, 100, 50, 1472);
        Assert.DoesNotContain(wide, line => line.Milliseconds is > 100 and < 200);   // 90 degrees is its middle: as it was
        Measured(wide, 200, 300, 50, 544);
        Measured(wide, 300, 400, 50, 1500);
        Assert.DoesNotContain(arm, line => line is { Milliseconds: > 300 and < 400, HighMicroseconds: not 2000 });
        Assert.Contains(run.Pins, p => p is { Pin: 22, State: "input pull-down" } && p.Milliseconds is > 400 and < 401);
    }

    [SimulatorFact]
    public async Task A_motor_runs_at_1000_Hz_and_60_percent_forward_and_back_brakes_and_coasts_as_its_inputs_show()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var motor = new Motor(pwm: 16, in1: 17, in2: 18, standby: 19);
            Timing.DelayMilliseconds(20);
            motor.Speed(60);
            Timing.DelayMilliseconds(50);
            motor.Speed(-60);
            Timing.DelayMilliseconds(50);
            motor.Brake();
            Timing.DelayMilliseconds(50);
            motor.Coast();
            Timing.DelayMilliseconds(50);
            motor.Speed(100);
            Timing.DelayMilliseconds(50);
            """, "PicoMotor");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 400);

        Assert.True(run.ExitCode == 0, run.ToString());
        var pwm = Pwm(run, "GPIO16");
        Measured(pwm, 20, 70, 1000, 600);
        Assert.DoesNotContain(pwm, line => line.Milliseconds is > 71 and < 120);   // backward: the same duty cycle
        Assert.Contains(pwm, line => line is { Text: "steady high", Milliseconds: > 120 and < 125 });
        Assert.Contains(pwm, line => line is { Text: "steady low", Milliseconds: > 170 and < 175 });
        Assert.Contains(pwm, line => line is { Text: "steady high", Milliseconds: > 220 and < 225 });

        // IN1, IN2 at each move; STBY high from the start
        Assert.Equal([(false, false), (true, false), (false, true), (true, true), (false, false), (true, false)],
            new[] { 10, 50, 100, 150, 200, 250 }.Select(at => (High(run, 17, at), High(run, 18, at))));
        Assert.Equal("high", Levels(run, 19)[^1].State);
        Assert.True(High(run, 19, 1));
    }

    [SimulatorFact]
    public async Task A_28BYJ_48_takes_its_8_half_steps_2_ms_apart_back_again_and_then_its_coils_are_off()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var motor = new Stepper(in1: 8, in2: 9, in3: 10, in4: 11);
            Timing.DelayMilliseconds(10);
            motor.Step(8);                                // 500 a second
            motor.Step(-4, stepsPerSecond: 1000);
            motor.Release();
            Timing.DelayMilliseconds(5);
            motor.Move(3, 250);
            while (motor.Update())
            {
            }

            System.Console.WriteLine(motor.Position);
            Timing.DelayMilliseconds(1);                  // Update does not wait the last interval
            motor.Release();
            """, "PicoStepper");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["7"], Uart0(run));
        var steps = Coils(run, [8, 9, 10, 11]);
        int[] half = [.. Enumerable.Range(1, 8).Select(step => Stepper.Coils(step, true))];
        int[] back = [.. Enumerable.Range(4, 4).Reverse().Select(step => Stepper.Coils(step, true))];
        int[] again = [.. Enumerable.Range(5, 3).Select(step => Stepper.Coils(step, true))];
        Assert.Equal([.. half, .. back, 0, .. again, 0], steps.Select(step => step.Coils));
        for (var i = 1; i < 8; i++)
        {
            Assert.InRange(steps[i].Milliseconds - steps[i - 1].Milliseconds, 1.99, 2.05);
        }

        for (var i = 8; i < 12; i++)
        {
            Assert.InRange(steps[i].Milliseconds - steps[i - 1].Milliseconds, i == 8 ? 1.99 : 0.99, i == 8 ? 2.05 : 1.05);
        }

        Assert.InRange(steps[12].Milliseconds - steps[11].Milliseconds, 0.99, 1.05);   // the last interval, then off
        Assert.InRange(steps[14].Milliseconds - steps[13].Milliseconds, 3.99, 4.05);
        Assert.InRange(steps[15].Milliseconds - steps[14].Milliseconds, 3.99, 4.05);
        Assert.InRange(steps[0].Milliseconds, 10, 10.1);
    }

    [SimulatorFact]
    public async Task An_A4988_sees_DIR_first_then_10_pulses_1_ms_apart_each_2_us_high_and_a_ramped_move_speeding_up_and_down()
    {
        var program = Build("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var axis = new StepDir(step: 12, dir: 13, enable: 14);
            Timing.DelayMilliseconds(10);
            axis.Step(10, stepsPerSecond: 1000);
            axis.Step(-5, stepsPerSecond: 1000);
            Timing.DelayMilliseconds(10);
            axis.Step(80, stepsPerSecond: 4000, acceleration: 40000);
            axis.Enable(false);
            System.Console.WriteLine(axis.Position);
            """, "PicoStepDir");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["85"], Uart0(run));
        var pulses = Pulses(run.Pins.Where(p => p.Pin == 12).Select(p => (p.Milliseconds, p.State)));
        var dir = Levels(run, 13);
        Assert.Equal(95, pulses.Count);
        Assert.All(pulses, pulse => Assert.InRange(pulse.High * 1000, 2, 10));

        // DIR high at least 2 us before the first rise, low before the 11th; 1 ms apart
        Assert.Equal(["low", "high", "low", "high"], dir.Select(p => p.State));
        Assert.InRange((pulses[0].Rise - dir[1].Milliseconds) * 1000, 2, 20);
        Assert.InRange((pulses[10].Rise - dir[2].Milliseconds) * 1000, 2, 20);
        Assert.True(dir[3].Milliseconds < pulses[15].Rise);
        for (var i = 1; i < 15; i++)
        {
            Assert.InRange(pulses[i].Rise - pulses[i - 1].Rise, i == 10 ? 0.99 : 0.998, i == 10 ? 1.1 : 1.003);
        }

        // the ramp: 40000 steps/s/s from c0 = 4.78 ms down to 0.25 ms (4000 a second) in 200 steps would be needed:
        // 80 steps turn round half way, as fast in the middle and as slow at the ends
        var gaps = Enumerable.Range(16, 79).Select(i => pulses[i].Rise - pulses[i - 1].Rise).ToList();
        output.WriteLine(string.Join(" ", gaps.Select(gap => gap.ToString("F3", CultureInfo.InvariantCulture))));
        Assert.InRange(gaps[0], 4.7, 4.85);
        Assert.InRange(gaps.IndexOf(gaps.Min()), 37, 41);
        Assert.InRange(gaps[^1], gaps[0] * 0.95, gaps[0] * 1.1);
        Assert.Equal("high", run.Pins.Last(p => p.Pin == 14).State);
    }

    [SimulatorFact]
    public async Task The_GPS_parser_reads_an_RMC_and_a_GGA_sent_to_UART1_at_9600_baud()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 4, rx: 5, baud: 9600);
            var gps = new Gps();
            while (gps.Sentences < 2)
            {
                gps.Update(1);
                Timing.DelayMilliseconds(1);
            }

            Console.WriteLine($"{gps.Fix} {gps.Latitude} {gps.Longitude} {gps.Satellites} {gps.Hdop100}");
            Console.WriteLine($"{gps.Time} {gps.Date} {gps.AltitudeCentimeters} {gps.SpeedKnots100} {gps.BadChecksums}");
            """, "PicoGps");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--send", $@"1={Nmea}@50ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["True -481173000 -115166666 8 90", "123519 291126 54540 2 1"], Uart0(run));
    }

    /// <summary>
    /// What the simulated receiver sends: a GSV with a wrong checksum, then an RMC (a GN talker) and a GGA (south and
    /// west), as --send writes them.
    /// </summary>
    internal const string Nmea = @"$GPGSV,1,1,00*78\r\n" +
        @"$GNRMC,123519.00,A,4807.03800,N,01131.00000,E,0.022,,291126,,,A*6E\r\n" +
        @"$GPGGA,123519.00,4807.03800,S,01131.00000,W,1,08,0.9,545.4,M,46.9,M,,*66\r\n";

    /// <summary>The --input schedule of a button pressed at 100 ms, bouncing until 101.8 ms, let go at 300 ms.</summary>
    internal static string[] Bounces(string pin) =>
    [
        "--input", $"{pin}=low@100ms", "--input", $"{pin}=high@100.4ms", "--input", $"{pin}=low@100.9ms",
        "--input", $"{pin}=high@101.3ms", "--input", $"{pin}=low@101.8ms", "--input", $"{pin}=high@300ms",
    ];

    /// <summary>
    /// The --input schedule of an encoder turned three detents clockwise (A falls first), from 100 ms on, 10 ms a
    /// detent and 1 ms a change, then one back.
    /// </summary>
    internal static string[] Quadrature(string a, string b)
    {
        var inputs = new List<string>();
        void Change(string pin, string level, int at) => inputs.AddRange(["--input", $"{pin}={level}@{at}ms"]);
        for (var detent = 0; detent < 4; detent++)
        {
            var (first, second) = detent < 3 ? (a, b) : (b, a);
            var at = 100 + 10 * detent;
            Change(first, "low", at);
            Change(second, "low", at + 1);
            Change(first, "high", at + 2);
            Change(second, "high", at + 3);
        }

        return [.. inputs];
    }

    /// <summary>Builds <paramref name="source"/> for the Pico with ChipSharp.Components.</summary>
    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, Path.Combine(_scratch, name), PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

    private static List<string> Uart0(SimulatorRun run) =>
    [
        .. run.Output.Split('\n').Select(line => UartLine().Match(line.TrimEnd('\r'))).Where(match => match.Success)
            .Select(match => match.Groups[1].Value),
    ];

    /// <summary>
    /// A pin's levels without a low at the start that lasts under 50 us before it goes high: Pin.Output's starting low
    /// before an active-low part's first write, on a runtime that starts an output low.
    /// </summary>
    internal static List<T> WithoutStartingLow<T>(List<T> levels, Func<T, double> milliseconds, Func<T, string> state, ITestOutputHelper output)
    {
        if (levels.Count > 1 && state(levels[0]) == "low" && state(levels[1]) == "high" &&
            milliseconds(levels[1]) - milliseconds(levels[0]) < 0.05)
        {
            output.WriteLine($"low for {(milliseconds(levels[1]) - milliseconds(levels[0])) * 1000:F2} us at the start");
            return levels[1..];
        }

        return levels;
    }

    private static List<PinChange> WithoutStartingLow(List<PinChange> levels, ITestOutputHelper output) =>
        WithoutStartingLow(levels, p => p.Milliseconds, p => p.State, output);

    /// <summary>GPIO <paramref name="pin"/>'s changes of level in the pin log (not the pad's "input ..." states).</summary>
    private static List<PinChange> Levels(SimulatorRun run, int pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low")];

    /// <summary>Whether GPIO <paramref name="pin"/> is high at <paramref name="at"/> ms, by the pin log.</summary>
    private static bool High(SimulatorRun run, int pin, double at) =>
        run.Pins.LastOrDefault(p => p.Pin == pin && p.Milliseconds <= at && p.State is "high" or "low")?.State == "high";

    /// <summary>The coils on (bit 0 for the first pin) after each change of <paramref name="pins"/>, with when.</summary>
    private static List<(double Milliseconds, int Coils)> Coils(SimulatorRun run, int[] pins)
    {
        return Steps(run.Pins.Where(p => pins.Contains(p.Pin)).Select(p => (p.Milliseconds, Array.IndexOf(pins, p.Pin), p.State)));
    }

    /// <summary>
    /// The coils on after each step, from the changes of the pins (by their index, bit 0 for the first): the changes
    /// less than 50 us after the first of a step are that step's; Pin.Output's lows at the start are none.
    /// </summary>
    internal static List<(double Milliseconds, int Coils)> Steps(IEnumerable<(double Milliseconds, int Index, string State)> changes)
    {
        var steps = new List<(double Milliseconds, int Coils)>();
        var levels = 0;
        double? start = null;
        foreach (var (milliseconds, index, state) in changes.Where(change => change.State is "high" or "low"))
        {
            levels = state == "high" ? levels | 1 << index : levels & ~(1 << index);
            if (start is { } first && milliseconds - first < 0.05)
            {
                steps[^1] = (first, levels);
                continue;
            }

            if (steps.Count == 0 && levels == 0)
            {
                continue;
            }

            start = milliseconds;
            steps.Add((milliseconds, levels));
        }

        return steps;
    }

    /// <summary>The pulses in a pin's log: when each rose and how long it was high, in milliseconds.</summary>
    internal static List<(double Rise, double High)> Pulses(IEnumerable<(double Milliseconds, string State)> changes)
    {
        var pulses = new List<(double Rise, double High)>();
        double? rise = null;
        foreach (var (milliseconds, state) in changes)
        {
            if (state == "high")
            {
                rise = milliseconds;
            }
            else if (state == "low" && rise is { } start)
            {
                pulses.Add((start, milliseconds - start));
                rise = null;
            }
        }

        return pulses;
    }

    /// <summary>The PWM lines run.mjs printed for <paramref name="pin"/>.</summary>
    private static List<PwmLine> Pwm(SimulatorRun run, string pin) =>
    [
        .. run.Output.Split('\n').Select(line => PwmLinePattern().Match(line.TrimEnd('\r')))
            .Where(match => match.Success && match.Groups[2].Value == pin)
            .Select(match =>
            {
                var period = PwmPeriod().Match(match.Groups[3].Value);
                double? Number(int group) => period.Success
                    ? double.Parse(period.Groups[group].Value, CultureInfo.InvariantCulture)
                    : null;
                return new PwmLine(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[3].Value,
                    Number(1), Number(2), Number(3));
            }),
    ];

    /// <summary>
    /// The PWM measured between <paramref name="from"/> and <paramref name="to"/> ms settles at <paramref name="hertz"/>
    /// (within 0.1%) and <paramref name="high"/> us high (within 1 us): its last period there, and all but the first
    /// (the one a change of frequency cuts across).
    /// </summary>
    private static void Measured(List<PwmLine> lines, double from, double to, double hertz, double high)
    {
        var there = lines.Where(line => line.Milliseconds >= from && line.Milliseconds < to && line.Hertz is not null).ToList();
        Assert.True(there.Count > 0, $"no PWM measured from {from} to {to} ms: {string.Join("; ", lines)}");
        Assert.All(there.Count > 1 ? there.Skip(1) : there, line =>
        {
            Assert.InRange(line.Hertz!.Value, hertz * 0.999, hertz * 1.001);
            Assert.InRange(line.HighMicroseconds!.Value, high - 1, high + 1);
        });
    }

    private sealed record PwmLine(double Milliseconds, string Text, double? Hertz, double? Duty, double? HighMicroseconds);

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] UART0: (.*)$")]
    private static partial Regex UartLine();

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (GPIO\d+) PWM (.+)$")]
    private static partial Regex PwmLinePattern();

    [GeneratedRegex(@"^([0-9.]+) Hz, duty ([0-9.]+)% \(([0-9.]+) us high\)$")]
    private static partial Regex PwmPeriod();
}
