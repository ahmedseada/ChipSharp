using System.Globalization;
using System.Text;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// A differential fuzz test of the code generators: random programs of arithmetic (<see cref="FuzzPrograms"/>), from a
/// fixed set of seeds, built for the PC through the llvm code generator (host) and through the C one and clang (host-c),
/// and run, print what .NET prints for them, byte for byte; smaller ones, of the integers up to 32 bits and floats, also
/// through C and SDCC on the simulated STM8S103, in chipsim and in SDCC's own uCsim (<see cref="UcsimStm8"/>), an STM8
/// core no one here wrote. So every integer width, float and double, C#'s promotions and conversions (a float out of an
/// integer's range, NaN, a negative made a uint) and shifts by any amount are checked against .NET itself, not against
/// what a test's author thinks C# does. To try more seeds: CHIPSHARP_FUZZ_SEEDS=first-last (e.g. 1-500), for both.
/// </summary>
public sealed class DifferentialFuzzTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Seeds 1-24, and the ones that found a bug: 105, (0.0 / (double)i) * y with i = 0, which clang 23.1 made a zero
    /// (see <see cref="ZeroByZeroTests"/>).
    /// </summary>
    public static TheoryData<int> PcSeeds => Seeds(1, 24, 105);

    /// <summary>
    /// Seeds 1-24 of <see cref="FuzzPrograms.Pc"/> on the Xtensa boards, and the ones of 1-700 that found a bug: 58, 196
    /// and 471, a division the program's check skips, which Espressif's LLVM hoisted out of the check's block in a loop to
    /// divide by zero, the core's IntegerDivideByZero exception (see the code generator's LlvmTrappingDivisions).
    /// </summary>
    public static TheoryData<int> XtensaSeeds => Seeds(1, 24, 58, 196, 471);

    /// <summary>Seeds 1-6 of <see cref="FuzzPrograms.Stm8"/>: integers and floats.</summary>
    public static TheoryData<int> Stm8Seeds => Seeds(1, 6);

    /// <summary>
    /// Seeds 1-60 of <see cref="FuzzPrograms.Stm8Integers"/>, and every seed of 1-220 SDCC 4.6 got wrong on the STM8 with
    /// --opt-code-size alone, in chipsim and in uCsim alike: 51 (GCSE dropped a store in a loop), 68 81 82 (x - x worked
    /// out as an int constant and pushed for a 4-byte argument as 2 bytes: the C writes the constant), and 90 99 119 128
    /// 133 155 184 185, which go right with GCSE and generalized constant propagation off too (stm8.json's --nogcse
    /// --nogenconstprop; with the C's constants either alone still leaves some wrong). Seeds 1-500 of that shape were
    /// explored so: see docs/targets/pfs154-stm8s103.md.
    /// </summary>
    public static TheoryData<int> Stm8IntegerSeeds => Seeds(1, 60, 68, 81, 82, 90, 99, 119, 128, 133, 155, 184, 185);

    [HostTheory]
    [MemberData(nameof(PcSeeds))]
    public async Task A_random_program_prints_through_each_backend_on_the_PC_what_dotnet_prints(int seed)
    {
        var source = FuzzPrograms.Make(seed, FuzzPrograms.Pc);
        foreach (var target in new[] { "host", "host-c" })
        {
            await PrintsWhatDotnetPrints(target, seed, source);
        }
    }

    /// <summary>
    /// The PC's programs, every type, on the simulated ESP32 and ESP32-S3 (the Xtensa code generator, the FPU's floats,
    /// compiler-rt's doubles and conversions, the runtime's 64-bit division).
    /// </summary>
    [Xtensa.XtensaTheory]
    [MemberData(nameof(XtensaSeeds))]
    public async Task A_random_program_prints_on_the_simulated_ESP32_and_ESP32_S3_what_dotnet_prints(int seed)
    {
        var source = FuzzPrograms.Make(seed, FuzzPrograms.Pc);
        foreach (var target in new[] { "esp32-devkitc", "esp32s3-devkitc" })
        {
            await PrintsWhatDotnetPrints(target, seed, source);
        }
    }

    [SdccTheory]
    [MemberData(nameof(Stm8Seeds))]
    public Task A_random_program_of_integers_and_floats_prints_on_the_simulated_STM8_in_chipsim_and_in_uCsim_what_dotnet_prints(
        int seed) => PrintsWhatDotnetPrintsOnTheStm8(seed, FuzzPrograms.Make(seed, FuzzPrograms.Stm8));

    [SdccTheory]
    [MemberData(nameof(Stm8IntegerSeeds))]
    public Task A_random_program_of_integers_prints_on_the_simulated_STM8_in_chipsim_and_in_uCsim_what_dotnet_prints(
        int seed) => PrintsWhatDotnetPrintsOnTheStm8(seed, FuzzPrograms.Make(seed, FuzzPrograms.Stm8Integers));

    /// <summary>The program on the simulated STM8S103 in chipsim, then in uCsim, each against .NET.</summary>
    private async Task PrintsWhatDotnetPrintsOnTheStm8(int seed, string source)
    {
        var dotnet = await PrintsWhatDotnetPrints("stm8s103-board", seed, source);
        if (UcsimStm8.Path is null)
        {
            return; // an SDCC without its simulator: chipsim's run is the check
        }

        // the same program on SDCC's own STM8 core
        var name = "Fuzz" + seed.ToString(CultureInfo.InvariantCulture);
        var (module, binary, skip) = BackendRun.BuildForChip(BackendTargets.Get("stm8s103-board").Load(), name, source,
            Path.Combine(_scratch, "ucsim"), UcsimStm8.ReportFile);
        Assert.True(skip is null, $"seed {seed} for uCsim: {skip?.Why}");
        var (output, failure, ended) = UcsimStm8.Run(binary!.Path, module!, TimeSpan.FromMinutes(2));
        Assert.True(failure is null && ended, $"seed {seed} in uCsim: {(failure is null ? "it did not end" : "stopped by " + failure)}");
        Same(dotnet, Encoding.UTF8.GetString(output), $"seed {seed} in uCsim", source);
    }

    /// <summary>Runs the program on <paramref name="target"/> and checks that it prints what .NET does; .NET's text.</summary>
    private async Task<string> PrintsWhatDotnetPrints(string target, int seed, string source)
    {
        var name = "Fuzz" + seed.ToString(CultureInfo.InvariantCulture);
        var outcome = await BackendRun.RunAsync(BackendTargets.Get(target), name, source, Path.Combine(_scratch, target));

        Assert.True(outcome.Skipped is null, $"seed {seed} on {target} is skipped: {outcome.Skipped}\n{outcome.Why}");
        var (run, dotnet) = (outcome.Run!, outcome.Dotnet!);
        Assert.True(run.ExitCode == 0, $"seed {seed} on {target}: {run}");
        Same(dotnet.Text, run.Text, $"seed {seed} on {target}", source);
        return dotnet.Text;
    }

    /// <summary>Checks that <paramref name="actual"/> is .NET's text, line by line, saying where it is not.</summary>
    private static void Same(string expected, string actual, string what, string source)
    {
        var (want, got) = (expected.Split('\n'), actual.Split('\n'));
        for (var line = 0; line < Math.Max(want.Length, got.Length); line++)
        {
            var (a, b) = (line < want.Length ? want[line] : "(nothing)", line < got.Length ? got[line] : "(nothing)");
            Assert.True(a == b, $"{what}, line {line + 1}: .NET prints {a.TrimEnd()}, ChipSharp {b.TrimEnd()}\n\n{source}");
        }
    }

    /// <summary>
    /// The seeds from <paramref name="first"/> to <paramref name="last"/> and the <paramref name="kept"/> ones, or
    /// CHIPSHARP_FUZZ_SEEDS's.
    /// </summary>
    private static TheoryData<int> Seeds(int first, int last, params int[] kept)
    {
        if (Environment.GetEnvironmentVariable("CHIPSHARP_FUZZ_SEEDS") is { } range && range.Split('-') is [var from, var to])
        {
            (first, last) = (int.Parse(from, CultureInfo.InvariantCulture), int.Parse(to, CultureInfo.InvariantCulture));
            kept = [];
        }

        var data = new TheoryData<int>();
        foreach (var seed in Enumerable.Range(first, last - first + 1).Concat(kept.Where(seed => seed < first || seed > last)))
        {
            data.Add(seed);
        }

        return data;
    }
}
