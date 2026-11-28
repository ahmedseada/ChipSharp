using System.Globalization;

namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// How a test run reports, from the environment the tests run in (tools/test.ps1 sets these; any <c>dotnet test</c>
/// honours them):
/// <list type="bullet">
/// <item><c>CHIPSHARP_FILTER=esp32c5|sdcc</c>: only the tests whose group or name contains one of the texts (<see cref="TestFilter"/>);</item>
/// <item><c>CHIPSHARP_TIMEOUT=300</c>: a test still running after this many seconds is reported as HANG and the run stops;</item>
/// <item><c>CHIPSHARP_TEST_PROGRESS=1</c>: the progress line (share done, tests a second, time left, counts, the test running);</item>
/// <item><c>CHIPSHARP_TEST_FAILURES_ONLY=1</c>: no PASS lines, only FAIL, HANG and SKIP and the summary;</item>
/// <item><c>CHIPSHARP_TEST_FAILURES_FILE=test-output/fails.txt</c>: the header, FAIL and HANG lines and the summary also go
/// there as they happen (a relative path is the repository's);</item>
/// <item><c>CHIPSHARP_TRACE=1</c>: a FAIL line has the stack trace too;</item>
/// <item><c>CHIPSHARP_TEST_LIST=1</c> (test.ps1's --list): finding the tests writes the name of each the filter keeps;</item>
/// <item><c>CHIPSHARP_TEST_PIPE=name</c>: the named pipe test.ps1 shows the lines from (<see cref="RunOutput"/>).</item>
/// </list>
/// </summary>
internal sealed record RunSettings
{
    public IReadOnlyList<string>? Filters { get; init; }

    public int? TimeoutSeconds { get; init; }

    public bool Progress { get; init; }

    public bool FailuresOnly { get; init; }

    public string? FailuresFile { get; init; }

    public bool Trace { get; init; }

    public bool List { get; init; }

    public string? Pipe { get; init; }

    /// <summary>Whether a run reports at all: with nowhere to write and no timeout, the tests run as xunit runs them.</summary>
    public bool Reports => Pipe is not null || FailuresFile is not null || TimeoutSeconds is not null;

    /// <summary>The settings of this process, read once.</summary>
    public static RunSettings Current { get; } = FromEnvironment(Environment.GetEnvironmentVariable);

    /// <summary>The settings from these variables (<paramref name="variable"/> gives a variable's value, null when unset).</summary>
    public static RunSettings FromEnvironment(Func<string, string?> variable) => new()
    {
        Filters = TestFilter.Parse(variable("CHIPSHARP_FILTER")),
        TimeoutSeconds = variable("CHIPSHARP_TIMEOUT") is { Length: > 0 } timeout
            ? int.TryParse(timeout, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
                ? seconds
                : throw new InvalidOperationException($"CHIPSHARP_TIMEOUT={timeout} is not a number of seconds.")
            : null,
        Progress = Flag(variable, "CHIPSHARP_TEST_PROGRESS"),
        FailuresOnly = Flag(variable, "CHIPSHARP_TEST_FAILURES_ONLY"),
        FailuresFile = variable("CHIPSHARP_TEST_FAILURES_FILE") is { Length: > 0 } file ? InRepository(file) : null,
        Trace = Flag(variable, "CHIPSHARP_TRACE"),
        List = Flag(variable, "CHIPSHARP_TEST_LIST"),
        Pipe = variable("CHIPSHARP_TEST_PIPE") is { Length: > 0 } pipe ? pipe : null,
    };

    /// <summary>A switch: 1 or true on, 0, false or unset off; anything else is refused, naming it.</summary>
    private static bool Flag(Func<string, string?> variable, string name) => variable(name) switch
    {
        null or "" or "0" or "false" or "False" => false,
        "1" or "true" or "True" => true,
        var other => throw new InvalidOperationException($"{name}={other} is not 1, true, 0 or false."),
    };

    /// <summary>A path as given, a relative one from the repository's folder (the first above the tests with ChipSharp.slnx).</summary>
    private static string InRepository(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "ChipSharp.slnx")))
            {
                return Path.GetFullPath(Path.Combine(folder.FullName, path));
            }
        }

        return Path.GetFullPath(path);
    }
}
