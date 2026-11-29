using ChipSharp.Tests.Components;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm8;

/// <summary>
/// ChipSharp.Hardware's timing calls (H1: Pin.Low, Pin.Release, Pin.PulseIn, Interrupts.Off and Restore) on the simulated
/// STM8S103 board (chipsim's stm8s103), the same programs as the other boards' but for the pins (PC3 to PC7, PD2), with
/// nothing but what chipsim has: pins driven on a schedule (--input) and the pin log, each line timed by the chip's clock
/// to its 62.5 ns tick (<see cref="TimingScenarios"/>). The timing parts themselves are built for the chip, and sized, by
/// the size tests.
/// </summary>
public sealed class Stm8sTimingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    private static TimingBoard Board => TimingBoard.Stm8;

    private static TimingPins Pins => TimingPins.Stm8;

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SdccFact]
    public async Task A_1_Wire_read_slot_is_low_at_least_1_us_and_sampled_before_15_us_and_a_presence_pulse_is_seen()
    {
        var timing = await TimingScenarios.OneWireSlots(Board, Pins, _scratch, output);

        Assert.True(timing.Raw.LowMin >= 1 && timing.Raw.Before < 15, timing.Raw.ToString());
        Assert.True(timing.Driver.LowMin >= 1 && timing.Driver.Before < 15, timing.Driver.ToString());
        Assert.InRange(timing.ResetLow, 480, 700);   // 16 Read calls (5 us each) between looks at the clock
        Assert.All(timing.WriteOneLows, low => Assert.InRange(low, 1, 15));
        Assert.All(timing.WriteZeroLows, low => Assert.InRange(low, 60, 120));
        Assert.True(timing.ShortestSlot >= 60 && timing.ShortestRecovery >= 1, $"{timing.ShortestSlot} {timing.ShortestRecovery}");
        Assert.False(timing.PresenceWithout);
        Assert.True(timing.PresenceWith);
    }

    [SdccFact]
    public async Task PulseIn_times_known_pulses_to_3_us_and_says_0_after_its_timeout()
    {
        var widths = await TimingScenarios.PulseIn(Board, Pins, _scratch, output);

        Assert.Equal(TimingScenarios.Pulses.Length, widths.Count);
        for (var i = 0; i < widths.Count; i++)
        {
            // a turn of its loop (IDR, then TIM1's count) is about 3 us
            Assert.InRange(widths[i], TimingScenarios.Pulses[i] - 3, TimingScenarios.Pulses[i] + 3);
        }
    }

    [SdccFact]
    public async Task Interrupts_Off_holds_a_timer_and_a_pin_event_back_until_Restore()
    {
        var timing = await TimingScenarios.Masking(Board, Pins, _scratch, output);

        Assert.Equal("2 2", timing.Counts);
        Assert.True(timing.TimerHeld && timing.PinHeld, timing.ToString());
        Assert.InRange(timing.TimerAfterRestore, 0, 60);
        Assert.InRange(timing.PinAfterRestore, 0, 60);
        Assert.InRange(timing.PairMicroseconds, 0, 10);
    }
}
