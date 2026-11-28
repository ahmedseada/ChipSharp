using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// What ChipSharp's IEEE 754 float routines cost on SDCC's chips, against SDCC's own (<c>"c": { "floatRoutines":
/// "sdcc" }</c>), each program built both ways: the flash of each operation on the STM8S103 (a program that does it
/// once, less one that does none), and of every program of the corpora that uses floats; a program without floats
/// takes the same both ways (the toolchain compiles no routine for it). On the PFS154 a float sum fits neither way.
/// The numbers are in the README.
/// </summary>
public sealed class SdccFloatCostTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Each operation of floats, as a C# statement on the volatile floats x and y, the int i and the long l.</summary>
    private static readonly (string Name, string Statement)[] Operations =
    [
        ("x + y", "r = x + y;"),
        ("x - y", "r = x - y;"),
        ("x * y", "r = x * y;"),
        ("x / y", "r = x / y;"),
        ("x < y", "b = x < y;"),
        ("x == y", "b = x == y;"),
        ("(int)x", "i = (int)x;"),
        ("(float)i", "r = i;"),
        ("(long)x", "l = (long)x;"),
        ("(float)l", "r = l;"),
        ("+ - * / <", "r = x + y; r = r - x; r = r * y; r = r / x; b = r < y;"),
        ("all of them", "r = x + y; r = r - x; r = r * y; r = r / x; b = r < y; b = r == x; i = (int)r; r = i; l = (long)r; r = l;"),
    ];

    private static string Program(string statement) => $$"""
        using System;

        static class Program
        {
            static volatile float x = 1.5f, y = 2.25f, r;
            static volatile int i = 7;
            static volatile bool b;
            static long l = 9;

            static void Main()
            {
                {{statement}}
                Console.WriteLine(i);
            }
        }
        """;

    [SdccFact]
    public void Each_float_operation_costs_flash_on_the_STM8_with_either_routines()
    {
        var ieee = BackendTargets.Get("stm8s103-board").Load();
        var sdcc = CSdcc.WithC(ieee, SdccSettings.FloatRoutinesKey, "sdcc");
        ulong Flash(TargetDescription target, string name, string statement)
        {
            var (_, binary, skip) = BackendRun.BuildForChip(target, name, Program(statement), Path.Combine(_scratch, name));
            Assert.True(skip is null, skip?.Why);
            return SdccMemoryUse.Read(binary!, target).CodeUsed;
        }

        var (none, noneSdcc) = (Flash(ieee, "none", ""), Flash(sdcc, "none-sdcc", ""));
        Assert.Equal(none, noneSdcc); // no float operation: no routine of either
        output.WriteLine($"{"operation",-14} {"IEEE",6} {"SDCC's",6}   (bytes of flash beyond a program without it, {none})");
        var results = Operations.Select((operation, n) =>
        {
            var name = "op" + n.ToString(CultureInfo.InvariantCulture);
            return (operation.Name, Ieee: Flash(ieee, name, operation.Statement) - none,
                Sdcc: Flash(sdcc, name + "-sdcc", operation.Statement) - none);
        }).ToList();
        foreach (var (name, withIeee, withSdcc) in results)
        {
            output.WriteLine($"{name,-14} {withIeee,6} {withSdcc,6}");
        }

        // the routines share their rounding: all of them together cost less than SDCC's do apart from the first
        var all = results[^1];
        Assert.True(all.Ieee < all.Sdcc + 1_024, $"all of them: {all.Ieee} bytes with IEEE routines, {all.Sdcc} with SDCC's");
    }

    [SdccFact]
    [RunsLong]
    public async Task The_programs_of_the_corpora_that_use_floats_cost_flash_on_the_STM8_with_either_routines()
    {
        var ieee = BackendTargets.Get("stm8s103-board").Load();
        var sdcc = CSdcc.WithC(ieee, SdccSettings.FloatRoutinesKey, "sdcc");
        var sizes = await Concurrently.SelectAsync(ConformancePrograms.All, program => Task.Run(() =>
        {
            var file = program.Name.Replace('/', '_');
            var (_, withIeee, _) = BackendRun.BuildForChip(ieee, file, program.Source, Path.Combine(_scratch, "ieee", file));
            var (_, withSdcc, _) = BackendRun.BuildForChip(sdcc, file, program.Source, Path.Combine(_scratch, "sdcc", file));
            return withIeee is null || withSdcc is null
                ? ((string Name, ulong Ieee, ulong Sdcc)?)null
                : (program.Name, SdccMemoryUse.Read(withIeee, ieee).CodeUsed, SdccMemoryUse.Read(withSdcc, sdcc).CodeUsed);
        }));

        var built = sizes.OfType<(string Name, ulong Ieee, ulong Sdcc)>().ToList();
        var floats = built.Where(size => size.Ieee != size.Sdcc).ToList();
        foreach (var (name, withIeee, withSdcc) in floats)
        {
            output.WriteLine($"{name,-32} {withIeee,6} {withSdcc,6} {(long)withIeee - (long)withSdcc,6:+0;-0}");
        }

        output.WriteLine($"{floats.Count} of the {built.Count} programs that fit the STM8 use floats");
        Assert.Contains(floats, size => size.Name == "Chips/Floats");
        Assert.All(floats, size => Assert.True(size.Ieee <= ieee.Memory["flash"].Size, size.Name));
    }

    /// <summary>
    /// One float sum, built as chipsharp build builds it for the PFS154 (its runtime, 48 bytes for the stack): its
    /// variables take more than the chip's 128 bytes of RAM with either routines, as SDCC's pdk14 port keeps the
    /// variables of a function that calls another at fixed addresses. The target that keeps SDCC's own routines is a
    /// board file of the tests' that inherits pfs154-bare, as a user's would.
    /// </summary>
    [SdccFact]
    public void On_the_PFS154_a_float_sum_does_not_fit_its_128_bytes_of_RAM_with_either_routines()
    {
        var targets = TargetsWithSdccFloats();
        var folder = Path.Combine(_scratch, "pfs154");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Sum.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile float x = 1.5f, y = 2.25f;

                static void Main()
                {
                    Pin.Output(4);
                    Pin.Write(4, x + y > 3f);
                }
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Sum"));

        foreach (var target in new[] { "pfs154-bare", "pfs154-sdcc-floats" })
        {
            var failure = Assert.Throws<ChipSharpException>(() => ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = target,
                TargetsFolder = targets,
                OutputFolder = Path.Combine(folder, target),
            }));
            output.WriteLine($"{target}: {failure.Message}");
            Assert.StartsWith($"Sum does not fit in target '{target}': its variables (", failure.Message, StringComparison.Ordinal);
            Assert.Contains("bytes more than the target's 128 bytes", failure.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The shipped targets, and two boards of the tests' that keep SDCC's own float routines: pfs154-sdcc-floats and
    /// stm8s103-sdcc-floats, which inherit pfs154-bare and stm8s103-board.
    /// </summary>
    private string TargetsWithSdccFloats()
    {
        var folder = Path.Combine(_scratch, "targets");
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        foreach (var file in Directory.EnumerateFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        foreach (var (name, inherits) in new[] { ("pfs154-sdcc-floats", "pfs154-bare"), ("stm8s103-sdcc-floats", "stm8s103-board") })
        {
            File.WriteAllText(Path.Combine(folder, "board", name + ".json"), $$"""
                {
                  // {{inherits}} with SDCC's own float routines, which are not IEEE 754's
                  "name": "{{name}}",
                  "inherits": "{{inherits}}",
                  "c": { "floatRoutines": "sdcc" }
                }
                """);
        }

        return folder;
    }
}
