// The traces compared case by case: a case is identical when every line is (each step's state, the range resets, the
// memory hashes). For a case that differs, its first difference: the step, the line before it, and the fields that
// differ, Renode's then the core's.
using System.Globalization;

namespace ArmV7MDiff;

internal static class Compare
{
    /// <summary>The line step.py writes when Renode's machine stopped (a CPU abort) during a case.</summary>
    public const string AbortLine = "X Renode aborted";

    public static int Run(string renodePath, string chipsimPath, TextWriter report)
    {
        var renode = Blocks(renodePath);
        var chipsim = Blocks(chipsimPath);
        int identical = 0, differ = 0, aborted = 0, steps = 0;
        foreach (var (name, whole) in renode)
        {
            // a case Renode aborted on (its CPU stopped the machine: README.md) is compared up to there
            var abort = whole.FindIndex(line => line.StartsWith(AbortLine, StringComparison.Ordinal));
            var expected = abort < 0 ? whole : whole.Take(abort).ToList();
            steps += expected.Count(line => line.StartsWith("S ", StringComparison.Ordinal)) - 1;
            if (!chipsim.TryGetValue(name, out var actual))
            {
                report.WriteLine($"{name}: missing on the C# side");
                differ++;
                continue;
            }

            var at = 0;
            while (at < expected.Count && at < actual.Count && expected[at] == actual[at])
            {
                at++;
            }

            if (at == expected.Count && (at == actual.Count || abort >= 0))
            {
                if (abort >= 0)
                {
                    aborted++;
                    report.WriteLine($"{name}: Renode aborted after line {at}, identical before");
                    continue;
                }

                identical++;
                continue;
            }

            differ++;
            var left = at < expected.Count ? expected[at] : "(none)";
            var right = at < actual.Count ? actual[at] : "(none)";
            report.WriteLine($"{name}: differs at line {at}");
            if (at > 0)
            {
                report.WriteLine("  before:  " + expected[at - 1]);
            }

            report.WriteLine("  renode:  " + left);
            report.WriteLine("  chipsim: " + right);
            report.WriteLine("  fields:  " + Fields(left, right));
        }

        report.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{renode.Count} cases, {steps} steps: {identical} identical, {differ} differ")
            + (aborted > 0 ? string.Create(CultureInfo.InvariantCulture, $", {aborted} Renode aborted (identical before)") : ""));
        return differ == 0 ? 0 : 1;
    }

    // the fields of two state lines that differ, by name (r0 to r15 by number)
    private static string Fields(string left, string right)
    {
        var a = left.Split(' ');
        var b = right.Split(' ');
        var names = new List<string>();
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : "";
            var y = i < b.Length ? b[i] : "";
            if (x == y)
            {
                continue;
            }

            var label = i is >= 2 and < 18 ? "r" + (i - 2).ToString(CultureInfo.InvariantCulture) + "=" : "";
            names.Add($"{label}{x} / {label}{y}");
        }

        return string.Join("; ", names);
    }

    private static Dictionary<string, List<string>> Blocks(string path)
    {
        var blocks = new Dictionary<string, List<string>>();
        List<string>? block = null;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("CASE ", StringComparison.Ordinal))
            {
                blocks[line[5..]] = block = [];
            }
            else if (line != "END")
            {
                block?.Add(line);
            }
        }

        return blocks;
    }
}
