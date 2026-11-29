using ChipSharp.Tests.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ChipSharp.Hardware's timing calls (H1: Pin.Low, Pin.Release, Pin.PulseIn, Interrupts.Off and Restore) on the simulated
/// ESP32-DevKitC and ESP32-S3-DevKitC-1 (chipsim's esp32 and esp32s3), the same programs as the other boards' but for the
/// pins, with nothing but what chipsim has: pins driven on a schedule (--input) and the pin log, each line timed by the
/// chip's clock to its 62.5 ns tick (<see cref="TimingScenarios"/>).
/// </summary>
public sealed class XtensaTimingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task A_1_Wire_read_slot_is_low_at_least_1_us_and_sampled_before_15_us_and_a_presence_pulse_is_seen(string board)
    {
        var timing = await TimingScenarios.OneWireSlots(Board(board), Pins(board), _scratch, output);

        Assert.True(timing.Raw.Before < 15, timing.Raw.ToString());
        Assert.True(timing.Driver.LowMin >= 1 && timing.Driver.Before < 15, timing.Driver.ToString());
        Assert.InRange(timing.ResetLow, 480, 560);
        Assert.All(timing.WriteOneLows, low => Assert.InRange(low, 1, 15));
        Assert.All(timing.WriteZeroLows, low => Assert.InRange(low, 60, 120));
        Assert.True(timing.ShortestSlot >= 60 && timing.ShortestRecovery >= 1, $"{timing.ShortestSlot} {timing.ShortestRecovery}");
        Assert.False(timing.PresenceWithout);
        Assert.True(timing.PresenceWith);
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task PulseIn_times_known_pulses_to_a_microsecond_or_two_and_says_0_after_its_timeout(string board)
    {
        var widths = await TimingScenarios.PulseIn(Board(board), Pins(board), _scratch, output);

        Assert.Equal(TimingScenarios.Pulses.Length, widths.Count);
        for (var i = 0; i < widths.Count; i++)
        {
            Assert.InRange(widths[i], TimingScenarios.Pulses[i] - 2, TimingScenarios.Pulses[i] + 2);
        }
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task Interrupts_Off_holds_a_timer_and_a_pin_event_back_until_Restore(string board)
    {
        var timing = await TimingScenarios.Masking(Board(board), Pins(board), _scratch, output);

        Assert.Equal("2 2", timing.Counts);
        Assert.True(timing.TimerHeld && timing.PinHeld, timing.ToString());
        Assert.InRange(timing.TimerAfterRestore, 0, 40);
        Assert.InRange(timing.PinAfterRestore, 0, 40);
        Assert.InRange(timing.PairMicroseconds, 0, 5);
    }

    private static TimingBoard Board(string board) => board == "esp32-devkitc" ? TimingBoard.Esp32 : TimingBoard.Esp32s3;

    private static TimingPins Pins(string board) => board == "esp32-devkitc" ? TimingPins.Esp32 : TimingPins.Esp32s3;
}
