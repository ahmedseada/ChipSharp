using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' pin, PWM, stepper and GPS parts on the simulated Uno (avr8js), unchanged from the Pico's but
/// for the pins, with nothing but what tools/avr-sim has: a bouncing button and a turning encoder driven on a
/// schedule (--input), polled; a relay, a buzzer, a servo and a motor on pin 9 (Timer1's exact PWM) and a motor on
/// pin 5 (Timer0's 977 Hz) in the pin log and the PWM measured; a ULN2003's coils and an A4988's STEP and DIR with
/// their times; and NMEA sentences sent to the one serial port (--send) at 9600 baud, which the console shares.
/// </summary>
public sealed class UnoPinPartsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task A_bouncing_button_on_D2_and_an_encoder_on_D3_and_D4_polled_every_200_us()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoInputs", """
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            var button = new Button(pin: 2);
            var knob = new Encoder(a: 3, b: 4);
            Pin.Output(13);
            while (Stopwatch.GetTimestamp() < 400_000)
            {
                if (button.Update())
                {
                    Pin.Write(13, button.Down);
                }

                if (knob.Update() != 0)
                {
                    Say.Number(knob.Position);
                    Say.Line();
                }

                Timing.DelayMicroseconds(200);
            }
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500,
            [.. PinPartsSimulatorTests.Bounces("D2"), .. PinPartsSimulatorTests.Quadrature("D3", "D4")]);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("1\n2\n3\n2\n", Encoding.ASCII.GetString(run.Usart0));
        var led = run.Pins.Where(p => p.Pin == "D13").ToList();
        Assert.Equal(["low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 111.8, 112.2);
        Assert.InRange(led[2].Milliseconds, 310.0, 310.4);
    }

    [AvrSimulatorFact]
    public async Task A_relay_a_buzzer_a_servo_and_motors_switch_and_pulse_as_the_pin_log_and_the_PWM_show()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoOutputs", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var relay = new Relay(7);                     // IN low is on
            Timing.DelayMilliseconds(10);
            relay.On();
            var buzzer = new Buzzer(9);
            buzzer.Tone(Note.A4);                         // 10 ms
            Timing.DelayMilliseconds(50);
            buzzer.Tone(Note.C5);                         // 60 ms
            Timing.DelayMilliseconds(50);
            buzzer.Off();                                 // 110 ms
            relay.Off();
            var servo = new Servo(9);                     // 1500 us
            Timing.DelayMilliseconds(100);
            servo.Angle(0);                               // 210 ms
            Timing.DelayMilliseconds(100);
            servo.Stop();                                 // 310 ms
            var motor = new Motor(pwm: 9, in1: 11, in2: 12);
            motor.Speed(60);
            Timing.DelayMilliseconds(50);
            motor.Speed(-60);                             // 360 ms
            Timing.DelayMilliseconds(50);
            motor.Brake();                                // 410 ms
            Timing.DelayMilliseconds(50);
            motor.Coast();                                // 460 ms
            var timer0 = new Motor(pwm: 5, in1: 14, in2: 15, frequency: 977);
            timer0.Speed(60);
            Timing.DelayMilliseconds(50);
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 700);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        // the relay's IN: off (high) from the start, on at 10 ms, off at 110 ms (a starting low of Pin.Output's left out)
        var relay = PinPartsSimulatorTests.WithoutStartingLow(run.Pins.Where(p => p.Pin == "D7" && p.State is "low" or "high").ToList(),
            p => p.Milliseconds, p => p.State, output);
        Assert.Equal(["high", "low", "high"], relay.Select(p => p.State));
        Assert.InRange(relay[0].Milliseconds, 0, 5);
        Assert.Equal([10, 110], relay.Skip(1).Select(p => Math.Round(p.Milliseconds, 0)));

        var d9 = run.Pwm.Where(p => p.Pin == "D9").ToList();
        void Settled(double from, double to, double hertz, double high)
        {
            var there = d9.Where(p => p.Milliseconds >= from && p.Milliseconds < to).ToList();
            Assert.True(there.Count > 0, $"no D9 PWM from {from} to {to} ms: {string.Join("; ", d9)}");
            Assert.True(Math.Abs(there[^1].Hertz - hertz) <= hertz * 0.001 && Math.Abs(there[^1].HighMicroseconds - high) <= 1,
                $"D9 from {from} to {to} ms: {string.Join("; ", d9)}");
        }

        Settled(10, 60, 440, 1136);
        Settled(60, 110, 523, 956);
        Settled(110, 210, 50, 1500);
        Settled(210, 310, 50, 1000);
        Settled(310, 360, 1000, 600);
        Assert.Contains(run.Times("D9 PWM steady high"), at => at is > 410 and < 415);
        Assert.Contains(run.Times("D9 PWM steady low"), at => at is > 460 and < 465);

        // IN1 (D11), IN2 (D12) at each move
        bool High(string pin, double at) => run.Pins.LastOrDefault(p => p.Pin == pin && p.Milliseconds <= at)?.State == "high";
        Assert.Equal([(true, false), (false, true), (true, true), (false, false)],
            new[] { 350.0, 400, 450, 500 }.Select(at => (High("D11", at), High("D12", at))));

        // pin 5 at 977 Hz: 60% of Timer0's own period, as asked of it
        var d5 = run.Pwm.Last(p => p.Pin == "D5");
        Assert.InRange(d5.Hertz, 976, 977);
        Assert.InRange(d5.Duty, 59.5, 60.5);
    }

    [AvrSimulatorFact]
    public async Task A_28BYJ_48_on_D2_to_D5_and_an_A4988_on_D6_D7_step_at_their_rates_with_DIR_first()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoSteppers", """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var motor = new Stepper(in1: 2, in2: 3, in3: 4, in4: 5);
            var axis = new StepDir(step: 6, dir: 7, enable: 8);
            Timing.DelayMilliseconds(10);
            motor.Step(8);                                // 500 a second
            motor.Release();
            axis.Step(10, stepsPerSecond: 1000);
            axis.Step(-5, stepsPerSecond: 1000);
            axis.Enable(false);
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        string[] coils = ["D2", "D3", "D4", "D5"];
        var steps = PinPartsSimulatorTests.Steps(run.Pins.Where(p => coils.Contains(p.Pin))
            .Select(p => (p.Milliseconds, Array.IndexOf(coils, p.Pin), p.State)));
        Assert.Equal([.. Enumerable.Range(1, 8).Select(step => ChipSharp.Components.Stepper.Coils(step, true)), 0],
            steps.Select(step => step.Coils));
        for (var i = 1; i < steps.Count; i++)
        {
            Assert.InRange(steps[i].Milliseconds - steps[i - 1].Milliseconds, 1.95, 2.05);   // 4 writes of 7.6 us a step
        }

        var pulses = PinPartsSimulatorTests.Pulses(run.Pins.Where(p => p.Pin == "D6").Select(p => (p.Milliseconds, p.State)));
        var dir = run.Pins.Where(p => p.Pin == "D7").ToList();
        Assert.Equal(15, pulses.Count);
        output.WriteLine($"STEP high {pulses.Min(p => p.High) * 1000:F1} to {pulses.Max(p => p.High) * 1000:F1} us");
        Assert.All(pulses, pulse => Assert.InRange(pulse.High * 1000, 2, 40));
        Assert.Equal(["low", "high", "low"], dir.Select(p => p.State));
        Assert.InRange((pulses[0].Rise - dir[1].Milliseconds) * 1000, 2, 60);
        Assert.InRange((pulses[10].Rise - dir[2].Milliseconds) * 1000, 2, 60);
        for (var i = 1; i < pulses.Count; i++)
        {
            Assert.InRange(pulses[i].Rise - pulses[i - 1].Rise, 0.98, i == 10 ? 1.1 : 1.02);
        }

        Assert.Equal("high", run.Pins.Last(p => p.Pin == "D8").State);
    }

    [AvrSimulatorFact]
    public async Task The_GPS_parser_reads_sentences_on_the_Unos_serial_port_which_the_console_shares_at_9600_baud()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoGps", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 1, rx: 0, baud: 9600);      // the module's TX to pin 0; the console on pin 1
            var gps = new Gps();
            while (gps.Sentences < 2)
            {
                gps.Update(0);
                Timing.DelayMilliseconds(1);
            }

            Say.Bool(gps.Fix);
            Say.Space();
            Say.Number(gps.Latitude);
            Say.Space();
            Say.Number(gps.Longitude);
            Say.Space();
            Say.Number(gps.Satellites);
            Say.Space();
            Say.Number(gps.Hdop100);
            Say.Line();
            Say.Number(gps.Time);
            Say.Space();
            Say.Number(gps.Date);
            Say.Space();
            Say.Number(gps.AltitudeCentimeters);
            Say.Space();
            Say.Number(gps.SpeedKnots100);
            Say.Space();
            Say.Number(gps.BadChecksums);
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500, "--send", PinPartsSimulatorTests.Nmea + "@50ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("T -481173000 -115166666 8 90\n123519 291126 54540 2 1\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.InRange(Assert.Single(run.Usart0BaudRates), 9500, 9700);   // 9615: the nearest 16 MHz makes
    }
}
