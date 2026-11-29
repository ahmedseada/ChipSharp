using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Hardware's timing calls (H1: Pin.Low, Pin.Release, Pin.PulseIn, Interrupts.Off and Restore) and the
/// timing-protocol parts on the simulated Uno (avr8js), the same programs as the Pico's but for the pins, with nothing but
/// what tools/avr-sim has: pins driven on a schedule (--input) and the pin log, to the microsecond
/// (<see cref="TimingScenarios"/>). The 16 MHz chip's calls take microseconds, so a keypad's row and an HX711's clock
/// stay low long enough for the schedule to answer inside them: the key and the converter's bits are served too.
/// </summary>
public sealed class UnoTimingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    private static TimingBoard Board => TimingBoard.Uno;

    private static TimingPins Pins => TimingPins.Uno;

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task A_1_Wire_read_slot_is_low_at_least_1_us_and_sampled_before_15_us_and_a_presence_pulse_is_seen()
    {
        var timing = await TimingScenarios.OneWireSlots(Board, Pins, _scratch, output);

        // each low to the log's microsecond: at least 2 there is more than 1
        Assert.True(timing.Raw.LowMin >= 2 && timing.Raw.Before < 15, timing.Raw.ToString());
        Assert.True(timing.Driver.LowMin >= 2 && timing.Driver.Before < 15, timing.Driver.ToString());
        Assert.InRange(timing.ResetLow, 480, 700);   // 16 Read calls between looks at the clock
        Assert.All(timing.WriteOneLows, low => Assert.InRange(low, 2, 15));
        Assert.All(timing.WriteZeroLows, low => Assert.InRange(low, 60, 120));
        Assert.True(timing.ShortestSlot >= 60 && timing.ShortestRecovery >= 1, $"{timing.ShortestSlot} {timing.ShortestRecovery}");
        Assert.False(timing.PresenceWithout);
        Assert.True(timing.PresenceWith);
    }

    [AvrSimulatorFact]
    public async Task PulseIn_times_known_pulses_to_a_microsecond_or_two_and_says_0_after_its_timeout()
    {
        var widths = await TimingScenarios.PulseIn(Board, Pins, _scratch, output);

        Assert.Equal(TimingScenarios.Pulses.Length, widths.Count);
        for (var i = 0; i < widths.Count; i++)
        {
            Assert.InRange(widths[i], TimingScenarios.Pulses[i] - 2, TimingScenarios.Pulses[i] + 2);
        }
    }

    [AvrSimulatorFact]
    public async Task Interrupts_Off_holds_a_timer_and_a_pin_event_back_until_Restore()
    {
        var timing = await TimingScenarios.Masking(Board, Pins, _scratch, output);

        Assert.Equal("2 2", timing.Counts);
        Assert.True(timing.TimerHeld && timing.PinHeld, timing.ToString());
        Assert.InRange(timing.TimerAfterRestore, 0, 40);
        Assert.InRange(timing.PinAfterRestore, 0, 40);
        Assert.InRange(timing.PairMicroseconds, 0, 5);
    }

    [AvrSimulatorFact]
    public async Task An_HC_SR04s_echo_of_5827_us_is_100_cm_and_no_echo_is_0()
    {
        var (said, trigger, end) = await TimingScenarios.Ultrasonic(Board, Pins, _scratch, output);

        Assert.InRange(trigger, 10, 40);
        Assert.True(end < 100_500);
        Assert.Equal(4, said.Count);
        Assert.InRange(int.Parse(said[0], System.Globalization.CultureInfo.InvariantCulture), 5825, 5829);
        Assert.Equal(["100", "1000", "0"], said.Skip(1));
    }

    [AvrSimulatorFact]
    public async Task A_DHT22s_answer_after_its_start_pulse_is_23_5_C_and_45_percent_and_a_wrong_checksum_is_false()
    {
        var dht = await TimingScenarios.Dht(Board, Pins, _scratch, output);

        Assert.InRange(dht.Start, 1_100, 1_140);
        Assert.Equal(["-1000", "0"], dht.None);
        Assert.Equal(["235", "450"], dht.Good);
        Assert.Equal(["-1000", "0"], dht.Bad);
        Assert.Equal(2, dht.BadStarts);
    }

    [AvrSimulatorFact]
    public async Task An_NEC_frame_and_its_repeat_are_received_polled()
    {
        Assert.Equal(["0 162", "0 162 repeat", "none"], await TimingScenarios.IrNec(Board, Pins, _scratch, pinEvent: false));
    }

    [AvrSimulatorFact]
    public async Task An_NEC_frame_and_its_repeat_are_received_from_the_programs_pin_event()
    {
        Assert.Equal(["0 162", "0 162 repeat"], await TimingScenarios.IrNec(Board, Pins, _scratch, pinEvent: true));
    }

    [AvrSimulatorFact]
    public async Task A_keypad_scans_its_rows_in_turn_and_a_column_held_low_is_no_key()
    {
        var (keys, order, states) = await TimingScenarios.KeypadColumnHeld(Board, Pins, _scratch);

        Assert.Equal(new string('-', 40), keys);
        Assert.Equal([0, 1, 2, 3], order);
        Assert.Contains("low", states);              // Pin.Output (or Pin.Low) may pass the pull's states on its way
        Assert.Equal("input pull-up", states[^1]);
    }

    [AvrSimulatorFact]
    public async Task A_key_held_for_20_ms_is_said_once_after_the_debounce()
    {
        var keys = await TimingScenarios.KeypadKey(Board, Pins, _scratch, output);

        Assert.Equal(1, keys.Count(key => key == '8'));
        Assert.Equal(39, keys.Count(key => key == '-'));
        Assert.InRange(keys.IndexOf('8', StringComparison.Ordinal), 15, 16);   // first seen at 105 ms, taken 10 ms later
    }

    [AvrSimulatorFact]
    public async Task An_HX711_reads_0_held_ready_false_never_ready_and_the_value_served_in_its_clock_pulses()
    {
        var (zero, notReady, served, pulses) = await TimingScenarios.Hx711(Board, Pins, _scratch, output, serve: true);

        Assert.Equal("T 0", zero);
        Assert.Equal("F 0", notReady);
        Assert.Equal("T 3955350", served);   // 0x3C5A96
        Assert.Equal(25, pulses.Count);
        Assert.All(pulses, pulse => Assert.InRange(pulse.High, 0, 50));
    }
}
