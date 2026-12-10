using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// Fat on the ESP32-C5-DevKitC-1: its programs built (<see cref="FatBuilds"/>), within a budget over the baseline
/// (measured: a reader 6.6 KB, a logger 9.6 KB, every member 14.3 KB), all of it code and constants, which the chip runs
/// from the SRAM its variables are in, and of variables the library's one byte, 8 with its alignment; and run in
/// chipsim's esp32c5, each printing on the USB console what .NET prints.
/// </summary>
public sealed class FatEsp32c5BuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public async Task On_the_ESP32_C5_reading_takes_at_most_7_KB_of_SRAM_over_the_device_appending_10_all_of_it_15_5()
    {
        var costs = await FatBuilds.CostAsync(output, _scratch, "esp32c5-devkitc");

        Assert.InRange(costs[FatPrograms.Reader].Flash, 1024, 7 * 1024);
        Assert.InRange(costs[FatPrograms.Logger].Flash, costs[FatPrograms.Reader].Flash, 10 * 1024);
        Assert.InRange(costs[FatPrograms.Everything].Flash, costs[FatPrograms.Logger].Flash, 15872);
        // the report's one figure: the code, then the variables after it
        Assert.All(costs.Values, cost => Assert.InRange(cost.Ram, cost.Flash, cost.Flash + 8));
    }

    [PicoFact]
    public async Task On_the_ESP32_C5_each_program_prints_what_it_prints_on_dotnet()
    {
        foreach (var name in FatBuilds.Programs)
        {
            var built = await FatBuilds.BuildAsync(_scratch, name, "esp32c5-devkitc");

            var run = Simulation.Run(SimulationOptions.Parse("esp32c5", [built.OutputPath, "--ms", "2000"]));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Contains("the program has finished", run.Stopped);
            Assert.Equal(await FatBuilds.DotnetAsync(name), Encoding.ASCII.GetString(run.SerialOf("USB")));
        }
    }
}
