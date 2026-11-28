using ChipSharp.Build;
using ChipSharp.Hardware;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// C# built for the Pico with the engine "interpreter" (chipsharp build -t pico --engine interpreter: the bytecode,
/// the C VM and the rp2040 runtime, in a .uf2) and run in rp2040js: the samples print what .NET prints over UART0, and
/// the timer example's handler, run by the VM on its own stack from the timer's interrupt, blinks the LED on time.
/// </summary>
public sealed class VmPicoTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string> SampleNames => new(Samples.Names);

    [SimulatorTheory]
    [MemberData(nameof(SampleNames))]
    public async Task Every_sample_run_by_the_VM_prints_over_UART0_what_dotnet_prints(string name)
    {
        var result = Build(File.ReadAllText(Path.Combine(Repository.Samples, name + ".cs")), name);

        var run = await Rp2040Simulator.RunAsync(result.OutputPath, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("stopped: the program has finished", run.Stopped);
        var expected = await File.ReadAllBytesAsync(Path.Combine(Repository.Samples, name + ".expected.txt"));
        Assert.Equal(System.Text.Encoding.ASCII.GetString(expected), System.Text.Encoding.ASCII.GetString(run.Uart0));
    }

    [SimulatorFact]
    public async Task The_timer_blink_example_run_by_the_VM_toggles_GPIO_25_every_500_ms()
    {
        var result = Build(File.ReadAllText(Path.Combine(Repository.Examples, "pico-timer-blink", "Program.cs")), "TimerBlink");
        Assert.NotNull(result.Memory.Interpreter);

        var run = await Rp2040Simulator.RunAsync(result.OutputPath, 2600);

        Assert.True(run.ExitCode == 0, run.ToString());
        var led = run.Pins.Where(p => p.Pin == 25 && p.State is "low" or "high").ToList();
        Assert.Equal(["low", "high", "low", "high", "low", "high"], led.Select(p => p.State));
        for (var i = 1; i < led.Count; i++)
        {
            // the VM takes some microseconds more than native code to get to the handler's Pin.Toggle
            Assert.InRange(led[i].Milliseconds - led[0].Milliseconds, 500 * i - 0.01, 500 * i + 0.2);
        }
    }

    private BuildResult Build(string source, string name)
    {
        var dll = Path.Combine(_scratch, "dll", name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "pico",
            Engine = Engines.Interpreter,
            TargetsFolder = ShippedTargets,
            OutputFolder = Path.Combine(_scratch, name),
        });
    }
}
