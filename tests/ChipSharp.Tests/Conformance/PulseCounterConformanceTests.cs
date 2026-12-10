// a ChipTheory's cases, one per chip, are its discoverer's (ChipTheoryDiscoverer), not a data attribute's
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The conformance suite's pulse counters (ChipSharp.Hardware.PulseCounter), on every chip whose target has
/// "pulseCounter": the edges of a square wave the simulator drives on the counter's pin, counted and measured at 100 kHz
/// and 1 MHz; Gate against a part in a Padauk chip's calibration loop (chipsim's --loop and the RP2 harnesses'), which
/// counts the passes that see the gate's output high, on a 2 MHz and an 8 MHz part clock; and the stop when the signal
/// stops and when a pin is used before Open.
/// </summary>
public sealed class PulseCounterConformanceTests : ConformanceTests
{
    [ChipTheory("pulseCounter")]
    public async Task A_pulse_counter_counts_rising_edges_and_measures_their_frequency_exactly(string target)
    {
        var chip = ChipSimulators.Get(target);
        var counter = chip.Pins.Counter!.Value.Input;

        var run = await RunAsync(chip, "PulseCounterCounts", """
            Check.Start();
            PulseCounter.Open(CounterPin);
            Check.That(PulseCounter.Measure(CounterPin, 10_000) is >= 999 and <= 1_001);   // 100 kHz: 1000 in 10 ms
            var before = PulseCounter.Read(CounterPin);
            Timing.DelayMilliseconds(5);
            var after = PulseCounter.Read(CounterPin);
            Check.That(after - before is >= 500 and <= 560);                               // 5 ms and the calls
            PulseCounter.Clear(CounterPin);
            Check.That(PulseCounter.Read(CounterPin) <= 2);
            Timing.DelayMilliseconds(20);                                                  // 1 MHz from 30 ms
            Check.That(PulseCounter.Measure(CounterPin, 2_000) is >= 1_999 and <= 2_001);
            Check.That(PulseCounter.Read(CounterPin) > 2_000);
            Timing.DelayMilliseconds(25);                                                  // stopped at 60 ms
            Check.That(PulseCounter.Measure(CounterPin, 1_000) == 0);
            PulseCounter.Close(CounterPin);
            """, new ChipStimulus(200)
            {
                Waves = [new(counter, 100_000), new(counter, 1_000_000, 30), new(counter, 0, 60)],
            });

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        AssertChecks(chip, run, 6);
    }

    [ChipTheory("pulseCounter")]
    public async Task Gate_holds_a_pin_high_for_exactly_the_periods_asked_for_in_step_with_the_signal(string target)
    {
        var chip = ChipSimulators.Get(target);
        var (counter, gate) = chip.Pins.Counter!.Value;
        var fast = chip.Tolerances.GateHertz;

        var run = await RunAsync(chip, "PulseCounterGate", """
            Check.Start();
            PulseCounter.Open(CounterPin);
            Check.That(PulseCounter.Gate(CounterPin, GatePin, 1, 1_000));
            Check.That(PulseCounter.Gate(CounterPin, GatePin, 16, 1_000));
            Check.That(PulseCounter.Gate(CounterPin, GatePin, 160, 1_000));
            Timing.DelayMilliseconds(20);                                     // the part's clock the fast one from 20 ms
            Check.That(PulseCounter.Gate(CounterPin, GatePin, 16, 1_000));
            Check.That(PulseCounter.Gate(CounterPin, GatePin, 160, 1_000));
            Timing.DelayMilliseconds(20);                                     // stopped at 40 ms
            Check.That(!PulseCounter.Gate(CounterPin, GatePin, 16, 500));
            Check.That(PulseCounter.Read(CounterPin) > 300);
            """, new ChipStimulus(200)
            {
                Loops = [new(counter, gate, 2_000_000), new(counter, gate, fast, 20), new(counter, gate, 0, 40)],
            });

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        AssertChecks(chip, run, 7);
        Assert.Equal([1, 16, 160, 16, 160], run.LoopPasses);
        Assert.Equal("low", run.Levels(gate)[^1].State);
    }

    [ChipTheory("pulseCounter")]
    public async Task A_pin_read_before_Open_stops_the_program_and_says_so(string target)
    {
        var chip = ChipSimulators.Get(target);
        var counter = chip.Pins.Counter!.Value.Input;

        var run = await RunAsync(chip, "PulseCounterNotOpen", """
            Pin.Output(Output);
            Pin.Write(Output, true);
            PulseCounter.Read(CounterPin);
            Pin.Write(Output, false);
            """, new ChipStimulus(200));

        Assert.True(run.Stop == ChipStop.Failed, run.ToString());
        Assert.Equal(["low", "high"], run.Levels(chip.Pins.Output).Select(change => change.State));
        if (chip.Description.HasConsole)
        {
            Assert.Contains($"Unhandled exception. System.InvalidOperationException: GPIO {counter} does not count: call " +
                $"PulseCounter.Open({counter}) first.", System.Text.Encoding.ASCII.GetString(run.SerialOf(chip.ConsolePort)));
        }
    }
}
