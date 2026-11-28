using System.Text;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// 0 / 0 is NaN however clang optimizes the division: clang 23.1's InstCombine (LLVM 23.1.0 to 23.1.6; the fix,
/// llvm-project #202482, is on main only) made <c>(0.0 / (double)i) * y</c> <c>copysign(0.0, i) * y</c>, as if a divisor
/// that is never NaN were never 0, so for i = 0 the program printed 0 where .NET prints NaN (the differential fuzz
/// test's seed 105), on the PC through both code generators, on the Pico and on the ESP32-C5. The llvm code generator
/// writes such a division as LLVM's constrained one, which that analysis does not look into, the C one for clang as a
/// function clang does not inline (see LlvmFloatDivision).
/// </summary>
public sealed class ZeroByZeroTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Zero divided by an integer made a float (never NaN to clang) that is 0, then multiplied: by a literal, through a
    /// method LLVM inlines, of floats and doubles, signed and unsigned; and the divisions next to them that are not 0 / 0.
    /// </summary>
    private const string Program = """
        using System;

        class Program
        {
            static volatile int zero = 0;
            static volatile uint unsignedZero = 0;
            static volatile int three = 3;

            static double Quotient(double a, double b) => a / b;

            static float Scaled(float a, float b, float c) => a / b * c;

            static void Main()
            {
                int i = zero;
                uint u = unsignedZero;
                double y = three;
                float f = three;
                Console.WriteLine((0.0 / (double)i) * y);
                Console.WriteLine((0.0 / (double)u) * y);
                Console.WriteLine((0f / (float)i) * f);
                Console.WriteLine((0f / (float)u) * f);
                Console.WriteLine(Quotient(0.0, i) * y);
                Console.WriteLine(Scaled(0f, u, f));
                Console.WriteLine((-0.0 / (double)i) * y);
                Console.WriteLine(((double)i / 0.0) * y);
                Console.WriteLine((0.0 / (double)(i + 1)) * y);
                Console.WriteLine((0.0 / (double)(i - 1)) * y);
                Console.WriteLine((0f / (float)(u + 2)) * f);
                Console.WriteLine((y / 2.0) * y);
            }
        }
        """;

    [HostFact]
    public async Task Zero_by_zero_times_a_value_prints_NaN_on_the_PC_through_both_code_generators()
    {
        foreach (var target in new[] { "host", "host-c" })
        {
            await PrintsWhatDotnetPrints(target);
        }
    }

    [Esp32c5Fact]
    public Task Zero_by_zero_times_a_value_prints_NaN_on_the_simulated_ESP32_C5() => PrintsWhatDotnetPrints("esp32c5-devkitc");

    [SimulatorFact]
    public async Task Zero_by_zero_times_a_value_prints_NaN_on_the_simulated_Pico()
    {
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(Program, "ZeroByZero"), "ZeroByZero",
            Path.Combine(_scratch, "dotnet"));
        var built = PicoBuild.Build(Program, "ZeroByZero", Path.Combine(_scratch, "pico"));

        var run = await Rp2040Simulator.RunAsync(built.Uf2, 2_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("NaN", dotnet.Text, StringComparison.Ordinal);
        Assert.Equal(dotnet.Text.ReplaceLineEndings("\n"), Encoding.ASCII.GetString(run.Uart0).ReplaceLineEndings("\n"));
    }

    private async Task PrintsWhatDotnetPrints(string target)
    {
        var outcome = await BackendRun.RunAsync(BackendTargets.Get(target), "ZeroByZero", Program, Path.Combine(_scratch, target));

        Assert.True(outcome.Skipped is null, $"{target}: {outcome.Skipped}\n{outcome.Why}");
        Assert.True(outcome.Run!.ExitCode == 0, $"{target}: {outcome.Run}");
        Assert.StartsWith("NaN", outcome.Dotnet!.Text, StringComparison.Ordinal);
        Assert.Equal(outcome.Dotnet.Text, outcome.Run.Text);
    }
}
