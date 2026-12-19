using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Blue Pill with its console on its USB port (bluepill-usb) in Renode, a smoke run: Renode's STM32F103 has nothing
/// at the USB peripheral's addresses (its registers read 0, its interrupt never comes), and nothing in the USB console's
/// start-up waits on it, so a program built for the board runs as on the Blue Pill. What could come later, to run the
/// console itself: Renode's USB.STM32_USB (the full-speed device of the STM32L5, whose packet memory it reads byte by
/// byte) with a bridge for the F103's packet memory, a half-word in each 32-bit word, and USB.USB_UART as the PC; and a
/// host that sends SET_LINE_CODING, which USB_UART does not, for the 1200-baud touch.
/// </summary>
public sealed class BluePillUsbRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 45, DPlus = 12;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// examples/bluepill-blink built for bluepill-usb: the start-up holds PA12 (D+) low for 10 ms, so that a PC would see
    /// the device go and come back, then lets it go (a floating input); then the LED blinks every 500 ms.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task A_blink_built_for_bluepill_usb_runs_after_D_plus_is_held_low_for_10_ms()
    {
        var built = await BluePillExampleTests.BuildAsync("bluepill-blink", _scratch, "bluepill-usb");
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.BluePill with { Target = "bluepill-usb" }, built.Elf, 1600),
            Path.Combine(_scratch, "renode"));
        output.WriteLine(run.ToString());

        var dPlus = run.Pins.Where(p => p.Pin == DPlus).ToList();
        var low = dPlus.FindIndex(p => p.State == "low");
        Assert.True(low >= 0, run.ToString());
        var released = dPlus.Skip(low + 1).First(p => p.State == "input");
        Assert.InRange(released.Milliseconds - dPlus[low].Milliseconds, 9.99, 10.1);

        // the LED's levels, each change once (as BluePillRenodeTests reads the blink: Pin.Output's low, then the toggles)
        var led = new List<(double Milliseconds, string State)>();
        foreach (var (ms, _, state) in run.Pins.Where(p => p.Pin == Led && p.State is "low" or "high"))
        {
            if (led.Count == 0 || led[^1].State != state)
            {
                led.Add((ms, state));
            }
        }

        Assert.True(led.Count >= 4, run.ToString());
        Assert.Equal("low", led[0].State);
        Assert.True(led[0].Milliseconds > released.Milliseconds);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.99, 500.1);
        }
    }
}
