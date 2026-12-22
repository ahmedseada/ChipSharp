using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// Every run of tests/scenarios/avr, recorded from tools/avr-sim/run.mjs (its README says how), run again in chipsim's
/// AVR chips with the same options: what it prints, its exit code and every file it writes (USART0's bytes, the USB
/// console's, the EEPROM) are the recording's, byte for byte. A row's paths are placeholders ({program}, {usart0},
/// {input:send5}, ...), filled here with this machine's and put back in what the run printed.
/// </summary>
public sealed class AvrScenarioTests
{
    private static readonly string Folder = Path.Combine(Repository.Root, "tests", "scenarios", "avr");

    public static TheoryData<string> Ids { get; } = [.. Rows().Select(row => row.GetProperty("id").GetString()!)];

    [Theory]
    [MemberData(nameof(Ids))]
    public void A_recorded_run_prints_and_writes_the_same_in_chipsim(string id)
    {
        var row = Rows().Single(row => row.GetProperty("id").GetString() == id);
        var work = Directory.CreateTempSubdirectory($"chipsharp-avr-scenario-{id}-").FullName;
        try
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["{program}"] = Path.Combine(Folder, row.GetProperty("program").GetString()!),
                ["{usart0}"] = Path.Combine(work, "usart0.bin"),
                ["{usb-file}"] = Path.Combine(work, "usb-file.bin"),
                ["{eeprom-file}"] = Path.Combine(work, "eeprom.bin"),
            };
            foreach (var input in row.GetProperty("inputs").EnumerateObject())
            {
                var path = Path.Combine(Folder, input.Value.GetString()!);
                if (input.Name == "eeprom-file")
                {
                    File.Copy(path, files["{eeprom-file}"]); // the run writes it back: a copy, not the recording
                }
                else
                {
                    files[$"{{input:{input.Name}}}"] = path;
                }
            }

            string[] arguments =
            [
                row.GetProperty("chip").GetString()!,
                .. row.GetProperty("args").EnumerateArray().Select(argument => Fill(argument.GetString()!, files)),
            ];
            var (exitCode, output, errors) = Run(arguments);
            output = Placeholders(output, files);
            errors = Placeholders(errors, files);

            var expected = row.GetProperty("expected");
            var printed = Text(Path.Combine(Folder, expected.GetProperty("stdout").GetString()!));
            Assert.True(printed == output, $"Scenario {id} printed other lines: {FirstDifference(printed, output)}");
            Assert.Equal(row.GetProperty("exit").GetInt32(), exitCode);
            if (expected.TryGetProperty("stderr", out var stderr))
            {
                // run.mjs's message after "run.mjs: ", chipsim's after "chipsim: ": the same words; the usage line under
                // it is each program's own
                Assert.Equal(Message(Text(Path.Combine(Folder, stderr.GetString()!)), "run.mjs: "), Message(errors, "chipsim: "));
            }

            foreach (var (key, placeholder) in new[] { ("usart0", "{usart0}"), ("usb-file", "{usb-file}"), ("eeprom-file", "{eeprom-file}") })
            {
                if (expected.TryGetProperty(key, out var file))
                {
                    Assert.True(File.Exists(files[placeholder]), $"Scenario {id} wrote no {key} file.");
                    Assert.True(File.ReadAllBytes(Path.Combine(Folder, file.GetString()!)).AsSpan()
                        .SequenceEqual(File.ReadAllBytes(files[placeholder])), $"Scenario {id} wrote other {key} bytes.");
                }
            }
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

    /// <summary>chipsim's command, in this process, its lines ending in \n as Node writes run.mjs's.</summary>
    internal static (int ExitCode, string Output, string Errors) Run(string[] arguments)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        using var errors = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var exitCode = Simulation.Command(arguments, output, errors);
        return (exitCode, output.ToString(), errors.ToString());
    }

    /// <summary><paramref name="text"/> with each placeholder of <paramref name="files"/> replaced by its path.</summary>
    internal static string Fill(string text, IReadOnlyDictionary<string, string> files) =>
        files.Aggregate(text, (filled, file) => filled.Replace(file.Key, file.Value, StringComparison.Ordinal));

    /// <summary><paramref name="text"/> with each path of <paramref name="files"/> put back as its placeholder, the longest first.</summary>
    internal static string Placeholders(string text, IReadOnlyDictionary<string, string> files) =>
        files.OrderByDescending(file => file.Value.Length)
            .Aggregate(text, (replaced, file) => replaced.Replace(file.Value, file.Key, StringComparison.Ordinal));

    /// <summary>A recorded text file, as UTF-8.</summary>
    internal static string Text(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    /// <summary>The first line where the two differ, with both lines.</summary>
    internal static string FirstDifference(string expected, string actual)
    {
        var a = expected.Split('\n');
        var b = actual.Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var left = i < a.Length ? a[i] : "(none)";
            var right = i < b.Length ? b[i] : "(none)";
            if (left != right)
            {
                return $"line {i + 1}: recorded '{left}', chipsim '{right}'";
            }
        }

        return "none";
    }

    private static string Message(string errors, string prefix)
    {
        var first = errors.Split('\n')[0];
        return first.StartsWith(prefix, StringComparison.Ordinal) ? first[prefix.Length..] : first;
    }
}
