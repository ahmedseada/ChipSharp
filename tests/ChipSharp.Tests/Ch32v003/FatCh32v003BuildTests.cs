using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ch32v003;

/// <summary>
/// Fat on WCH's CH32V003 evaluation board: a program that reads and one that appends to a log built
/// (<see cref="FatBuilds"/>), within a budget of flash over the baseline (measured: a reader 7.0 KB, a logger 10.0 KB)
/// and no RAM of their own but the library's one byte, 8 with its alignment; and run in chipsim's ch32v003, each
/// printing on USART1 what .NET prints, the 512-byte buffer on the stack of a chip with 2 KB of SRAM. A program that
/// calls every member does not fit the chip's 16 KB (16.7 KB: 728 bytes too many), and the build says so.
/// </summary>
public sealed class FatCh32v003BuildTests(ITestOutputHelper output) : IDisposable
{
    private static readonly string[] Fitting = [FatPrograms.Reader, FatPrograms.Logger];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public async Task On_the_CH32V003_reading_takes_at_most_7_5_KB_of_flash_over_the_device_appending_10_5_and_no_RAM()
    {
        var costs = await FatBuilds.CostAsync(output, _scratch, "ch32v003-evt", Fitting);

        Assert.InRange(costs[FatPrograms.Reader].Flash, 1024, 7680);
        Assert.InRange(costs[FatPrograms.Logger].Flash, costs[FatPrograms.Reader].Flash, 10752);
        Assert.All(costs.Values, cost => Assert.InRange(cost.Ram, 0, 8));
    }

    [PicoFact]
    public async Task On_the_CH32V003_a_program_that_calls_every_member_does_not_fit_and_the_build_says_so()
    {
        var error = await Assert.ThrowsAsync<ChipSharpException>(() => FatBuilds.BuildAsync(_scratch, FatPrograms.Everything, "ch32v003-evt"));

        output.WriteLine(error.Message);
        Assert.Matches(@"^FatEverything does not fit in target 'ch32v003-evt': its code, constants and the starting values of " +
            @"its variables need [0-9.]+ KB of flash, [0-9.]+ (bytes|KB) more than the target's 16 KB", error.Message);
    }

    [PicoFact]
    public async Task On_the_CH32V003_reading_and_appending_print_what_they_print_on_dotnet()
    {
        foreach (var name in Fitting)
        {
            var built = await FatBuilds.BuildAsync(_scratch, name, "ch32v003-evt");

            var run = Simulation.Run(SimulationOptions.Parse("ch32v003", [built.OutputPath, "--ms", "2000"]));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Contains("the program has finished", run.Stopped);
            Assert.Equal(await FatBuilds.DotnetAsync(name), Encoding.ASCII.GetString(run.SerialOf("USART1")));
        }
    }
}
