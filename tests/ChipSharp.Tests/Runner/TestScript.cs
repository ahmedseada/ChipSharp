using System.Diagnostics;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Runner;

/// <summary>Runs tools/test.ps1 with Windows PowerShell, as docs/contributing/tests.md says to, and gives what it
/// wrote.</summary>
internal static class TestScript
{
    /// <summary>tools/test.ps1.</summary>
    public static string Path { get; } = System.IO.Path.Combine(Repository.Root, "tools", "test.ps1");

    /// <summary>The configuration these tests were built in (their folder's, bin/&lt;configuration&gt;/net10.0).</summary>
    public static string Configuration { get; } =
        new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar)).Parent!.Name;

    /// <summary>
    /// Runs test.ps1 with <paramref name="arguments"/> and these environment variables (a null value takes one away),
    /// without the test run's own CHIPSHARP_ and MSBuild settings; gives its exit code and its output and errors.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyDictionary<string, string?> environment,
        params string[] arguments)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = Repository.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in (string[])["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path, .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in start.Environment.Keys
                     .Where(key => key.StartsWith("CHIPSHARP_", StringComparison.OrdinalIgnoreCase)
                         || key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        using var process = Process.Start(start)!;

        // nothing to read: Windows PowerShell given the test run's own input can wait on it before it ends
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"test.ps1 {string.Join(' ', arguments)} took more than five minutes.");
        }

        return (process.ExitCode, (await output) + (await errors));
    }

    /// <summary>
    /// What test.ps1 -Explain says each of <paramref name="files"/> needs: by file, its texts, or null for every test
    /// (with whether a rule says so or none matched); and the filter it would run.
    /// </summary>
    public static async Task<(IReadOnlyDictionary<string, (IReadOnlyList<string>? Texts, bool Matched)> Files, string? Filter)>
        ExplainAsync(params string[] files)
    {
        var (exitCode, output) = await RunAsync(new Dictionary<string, string?>(), "-Explain", "-Files", string.Join(',', files));
        Assert.True(exitCode == 0, output);
        var lines = output.Split('\n', StringSplitOptions.TrimEntries);
        var byFile = new Dictionary<string, (IReadOnlyList<string>?, bool)>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var arrow = line.IndexOf("  ->  ", StringComparison.Ordinal);
            if (arrow < 0)
            {
                continue;
            }

            var file = line[..arrow];
            var needs = line[(arrow + 6)..];
            byFile[file] = needs.StartsWith("every test", StringComparison.Ordinal)
                ? (null, !needs.Contains("no rule matches", StringComparison.Ordinal))
                : (needs == "no tests of its own" ? [] : needs.Split(", "), true);
        }

        var filter = lines.Single(line => line.StartsWith("CHIPSHARP_FILTER=", StringComparison.Ordinal) || line == "every test");
        return (byFile, filter == "every test" ? null : filter["CHIPSHARP_FILTER=".Length..]);
    }
}
