using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// Fat on the Arduino Uno: its programs built (<see cref="FatBuilds"/>), within a budget of flash over the baseline
/// (measured: a reader 13.1 KB, a logger 18.8 KB, every member 26.2 KB: 32-bit numbers on an 8-bit chip) and no RAM of
/// their own but the library's one byte; and run in avr8js, each printing what .NET prints, the 512-byte buffer on the
/// stack of a chip with 2 KB of RAM. The Nano's chip is the Uno's: the same code, the same sizes.
/// </summary>
public sealed class FatUnoBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrFact]
    public async Task On_the_Uno_reading_takes_at_most_14_KB_of_flash_over_the_device_appending_20_all_of_it_28_and_no_RAM()
    {
        var costs = await FatBuilds.CostAsync(output, _scratch, "uno");

        Assert.InRange(costs[FatPrograms.Reader].Flash, 1024, 14 * 1024);
        Assert.InRange(costs[FatPrograms.Logger].Flash, costs[FatPrograms.Reader].Flash, 20 * 1024);
        Assert.InRange(costs[FatPrograms.Everything].Flash, costs[FatPrograms.Logger].Flash, 28 * 1024);
        Assert.All(costs.Values, cost => Assert.InRange(cost.Ram, 0, 1));
    }

    [AvrSimulatorFact]
    public async Task On_the_Uno_each_program_prints_what_it_prints_on_dotnet()
    {
        foreach (var name in FatBuilds.Programs)
        {
            var built = await FatBuilds.BuildAsync(_scratch, name, "uno");

            var run = await AvrSimulator.RunAsync(built.OutputPath, 2000);

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Contains("the program has finished", run.Stopped);
            Assert.Equal(await FatBuilds.DotnetAsync(name), Encoding.ASCII.GetString(run.Usart0));
        }
    }
}
