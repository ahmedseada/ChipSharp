using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Programs built for "nrf52840-supermini-usb" (the console on the chip's own USB port) in Renode's nRF52840, smoke runs
/// only: Renode 1.17.1 has a USB.NRF_USBD model, but no platform uses it and it has no OUT side (no STARTEPOUT,
/// EP0RCVOUT, SIZE.EPOUT), so the USB console itself cannot run there. What runs: the start-up with the USB console
/// built in, which reads POWER's USBREGSTATUS (0 in Renode's NRF_CLOCK: no VBUS), so USBD is never enabled and the
/// program runs on as on "nrf52840-supermini": the blink blinks, the USB prompt waits for a line without a fault and
/// writes nothing on UARTE0, which is no longer the console.
/// </summary>
public sealed class Nrf52840UsbRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 15;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>P0.15 made an output (low: dark), then the other way every 500 ms, as on the SuperMini's UARTE0 board.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_blink_built_for_the_USB_console_blinks_without_VBUS()
    {
        var run = await RunAsync("nrf52840-blink", 2600);

        var levels = run.Pins.Where(p => p.Pin == Led && p.State is "low" or "high")
            .Aggregate(new List<(double Milliseconds, string State)>(), (list, p) =>
            {
                if (list.Count == 0 || list[^1].State != p.State)
                {
                    list.Add((p.Milliseconds, p.State));
                }

                return list;
            });
        Assert.True(levels.Count >= 6, run.ToString());
        Assert.Equal("low", levels[0].State);
        for (var i = 2; i < levels.Count; i++)
        {
            Assert.InRange(levels[i].Milliseconds - levels[i - 1].Milliseconds, 499.99, 500.1);
        }

        Assert.Equal(RenodeStop.TimeUp, run.Stop);
    }

    /// <summary>The USB prompt waits for its first line (on the USB port, which never starts): no fault, nothing on UARTE0.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_USB_prompt_waits_for_a_line_and_writes_nothing_on_UARTE0()
    {
        var run = await RunAsync("nrf52840-usb-serial", 500);

        Assert.Equal(RenodeStop.TimeUp, run.Stop);
        Assert.Equal("", run.Text());
        Assert.Contains(run.Pins, p => p.Pin == Led && p.State == "low"); // Pin.Output ran
    }

    private async Task<RenodeResult> RunAsync(string example, double milliseconds)
    {
        var built = await Nrf52840ExampleTests.BuildAsync(example, _scratch, keepElf: true, target: "nrf52840-supermini-usb");
        output.WriteLine(built.ToString());
        var machine = RenodeMachine.Nrf52840SuperMini with { Target = "nrf52840-supermini-usb" };
        var run = await RenodeRun.RunAsync(new RenodeOptions(machine, built.Elf!, milliseconds),
            Path.Combine(_scratch, example, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }
}
