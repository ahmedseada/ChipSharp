using System.Reflection;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The conformance suite (tests/ChipSharp.Tests/Conformance) on the ESP32-C6 SuperMini alone: each of its cases whose needs
/// the board's target has (<see cref="ChipTheoryAttribute"/>), run on the C6's adapters, chipsim's
/// (<c>esp32c6-supermini</c>, every case) and Espressif's QEMU's (<c>esp32c6-supermini+qemu</c>, the console's output), as
/// the suite's own theories run them on every chip; here so that the C6's cases run without every other chip's.
/// </summary>
public sealed class Esp32c6ConformanceTests
{
    private static readonly Type[] Suites =
    [
        typeof(PinConformanceTests), typeof(SerialConformanceTests), typeof(TimingConformanceTests),
        typeof(PeripheralConformanceTests), typeof(PinPullLinkTests),
    ];

    /// <summary>Each case of the suite the adapter runs: the adapter's name, the suite's class and the case's method.</summary>
    public static TheoryData<string, string, string> Cases()
    {
        var cases = new TheoryData<string, string, string>();
        foreach (var name in (string[])["esp32c6-supermini", "esp32c6-supermini+qemu"])
        {
            var chip = ChipSimulators.Get(name);
            foreach (var suite in Suites)
            {
                foreach (var method in suite.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (method.GetCustomAttribute<ChipTheoryAttribute>() is { } theory && theory.Needs.All(chip.Has)
                        && chip.Runs(method.Name))
                    {
                        cases.Add(name, suite.Name, method.Name);
                    }
                }
            }
        }

        return cases;
    }

    [PicoTheory]
    [MemberData(nameof(Cases))]
    public async Task Each_case_of_the_suite_passes_on_the_C6(string chip, string suite, string test)
    {
        var adapter = ChipSimulators.Get(chip);
        var type = Suites.Single(t => t.Name == suite);
        var method = type.GetMethod(test)!;
        if (adapter.MissingFor(test, method.GetCustomAttribute<ChipTheoryAttribute>()!.Needs) is { } missing)
        {
            Assert.Fail(missing);
        }

        var instance = (IDisposable)Activator.CreateInstance(type)!;
        try
        {
            var result = method.Invoke(instance, [chip]);
            if (result is Task task)
            {
                await task;
            }
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
        }
        finally
        {
            instance.Dispose();
        }
    }
}
