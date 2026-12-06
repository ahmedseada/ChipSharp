using System.Collections.Concurrent;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Collections;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;
using Xunit.Sdk;

// a CatchChipTheory's cases, one per chip and program, are its discoverer's (CatchChipTheoryDiscoverer)
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Catch;

/// <summary>
/// The programs of <see cref="CatchPrograms"/> on every chip with a heap, built as chipsharp build builds them and run in
/// its simulator: the conformance suite's adapters (rp2040js for the Pico, rp2350js for the RP2350-Zero, chipsim for the
/// ESP32-C3, C5, C6, the ESP32 and the ESP32-S3, Espressif's QEMU for the ESP32, the ESP32-S3, the C3 and the C6, Renode
/// for the Blue Pill, the Black Pill and the nRF52840), and chipsim's esp8266 for the D1 Mini. Each must print on its
/// console exactly what the same program prints on .NET, and end; and a failure of a hardware API (a PWM output on a pin
/// the chip has not) is caught as the ArgumentException it is; an exception no catch takes stops the chip with what it
/// always printed there. The boards without a heap refuse a catch (CatchCheckTests): no case runs there.
/// </summary>
public sealed class CatchSimulatorTests : IDisposable
{
    /// <summary>A program that catches a hardware API's failure, which the PC cannot run: the same on every chip.</summary>
    internal const string Hardware = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static int NoPin = 200;

