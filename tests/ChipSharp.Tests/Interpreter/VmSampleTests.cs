using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// The samples through the engine "interpreter" on the PC (target host-vm: ChipSharp's bytecode, the C VM, the
/// windows-x64 runtime): each must print exactly what .NET prints, as the native builds do.
/// </summary>
public sealed class VmSampleTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostFact]
    [RunsLong]
    public async Task Every_sample_built_for_host_vm_prints_exactly_what_dotnet_prints()
    {
        var output = Path.Combine(_scratch, "out");
        var failures = await Concurrently.SelectAsync(Samples.Names, async name =>
        {
            var dll = Samples.Compile(name, Path.Combine(_scratch, "dll"));
            BuildResult result;
            try
            {
                result = ChipSharpBuilder.Build(dll, new BuildOptions
                {
                    Target = "host-vm",
                    TargetsFolder = ShippedTargets,
                    OutputFolder = Path.Combine(output, name),
                });
            }
            catch (ChipSharpException e)
            {
                return $"{name}: {e.Message}";
            }

            Assert.NotNull(result.Memory.Interpreter);
            var run = await HostRun.RunAsync(result.OutputPath, [], _scratch);
            return run.ExitCode != 0 || !run.Output.SequenceEqual(Samples.ExpectedOutput(name)) ? $"{name}: {run}" : null;
        });

        Assert.True(failures.All(failure => failure is null),
            $"{failures.Count(f => f is not null)} of {failures.Count()} samples differ:\n" +
            string.Join("\n\n", failures.OfType<string>()));
    }
}
