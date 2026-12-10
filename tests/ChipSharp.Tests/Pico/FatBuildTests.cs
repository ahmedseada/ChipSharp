using System.Diagnostics;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>What one of Fat's programs takes of a chip over the baseline: flash (or code) and RAM, in bytes.</summary>
internal sealed record FatCost(string Program, long Flash, long Ram, BuildResult Built);

/// <summary>
/// Fat's programs (<see cref="FatPrograms"/>: the RAM disk alone, a reader, a logger, one that calls every member) built
/// for a chip as chipsharp build -t does, and what each takes of its flash and RAM over the baseline, which has the
/// RAM disk's two methods and the printing: what is left is Fat's. The RAM disk is the program's own struct, so a
/// simulator runs Fat on the chip with no SD card in it, and each program must print there what it prints on .NET.
/// </summary>
internal static class FatBuilds
{
    /// <summary>The programs that use Fat: reading only, appending to a log, every member.</summary>
    public static readonly string[] Programs = [FatPrograms.Reader, FatPrograms.Logger, FatPrograms.Everything];

    private static readonly Dictionary<string, Task<string>> OnDotnet = [];

    /// <summary>Builds the program <paramref name="name"/> for <paramref name="target"/>, as chipsharp build -t does.</summary>
    public static async Task<BuildResult> BuildAsync(string scratch, string name, string target)
    {
        var dll = await FatPrograms.GetAsync(name);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(scratch, target, name),
            UseCache = false,
        });
    }

    /// <summary>
    /// Builds the baseline and the programs (by default the three) for <paramref name="target"/>, writes each one's size
    /// and what it takes over the baseline to the test's output, and returns their costs by program.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, FatCost>> CostAsync(ITestOutputHelper output, string scratch, string target,
        IEnumerable<string>? programs = null)
    {
        var baseline = await BuildAsync(scratch, FatPrograms.Baseline, target);
        output.WriteLine($"{target}: {FatPrograms.Baseline,-13} {baseline.Memory}");
        var costs = new Dictionary<string, FatCost>();
        foreach (var name in programs ?? Programs)
        {
            var built = await BuildAsync(scratch, name, target);
            var cost = new FatCost(name, (long)built.Memory.Code!.Used - (long)baseline.Memory.Code!.Used,
                (long)built.Memory.Data!.Used - (long)baseline.Memory.Data!.Used, built);
            output.WriteLine($"{target}: {name,-13} {built.Memory}; Fat {cost.Flash} bytes of {built.Memory.Code.Region}, " +
                $"{cost.Ram} bytes of {built.Memory.Data.Region}");
            costs[name] = cost;
        }

        return costs;
    }

    /// <summary>What the program <paramref name="name"/> prints on .NET (dotnet of its .dll), once a test run.</summary>
    public static Task<string> DotnetAsync(string name)
    {
        lock (OnDotnet)
        {
            if (!OnDotnet.TryGetValue(name, out var printed))
            {
                OnDotnet[name] = printed = RunAsync(name);
            }

            return printed;
        }
    }

    private static async Task<string> RunAsync(string name)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(await FatPrograms.GetAsync(name));
        using var process = Process.Start(start)!;
        var printed = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"{name} on .NET: exit code {process.ExitCode}\n{await error}");
        return await printed;
    }
}

/// <summary>
/// Fat on the Pico: its programs built, within a budget of flash over the baseline (measured: a reader 6.3 KB, a logger
/// 9.2 KB, every member 13.0 KB) and no RAM of their own but the library's one byte (BitConverter.IsLittleEndian, which
/// BinaryPrimitives' reads use), 4 with its alignment; and run in rp2040js, each printing what .NET prints: the RAM
/// disk's HELLO.TXT read to the byte and its root listed, a line appended to LOG.TXT and the blocks written for it,
/// every member called.
/// </summary>
public sealed class FatBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public async Task On_the_Pico_reading_takes_at_most_7_KB_of_flash_over_the_device_appending_10_all_of_it_14_and_no_RAM()
    {
        var costs = await FatBuilds.CostAsync(output, _scratch, "pico");

        Assert.InRange(costs[FatPrograms.Reader].Flash, 1024, 7 * 1024);
        Assert.InRange(costs[FatPrograms.Logger].Flash, costs[FatPrograms.Reader].Flash, 10 * 1024);
        Assert.InRange(costs[FatPrograms.Everything].Flash, costs[FatPrograms.Logger].Flash, 14 * 1024);
        Assert.All(costs.Values, cost => Assert.InRange(cost.Ram, 0, 4));
    }

    [SimulatorFact]
    public async Task On_the_Pico_each_program_prints_what_it_prints_on_dotnet()
    {
        foreach (var name in FatBuilds.Programs)
        {
            var built = await FatBuilds.BuildAsync(_scratch, name, "pico");

            var run = await Rp2040Simulator.RunAsync(built.OutputPath, 2000);

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Contains("the program has finished", run.Stopped);
            Assert.Equal(await FatBuilds.DotnetAsync(name), Encoding.ASCII.GetString(run.Uart0));
        }
    }
}