            static void Main()
            {
                try
                {
                    Pwm.Output(NoPin, 1000);
                    Console.WriteLine("not here");
                }
                catch (ArgumentException e)
                {
                    Console.WriteLine("no pin: " + (e.Message.Length > 0));
                }

                Console.WriteLine("done");
            }
        }
        """;

    private const string HardwarePrints = "no pin: True\r\ndone\r\n";

    /// <summary>What each program prints on .NET, by name: run once, for every chip.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> DotnetPrints = new(StringComparer.Ordinal);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Every program run on the chips, by name: the corpus, then <see cref="Hardware"/>.</summary>
    internal static IReadOnlyList<string> Programs { get; } = [.. CatchPrograms.All.Select(program => program.Name), nameof(Hardware)];

    public static TheoryData<string> ProgramNames => [.. Programs];

    /// <summary>The programs of <see cref="CatchPrograms.Uncaught"/>, by name.</summary>
    internal static IReadOnlyList<string> UncaughtPrograms { get; } = [.. CatchPrograms.Uncaught.Select(program => program.Name)];

    public static TheoryData<string> UncaughtNames => [.. UncaughtPrograms];

    [CatchChipTheory]
    public async Task Each_program_prints_on_the_chip_what_dotnet_prints(string chip, string program)
    {
        var simulator = ChipSimulators.Get(chip);
        var (source, expected) = await ProgramAsync(program);
        var image = simulator.Build(source, program, Path.Combine(_scratch, "chip"));

        var run = await simulator.RunAsync(image, new ChipStimulus(20_000));

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        Assert.Equal(expected, Encoding.UTF8.GetString(run.SerialOf(simulator.ConsolePort)));
    }

    /// <summary>The same on the D1 Mini (the ESP8266: Xtensa with call0), in chipsim's esp8266.</summary>
    [XtensaTheory]
    [MemberData(nameof(ProgramNames))]
    public async Task Each_program_prints_on_the_d1_mini_what_dotnet_prints(string program)
    {
        var (source, expected) = await ProgramAsync(program);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = BuildForD1Mini(source, program), Milliseconds = 20_000 });

        Assert.True(run.ExitCode == 0 && run.Stopped.Contains("the program has finished", StringComparison.Ordinal), run.ToString());
        Assert.Equal(expected, Encoding.UTF8.GetString(run.Serial));
    }

    /// <summary>
    /// An exception no catch takes (another type, a failure of the runtime, one thrown in a catch, one a filter says no
    /// to) stops the chip as in a program without a catch: what came before, then .NET's words up to the stack trace on
    /// the console, and the failure stop, with no finally run.
    /// </summary>
    [CatchChipTheory(uncaught: true)]
    public async Task An_exception_no_catch_takes_stops_the_chip_as_without_a_catch(string chip, string program)
    {
        var simulator = ChipSimulators.Get(chip);
        var (source, expected) = await UncaughtAsync(program);
        var image = simulator.Build(source, program, Path.Combine(_scratch, "chip"));

        var run = await simulator.RunAsync(image, new ChipStimulus(5_000));

        Assert.True(run.Stop == ChipStop.Failed, run.ToString());
        Assert.Equal(expected, Encoding.UTF8.GetString(run.SerialOf(simulator.ConsolePort)));
    }

    /// <summary>The same on the D1 Mini.</summary>
    [XtensaTheory]
    [MemberData(nameof(UncaughtNames))]
    public async Task An_exception_no_catch_takes_stops_the_d1_mini_as_without_a_catch(string program)
    {
        var (source, expected) = await UncaughtAsync(program);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = BuildForD1Mini(source, program), Milliseconds = 5_000 });

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Equal(expected, Encoding.UTF8.GetString(run.Serial));
    }

    /// <summary>The program called <paramref name="name"/> and what it must print: .NET's output, or <see cref="HardwarePrints"/>.</summary>
    private async Task<(string Source, string Expected)> ProgramAsync(string name)
    {
        if (name == nameof(Hardware))
        {
            return (Hardware, HardwarePrints);
        }

        var source = CatchPrograms.Source(name);
        var folder = Path.Combine(_scratch, "dotnet");
        var expected = await DotnetPrints.GetOrAdd(name, _ => new(async () =>
            (await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, folder)).Text)).Value;
        return (source, expected);
    }

    /// <summary>
    /// The program of <see cref="CatchPrograms.Uncaught"/> called <paramref name="name"/>, and what a chip's console shows
    /// of it: "start", then what .NET writes to standard error without its stack trace (.NET's finally blocks print after
    /// that, a chip's run none).
    /// </summary>
    private async Task<(string Source, string Expected)> UncaughtAsync(string name)
    {
        var source = CatchPrograms.Uncaught.Single(program => program.Name == name).Source;
        var folder = Path.Combine(_scratch, "dotnet");
        var expected = await DotnetPrints.GetOrAdd("uncaught " + name, _ => new(async () =>
        {
            var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, folder, failing: true);
            return "start\r\n" + CollectionProgramTests.WithoutStackTrace(dotnet.Errors);
        })).Value;
        return (source, expected);
    }

    /// <summary><paramref name="source"/> built for the D1 Mini as chipsharp build builds it: its flash image.</summary>
    private string BuildForD1Mini(string source, string name)
    {
        var dll = Path.Combine(_scratch, name + ".dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "d1-mini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "d1-mini"),
        }).OutputPath;
    }
}

/// <summary>
/// A test of <see cref="CatchSimulatorTests"/>: one case per chip with a heap of the conformance suite's adapters
/// (<see cref="ChipSimulators"/>) and per program (<see cref="CatchSimulatorTests.Programs"/>, or with
/// <paramref name="uncaught"/> <see cref="CatchSimulatorTests.UncaughtPrograms"/>), with the adapter's name and the
/// program's as its arguments, each in a test collection of its own; skipped with the adapter's reason where its
/// simulator or tools are not on this machine.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Catch.CatchChipTheoryDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class CatchChipTheoryAttribute(bool uncaught = false) : TheoryAttribute
{
    /// <summary>True for the programs an exception stops (<see cref="CatchSimulatorTests.UncaughtPrograms"/>).</summary>
    public bool Uncaught { get; } = uncaught;
}

/// <summary>Finds a <see cref="CatchChipTheoryAttribute"/> test's cases.</summary>
public sealed class CatchChipTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    public override IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute)
    {
        var uncaught = theoryAttribute is IReflectionAttributeInfo { Attribute: CatchChipTheoryAttribute theory }
            ? theory.Uncaught
            : theoryAttribute.GetConstructorArguments().FirstOrDefault() is true;
        foreach (var chip in ChipSimulators.All.Where(chip => chip.TargetExists && chip.Description.HasHeap))
        {
            foreach (var program in uncaught ? CatchSimulatorTests.UncaughtPrograms : CatchSimulatorTests.Programs)
            {
                object[] row = [chip.CaseName, program];
                var method = OwnCollection.For(testMethod, OwnCollection.Key(row));
                var cases = chip.Missing is { } reason
                    ? CreateTestCasesForSkippedDataRow(discoveryOptions, method, theoryAttribute, row, reason)
                    : CreateTestCasesForDataRow(discoveryOptions, method, theoryAttribute, row);
                foreach (var testCase in cases)
                {
                    yield return testCase;
                }
            }
        }
    }
}
