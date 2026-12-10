using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// Fat on the ESP32-DevKitC and the ESP32-S3-DevKitC-1: its programs built (<see cref="FatBuilds"/>), within a budget of
/// IRAM over the baseline (measured, the same on both: a reader 7.1 KB, a logger 10.5 KB, every member 15.8 KB) and,
/// in DRAM, under 1 KB of constants (the runtime's messages for a span used wrongly, which Fat never does) and the
/// library's one byte, no variable of their own; the ESP32-S3's report counts the SRAM the two share, so its DRAM grows
/// by the code too. And run in chipsim, each printing on UART0 what .NET prints.
/// </summary>
public sealed class FatXtensaBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task Reading_takes_at_most_7_5_KB_of_IRAM_over_the_device_appending_11_all_of_it_17_and_1_KB_of_DRAM(string board)
    {
        var costs = await FatBuilds.CostAsync(output, _scratch, board);

        Assert.InRange(costs[FatPrograms.Reader].Flash, 1024, 7680);
        Assert.InRange(costs[FatPrograms.Logger].Flash, costs[FatPrograms.Reader].Flash, 11 * 1024);
        Assert.InRange(costs[FatPrograms.Everything].Flash, costs[FatPrograms.Logger].Flash, 17 * 1024);
        var shared = board == "esp32s3-devkitc";
        Assert.All(costs.Values, cost => Assert.InRange(cost.Ram - (shared ? cost.Flash : 0), 0, 1024));
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task Each_program_prints_what_it_prints_on_dotnet(string board)
    {
        foreach (var name in FatBuilds.Programs)
        {
            var built = await FatBuilds.BuildAsync(_scratch, name, board);

            var run = Simulation.Run(SimulationOptions.Parse(XtensaBuild.Chip(board), [built.FlashPath, "--ms", "2000"]));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Contains("the program has finished", run.Stopped);
            Assert.Equal(await FatBuilds.DotnetAsync(name), Encoding.ASCII.GetString(run.SerialOf("UART0")));
        }
    }
}
