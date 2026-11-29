using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// ChipSharp.Components' pin, PWM, stepper and GPS parts on the simulated ESP32-C5-DevKitC-1 (chipsim's esp32c5),
/// unchanged from the Pico's and the Uno's but for the pins, with nothing but what chipsim has: a bouncing button and a
/// turning encoder driven on a schedule (--input), polled; a relay, a buzzer, a servo and a motor in the pin log and
/// their PWM (the LEDC) measured; a ULN2003's coils and an A4988's STEP and DIR with their times; and NMEA sentences
/// sent to UART0 (--send) at 9600 baud, the console on the USB Serial/JTAG port.
/// </summary>
public sealed partial class Esp32c5PinPartsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void A_bouncing_button_on_GPIO4_and_an_encoder_on_GPIO8_and_GPIO9_polled_every_200_us()
    {
        var image = Build("C5Inputs", """
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var button = new Button(pin: 4);
            var knob = new Encoder(a: 8, b: 9);
            Pin.Output(10);
            while (Stopwatch.GetTimestamp() < 400_000)
            {
                if (button.Update())
                {
                    Pin.Write(10, button.Down);
                }

                if (knob.Update() != 0)
                {
                    Console.WriteLine(knob.Position);
                }

                Timing.DelayMicroseconds(200);
            }
            """);

        var run = Run(image, 500, [.. PinPartsSimulatorTests.Bounces("GPIO4"), .. PinPartsSimulatorTests.Quadrature("GPIO8", "GPIO9")]);

        Assert.Equal("1\r\n2\r\n3\r\n2\r\n", Text(run));
        var led = Levels(run, "GPIO10");
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 111.8, 112.1);
        Assert.InRange(led[2].Milliseconds, 310.0, 310.3);
    }

    [PicoFact]
    public void A_relay_a_buzzer_a_servo_and_a_motor_switch_and_pulse_as_the_pin_log_and_the_LEDC_show()
    {
        var image = Build("C5Outputs", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var relay = new Relay(23);                    // IN low is on
            var buzzer = new Buzzer(0);
            var arm = new Servo(6);                       // 1500 us
            var motor = new Motor(pwm: 1, in1: 4, in2: 5, standby: 10);
            Timing.DelayMilliseconds(10);
            relay.On();
            buzzer.Tone(Note.A4);
            motor.Speed(60);
            Timing.DelayMilliseconds(50);
            buzzer.Tone(Note.C5);                         // 60 ms
            arm.Angle(180);
            motor.Speed(-60);
            Timing.DelayMilliseconds(50);
            buzzer.Off();                                 // 110 ms
            arm.Stop();
            motor.Brake();
            relay.Off();
            Timing.DelayMilliseconds(50);
            motor.Coast();                                // 160 ms
            Timing.DelayMilliseconds(20);
            """);

        var run = Run(image, 300);

        // the relay's IN: off (high) from the start, on at 10 ms, off at 110 ms (a starting low of Pin.Output's left out)
        var relay = PinPartsSimulatorTests.WithoutStartingLow(Levels(run, "GPIO23"), p => p.Milliseconds, p => p.State,
            output);
        Assert.Equal(["high", "low", "high"], relay.Select(p => p.State));
        Assert.Equal([10, 110], relay.Skip(1).Select(p => Math.Round(p.Milliseconds, 0)));
        Settled(run, "GPIO0", 10, 60, 440, 1136);
        Settled(run, "GPIO0", 60, 110, 523, 956);
        Settled(run, "GPIO6", 0, 60, 50, 1500);
        Settled(run, "GPIO6", 60, 110, 50, 2000);
        Settled(run, "GPIO1", 10, 110, 1000, 600);
        Assert.Contains(Pwm(run, "GPIO1"), line => line is { Text: "steady high", Milliseconds: > 110 and < 115 });
        Assert.Contains(Pwm(run, "GPIO1"), line => line is { Text: "steady low", Milliseconds: > 160 and < 165 });
        Assert.Equal("low", Levels(run, "GPIO0")[^1].State);

        // IN1 (GPIO4), IN2 (GPIO5) at each move; STBY (GPIO10) high from the start
        bool High(string pin, double at) => Levels(run, pin).LastOrDefault(p => p.Milliseconds <= at).State == "high";
        Assert.Equal([(false, false), (true, false), (false, true), (true, true), (false, false)],
            new[] { 5.0, 50, 100, 150, 200 }.Select(at => (High("GPIO4", at), High("GPIO5", at))));
        Assert.True(High("GPIO10", 5));
    }

    [PicoFact]
    public void A_28BYJ_48_and_an_A4988_step_at_their_rates_with_DIR_first()
    {
        var image = Build("C5Steppers", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var motor = new Stepper(in1: 0, in2: 1, in3: 4, in4: 5);
            var axis = new StepDir(step: 6, dir: 8, enable: 9);
            Timing.DelayMilliseconds(10);
            motor.Step(8);                                // 500 a second
            motor.Release();
            axis.Step(10, stepsPerSecond: 1000);
            axis.Step(-5, stepsPerSecond: 1000);
            axis.Enable(false);
            """);

        var run = Run(image, 200);

        string[] coils = ["GPIO0", "GPIO1", "GPIO4", "GPIO5"];
        var steps = PinPartsSimulatorTests.Steps(run.Pins.Where(p => coils.Contains(p.Pin))
            .Select(p => (p.Milliseconds, Array.IndexOf(coils, p.Pin), p.State)));
        Assert.Equal([.. Enumerable.Range(1, 8).Select(step => ChipSharp.Components.Stepper.Coils(step, true)), 0],
            steps.Select(step => step.Coils));
        for (var i = 1; i < steps.Count; i++)
        {
            Assert.InRange(steps[i].Milliseconds - steps[i - 1].Milliseconds, 1.99, 2.03);
        }

        var pulses = PinPartsSimulatorTests.Pulses(Levels(run, "GPIO6").Select(p => (p.Milliseconds, p.State)));
        var dir = Levels(run, "GPIO8");
        Assert.Equal(15, pulses.Count);
        Assert.All(pulses, pulse => Assert.InRange(pulse.High * 1000, 2, 10));
        Assert.Equal(["low", "high", "low"], dir.Select(p => p.State));
        Assert.InRange((pulses[0].Rise - dir[1].Milliseconds) * 1000, 2, 20);
        Assert.InRange((pulses[10].Rise - dir[2].Milliseconds) * 1000, 2, 20);
        for (var i = 1; i < pulses.Count; i++)
        {
            Assert.InRange(pulses[i].Rise - pulses[i - 1].Rise, 0.99, i == 10 ? 1.05 : 1.01);
        }

        Assert.Equal("high", Levels(run, "GPIO9")[^1].State);
    }

    [PicoFact]
    public void The_GPS_parser_reads_sentences_sent_to_UART0_at_9600_baud()
    {
        var image = Build("C5Gps", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 11, rx: 12, baud: 9600);
            var gps = new Gps();
            while (gps.Sentences < 2)
            {
                gps.Update(0);
                Timing.DelayMilliseconds(1);
            }

            Console.WriteLine($"{gps.Fix} {gps.Latitude} {gps.Longitude} {gps.Satellites} {gps.Hdop100}");
            Console.WriteLine($"{gps.Time} {gps.Date} {gps.AltitudeCentimeters} {gps.SpeedKnots100} {gps.BadChecksums}");
            """);

        var run = Run(image, 500, "--send", $"UART0={PinPartsSimulatorTests.Nmea}@50ms");

        Assert.Equal("True -481173000 -115166666 8 90\r\n123519 291126 54540 2 1\r\n", Text(run));
    }

    /// <summary>Builds C# (with ChipSharp.Components) for the board; the image's path.</summary>
    private string Build(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(_scratch, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32c5-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            UseCache = false,
        }).OutputPath;
    }

    private static SimulationResult Run(string image, double milliseconds, params string[] options)
    {
        var run = Simulation.Run(SimulationOptions.Parse("esp32c5",
            [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options]));
        Assert.True(run.ExitCode == 0, run.ToString());
        return run;
    }

    private static string Text(SimulationResult run) => Encoding.UTF8.GetString(run.SerialOf("USB"));

    /// <summary>A pin's changes of level (not its "input ..." states).</summary>
    private static List<(double Milliseconds, string State)> Levels(SimulationResult run, string pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low").Select(p => (p.Milliseconds, p.State))];

    /// <summary>The PWM lines chipsim printed for <paramref name="pin"/>.</summary>
    private static List<(double Milliseconds, string Text, double? Hertz, double? High)> Pwm(SimulationResult run, string pin) =>
    [
        .. run.Lines.Select(line => PwmLine().Match(line)).Where(match => match.Success && match.Groups[2].Value == pin)
            .Select(match =>
            {
                var period = PwmPeriod().Match(match.Groups[3].Value);
                return (double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[3].Value,
                    period.Success ? double.Parse(period.Groups[1].Value, CultureInfo.InvariantCulture) : (double?)null,
                    period.Success ? double.Parse(period.Groups[2].Value, CultureInfo.InvariantCulture) : (double?)null);
            }),
    ];

    /// <summary>The PWM of <paramref name="pin"/> measured last between the two times is that frequency and high time.</summary>
    private static void Settled(SimulationResult run, string pin, double from, double to, double hertz, double high)
    {
        var there = Pwm(run, pin).Where(line => line.Milliseconds >= from && line.Milliseconds < to && line.Hertz is not null).ToList();
        Assert.True(there.Count > 0, $"no {pin} PWM from {from} to {to} ms: {string.Join("; ", Pwm(run, pin))}");
        Assert.InRange(there[^1].Hertz!.Value, hertz * 0.997, hertz * 1.003);   // the nearest the LEDC makes (523.75 Hz for 523)
        Assert.InRange(there[^1].High!.Value, high - Math.Max(1, high * 0.003), high + Math.Max(1, high * 0.003));
    }

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (GPIO\d+) PWM (.+)$")]
    private static partial Regex PwmLine();

    [GeneratedRegex(@"^([0-9.]+) Hz, duty [0-9.]+% \(([0-9.]+) us high\)$")]
    private static partial Regex PwmPeriod();
}
