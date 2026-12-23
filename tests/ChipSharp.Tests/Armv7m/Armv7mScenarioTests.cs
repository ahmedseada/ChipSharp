// an Armv7mScenarioTheory's cases, one a row of scenarios.jsonl, are its discoverer's (Armv7mScenarioTheoryDiscoverer),
// not a data attribute's
#pragma warning disable xUnit1003

using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Stm32;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Armv7m;

/// <summary>
/// Every recorded Renode run of tests/scenarios/armv7m (its README says how they were recorded) run again in chipsim's
/// ARMv7-M chips, in this process, with the run's program, time, pins driven, bytes sent and core resets: the line it
/// stops with (expected/&lt;id&gt;.txt), its exit code (the row's exit), the events file the watches wrote
/// (expected/&lt;id&gt;.events.txt, whatever lines it has) and each serial port's bytes (expected/&lt;id&gt;.serial&lt;n&gt;.bin)
/// are Renode's, byte for byte; a case reports every one that differs, each with where. Each case is a row of
/// scenarios.jsonl, whatever rows it holds; a row of a machine chipsim has no chip for yet is skipped, saying so. The
/// programs are in the folder, built once, so the names and cases leave the boards' names out: a filter on a board's
/// name (a change to its runtime) does not run them; tools/test-map.json names this class for chipsim's ARMv7-M code
/// and the recordings. The cases run in parallel, each in a test collection of its own.
/// </summary>
public sealed class Armv7mScenarioTests
{
    private static readonly string Folder = Path.Combine(Repository.Root, "tests", "scenarios", "armv7m");

    [Armv7mScenarioTheory]
    public void A_recorded_Renode_run_stops_prints_and_writes_the_same_in_chipsim(string id)
    {
        var row = Rows().Single(row => Id(row) == id);
        var work = Directory.CreateTempSubdirectory($"chipsharp-armv7m-scenario-{id}-").FullName;
        try
        {
            var expected = row.GetProperty("expected");
            var files = Places(row, work);
            var (exitCode, output, errors) = Run(Arguments(row, files));
            output = Placeholders(output, files);
            errors = Placeholders(errors, files);

            var differences = new List<string>();
            var stop = Text(Path.Combine(Folder, expected.GetProperty("stop").GetString()!));
            if (stop != output)
            {
                differences.Add($"its standard output differs: {FirstDifference(stop, output)}");
            }

            if (errors.Length > 0)
            {
                differences.Add($"it wrote to the standard error: {errors}");
            }

            if (exitCode != ExitCode(row))
            {
                differences.Add($"it exited with {exitCode}, where Renode's run ended {row.GetProperty("exit").GetString()} ({ExitCode(row)})");
            }

            foreach (var (key, placeholder) in Outputs(row))
            {
                var path = files[placeholder];
                if (!File.Exists(path))
                {
                    differences.Add($"it wrote no {key} file");
                    continue;
                }

                var recorded = File.ReadAllBytes(Path.Combine(Folder, expected.GetProperty(key).GetString()!));
                var written = File.ReadAllBytes(path);
                if (!recorded.AsSpan().SequenceEqual(written))
                {
                    differences.Add($"its {key} file differs: " + (key == "events"
                        ? FirstDifference(Encoding.UTF8.GetString(recorded), Encoding.UTF8.GetString(written))
                        : $"from byte {written.AsSpan().CommonPrefixLength(recorded)} ({written.Length} bytes, recorded {recorded.Length})"));
                }
            }

            Assert.True(differences.Count == 0, $"tests/scenarios/armv7m {id} in chipsim:\n{string.Join("\n", differences)}");
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>The rows of scenarios.jsonl.</summary>
    internal static IEnumerable<JsonElement> Rows() =>
        File.ReadLines(Path.Combine(Folder, "scenarios.jsonl")).Where(line => line.Length > 0)
            .Select(line => JsonDocument.Parse(line).RootElement);

    internal static string Id(JsonElement row) => row.GetProperty("id").GetString()!;

    /// <summary>
    /// Null when chipsim has a chip for the row's machine; otherwise why the row cannot run (its case is skipped): a
    /// machine of a chip still to come (phase 3: the H743, the nRF52840), or a command chipsim does not have yet.
    /// </summary>
    internal static string? MissingChip(JsonElement row)
    {
        var machine = row.GetProperty("machine").GetString()!;
        return !Commands.TryGetValue(machine, out var command) ? $"chipsim has no {machine} chip yet (phase 3)"
            : !Stm32Run.IsCommand(command) ? $"chipsim has no {command} command yet (the machine {machine})"
            : null;
    }

    // the Renode machines chipsim runs, each with its command (chipsim <command> --board <machine>)
    private static readonly IReadOnlyDictionary<string, string> Commands = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["bluepill"] = "stm32f103",
        ["bluepill-usb"] = "stm32f103",
        ["blackpill-f411"] = "stm32f411",
        ["blackpill-f411-usb"] = "stm32f411",
    };

    /// <summary>
    /// The row's placeholders and the paths they stand for: {program}, the folder's program; {events} and each
    /// {serial&lt;n&gt;} the expected files name, files of the run's own folder; {input:send&lt;n&gt;}, each send's bytes.
    /// </summary>
    private static Dictionary<string, string> Places(JsonElement row, string work)
    {
        var places = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{program}"] = Path.Combine(Folder, row.GetProperty("program").GetString()!),
        };
        foreach (var (key, placeholder) in Outputs(row))
        {
            places[placeholder] = Path.Combine(work, key + (key == "events" ? ".txt" : ".bin"));
        }

        var n = 0;
        foreach (var send in row.GetProperty("sends").EnumerateArray())
        {
            places[$"{{input:send{++n}}}"] = Path.Combine(Folder, send.GetProperty("bytes").GetString()!);
        }

        return places;
    }

