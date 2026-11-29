using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Hardware's timing calls (H1: Pin.Low, Pin.Release, Pin.PulseIn, Interrupts.Off and Restore) and the
/// timing-protocol parts on the simulated Pico (rp2040js), with nothing but what tools/rp2040-sim has: pins driven on a
/// schedule (--input) for what a part answers, and the pin log (to the microsecond) for what the program drives
/// (<see cref="TimingScenarios"/>). The pin log's microsecond is coarser than the Pico's calls (a tenth of a microsecond):
/// the 1-Wire slot's low is measured to that, its sample time to a quarter microsecond by the schedule.
/// </summary>
public sealed class TimingSimulatorTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    private static TimingBoard Board => TimingBoard.Pico;

    private static TimingPins Pins => TimingPins.Pico;

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task A_1_Wire_read_slot_is_low_at_least_1_us_and_sampled_before_15_us_and_a_presence_pulse_is_seen()
    {
        var timing = await TimingScenarios.OneWireSlots(Board, Pins, _scratch, output);

        // H1's calls back to back: sampled at once, the low shorter than the log's microsecond (too short for a slot alone)
        Assert.InRange(timing.Raw.Before, 0, 3);
        // OneWire's slot: the low and the wait stretched by counted reads (the low's mean over the slots, as the log
        // gives each to the microsecond)
        Assert.True(timing.Driver.LowMean >= 1.2 && timing.Driver.LowMin >= 1, timing.Driver.ToString());
        Assert.True(timing.Driver.Before < 15, timing.Driver.ToString());
        Assert.InRange(timing.ResetLow, 480, 520);
        Assert.All(timing.WriteOneLows, low => Assert.InRange(low, 1, 15));
        Assert.All(timing.WriteZeroLows, low => Assert.InRange(low, 60, 120));
        Assert.True(timing.ShortestSlot >= 60 && timing.ShortestRecovery >= 1, $"{timing.ShortestSlot} {timing.ShortestRecovery}");
        Assert.False(timing.PresenceWithout);
        Assert.True(timing.PresenceWith);
    }

    [SimulatorFact]
    public async Task PulseIn_times_known_pulses_to_the_microsecond_and_says_0_after_its_timeout()
    {
        var widths = await TimingScenarios.PulseIn(Board, Pins, _scratch, output);

        Assert.Equal(TimingScenarios.Pulses.Length, widths.Count);
        for (var i = 0; i < widths.Count; i++)
        {
            Assert.InRange(widths[i], TimingScenarios.Pulses[i] - 1, TimingScenarios.Pulses[i] + 1);
        }
    }

    [SimulatorFact]
    public async Task Interrupts_Off_holds_a_timer_and_a_pin_event_back_until_Restore()
    {
        var timing = await TimingScenarios.Masking(Board, Pins, _scratch, output);

        Assert.Equal("2 2", timing.Counts);
        Assert.InRange(timing.TimerOn, -1, 20);
        Assert.InRange(timing.PinOn, 0, 20);
        Assert.True(timing.TimerHeld && timing.PinHeld, timing.ToString());
        Assert.InRange(timing.TimerAfterRestore, 0, 20);
        Assert.InRange(timing.PinAfterRestore, 0, 20);
        Assert.InRange(timing.PairMicroseconds, 0, 1);
    }

    [SimulatorFact]
    public async Task An_HC_SR04s_echo_of_5827_us_is_100_cm_and_no_echo_is_0()
    {
        var (said, trigger, end) = await TimingScenarios.Ultrasonic(Board, Pins, _scratch, output);

        // rp2040js fires the timer's alarm up to a microsecond early (it rounds the time left down), so the Pico's
        // DelayMicroseconds(10) is 9 to 10 us there; on the chip it is 10.3 to 10.75 us
        Assert.InRange(trigger, 9, 15);
        Assert.True(end < 100_500);
        Assert.Equal(4, said.Count);
        Assert.InRange(int.Parse(said[0], System.Globalization.CultureInfo.InvariantCulture), 5825, 5829);
        Assert.Equal(["100", "1000", "0"], said.Skip(1));
    }

    [SimulatorFact]
    public async Task A_DHT22s_answer_after_its_start_pulse_is_23_5_C_and_45_percent_and_a_wrong_checksum_is_false()
    {
        var dht = await TimingScenarios.Dht(Board, Pins, _scratch, output);

        Assert.InRange(dht.Start, 1_099, 1_120);   // a microsecond short in rp2040js, as above
        Assert.Equal(["-1000", "0"], dht.None);
        Assert.Equal(["235", "450"], dht.Good);
        Assert.Equal(["-1000", "0"], dht.Bad);
        Assert.Equal(2, dht.BadStarts);
    }

    [SimulatorFact]
    public async Task An_NEC_frame_and_its_repeat_are_received_polled()
    {
        Assert.Equal(["0 162", "0 162 repeat", "none"], await TimingScenarios.IrNec(Board, Pins, _scratch, pinEvent: false));
    }

    [SimulatorFact]
    public async Task An_NEC_frame_and_its_repeat_are_received_from_the_programs_pin_event()
    {
        Assert.Equal(["0 162", "0 162 repeat"], await TimingScenarios.IrNec(Board, Pins, _scratch, pinEvent: true));
    }

    [SimulatorFact]
    public async Task A_keypad_scans_its_rows_in_turn_and_a_column_held_low_is_no_key()
    {
        var (keys, order, states) = await TimingScenarios.KeypadColumnHeld(Board, Pins, _scratch);

        Assert.Equal(new string('-', 40), keys);
        Assert.Equal([0, 1, 2, 3], order);
        Assert.Contains("low", states);              // Pin.Output (or Pin.Low) may pass the pull's states on its way
        Assert.Equal("input pull-up", states[^1]);
    }

    [SimulatorFact]
    public async Task An_HX711_held_ready_reads_0_in_25_clock_pulses_and_one_never_ready_is_false()
    {
        var (zero, notReady, _, pulses) = await TimingScenarios.Hx711(Board, Pins, _scratch, output, serve: false);

        Assert.Equal("T 0", zero);
        Assert.Equal("F 0", notReady);
        Assert.Equal(25, pulses.Count);
        Assert.All(pulses, pulse => Assert.InRange(pulse.High, 0, 50));
    }
}
