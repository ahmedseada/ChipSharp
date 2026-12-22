using System.Text.Json;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Console.Read on the Pico's USB console while the PC takes nothing (F1 (c): the console's write and flush poll so that
/// their 100 ms limit holds, and Console.Read still sleeps): in rp2040js with tools/rp2040-sim's USB host and
/// --usb-pause, a program waiting in Console.Read stays asleep (WFE, woken by the USB interrupts) through the pause, takes
/// the key the PC types during it at once, and what it then writes waits in the console until the PC reads again. The
/// core's sleep is the profile's (--profile: sleptNanos, the simulated time no instruction ran).
/// </summary>
public sealed class ConsoleReadUsbSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task Console_Read_sleeps_through_a_pause_and_takes_the_key_typed_during_it()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            Pin.Output(2);
            var key = Console.Read();
            Pin.Write(2, true);
            Console.WriteLine($"read {(char)key}");
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "ReadPaused", "pico-usb", _scratch);
        var profile = Path.Combine(_scratch, "profile.json");

        var run = await Rp2040Simulator.RunAsync(uf2, 1500, "--usb-pause", "300-2000", "--usb-send", "x@1000ms", "--profile",
            profile);

        Assert.True(run.ExitCode == 0, run.ToString());
        // the key typed during the pause is taken at once (a 64-byte packet's time and the wake-up), not before it came
        var high = Assert.Single(run.Pins, change => change.Pin == 2 && change.State == "high");
        Assert.InRange(high.Milliseconds, 1000, 1005);
        // the line waits in the console: the PC reads nothing before 2000 ms
        Assert.DoesNotContain(run.Output.Split('\n'), line => line.Contains("] USB: ", StringComparison.Ordinal));
        // asleep all the while it waited, and after the program ended: no instruction ran for almost the whole run
        using var json = JsonDocument.Parse(File.ReadAllText(profile));
        var slept = json.RootElement.GetProperty("sleptNanos").GetDouble() / 1e6;
        Assert.InRange(slept, 1400, 1500);
    }

    [SimulatorFact]
    public async Task The_line_written_after_the_key_comes_once_the_PC_reads_again()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            var key = Console.Read();
            Console.WriteLine($"read {(char)key}");
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "ReadThenWrite", "pico-usb", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 2400, "--usb-pause", "300-2000", "--usb-send", "y@1000ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        var line = Assert.Single(run.Output.Split('\n'), line => line.Contains("] USB: read y", StringComparison.Ordinal));
        Assert.InRange(double.Parse(line[1..11], System.Globalization.CultureInfo.InvariantCulture), 2000, 2010);
    }
}