    /// <summary>The files the run writes and the recording has, each its key in the row's expected and its placeholder.</summary>
    private static IEnumerable<(string Key, string Placeholder)> Outputs(JsonElement row) =>
        row.GetProperty("expected").EnumerateObject().Select(file => file.Name)
            .Where(name => name == "events" || name.StartsWith("serial", StringComparison.Ordinal))
            .Select(name => (name, $"{{{name}}}"));

    /// <summary>
    /// chipsim's command line for the row (Stm32Run.Usage), its paths filled from <paramref name="places"/>: the command
    /// and the board of its machine, the program, the time Renode ran (the row's ms, not the test's askedMs), each pin
    /// driven by ChipSharp's number, each send's bytes from its file, each core reset, and the files to write.
    /// </summary>
    private static string[] Arguments(JsonElement row, IReadOnlyDictionary<string, string> places)
    {
        var machine = row.GetProperty("machine").GetString()!;
        List<string> arguments = [Commands[machine], places["{program}"], "--board", machine, "--ms", row.GetProperty("ms").GetRawText()];
        foreach (var input in row.GetProperty("inputs").EnumerateArray())
        {
            arguments.AddRange(["--input", string.Create(CultureInfo.InvariantCulture,
                $"{input.GetProperty("pin").GetInt32()}={input.GetProperty("level").GetString()}@{input.GetProperty("at").GetRawText()}ms")]);
        }

        var n = 0;
        foreach (var send in row.GetProperty("sends").EnumerateArray())
        {
            arguments.AddRange(["--send-file", string.Create(CultureInfo.InvariantCulture,
                $"{send.GetProperty("port").GetInt32()}={places[$"{{input:send{++n}}}"]}@{send.GetProperty("at").GetRawText()}ms")]);
        }

        // the core's resets, each a time in milliseconds (a number, or an object with its "at")
        if (row.TryGetProperty("resets", out var resets))
        {
            foreach (var reset in resets.EnumerateArray())
            {
                arguments.AddRange(["--reset", (reset.ValueKind == JsonValueKind.Object ? reset.GetProperty("at") : reset).GetRawText()]);
            }
        }

        foreach (var (key, placeholder) in Outputs(row))
        {
            arguments.AddRange(key == "events" ? ["--events", places[placeholder]] : ["--serial", $"{key["serial".Length..]}={places[placeholder]}"]);
        }

        return [.. arguments];
    }

    /// <summary>The exit code chipsim gives for how the row's Renode run ended.</summary>
    private static int ExitCode(JsonElement row) => row.GetProperty("exit").GetString() switch
    {
        "Finished" or "TimeUp" => 0,
        "Failed" => 3,
        var other => throw new InvalidDataException($"tests/scenarios/armv7m {Id(row)}: no exit named {other}"),
    };

    /// <summary>chipsim's command, in this process, its lines ending in \n.</summary>
    private static (int ExitCode, string Output, string Errors) Run(string[] arguments)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        using var errors = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var exitCode = Simulation.Command(arguments, output, errors);
        return (exitCode, output.ToString(), errors.ToString());
    }

    /// <summary><paramref name="text"/> with each path of <paramref name="places"/> put back as its placeholder, the longest first.</summary>
    private static string Placeholders(string text, IReadOnlyDictionary<string, string> places) =>
        places.OrderByDescending(place => place.Value.Length)
            .Aggregate(text, (replaced, place) => replaced.Replace(place.Value, place.Key, StringComparison.Ordinal));

    /// <summary>A recorded text file, as UTF-8.</summary>
    private static string Text(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    /// <summary>The first line where the two differ, with both lines.</summary>
    private static string FirstDifference(string recorded, string actual)
    {
        var a = recorded.Split('\n');
        var b = actual.Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var left = i < a.Length ? a[i] : "(none)";
            var right = i < b.Length ? b[i] : "(none)";
            if (left != right)
            {
                return $"line {i + 1} of {b.Length} (recorded {a.Length}): recorded '{left}', chipsim '{right}'";
            }
        }

        return "none";
    }
}

/// <summary>
/// A recorded ARMv7-M run's theory: a case for each row of tests/scenarios/armv7m/scenarios.jsonl, its id the one
/// argument, each in a test collection of its own so that the cases run in parallel; a row of a machine chipsim has no
/// chip for yet is skipped with that reason (<see cref="Armv7mScenarioTests.MissingChip"/>).
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Armv7m.Armv7mScenarioTheoryDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class Armv7mScenarioTheoryAttribute : TheoryAttribute;

/// <summary>Finds an <see cref="Armv7mScenarioTheoryAttribute"/> test's cases.</summary>
public sealed class Armv7mScenarioTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    public override IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute)
    {
        foreach (var row in Armv7mScenarioTests.Rows())
        {
            object[] data = [Armv7mScenarioTests.Id(row)];
            var method = OwnCollection.For(testMethod, OwnCollection.Key(data));
            var cases = Armv7mScenarioTests.MissingChip(row) is { } reason
                ? CreateTestCasesForSkippedDataRow(discoveryOptions, method, theoryAttribute, data, reason)
                : CreateTestCasesForDataRow(discoveryOptions, method, theoryAttribute, data);
            foreach (var testCase in cases)
            {
                yield return testCase;
            }
        }
    }
}
