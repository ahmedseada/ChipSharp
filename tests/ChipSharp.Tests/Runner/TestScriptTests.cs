using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// tools/test.ps1 end to end, with the tests as built (-NoBuild): it runs dotnet test with the filter and shows the
/// runner's lines as they come (the header, PASS, FAIL, SKIP, HANG, the counts), writes the failures file, lists the
/// tests the filter keeps, and gives the run's exit code (1 when a test failed, 3 when one hung).
/// </summary>
public sealed class TestScriptTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [ScriptFact]
    [RunsLong]
    public async Task A_run_shows_each_test_with_its_group_and_time_and_the_counts()
    {
        var (exitCode, output) = await TestScript.RunAsync(new Dictionary<string, string?>(), "-NoBuild", "-Configuration",
            TestScript.Configuration, "-Area", "TargetLoaderTests", "--progress");

        Assert.True(exitCode == 0, output);
        Assert.Contains("CHIPSHARP_FILTER=TargetLoaderTests", output);
        Assert.Matches(@"== ChipSharp\.Tests: 10 tests of \d+ \(CHIPSHARP_FILTER=TargetLoaderTests\)", output);
        Assert.Matches(@"  PASS targets: Every shipped target loads \(\d+ ms\)", output);
        Assert.Matches(@"10 passed, 0 failed in \d+ s", output);
    }

    [ScriptFact]
    [RunsLong]
    public async Task A_failure_is_a_FAIL_line_with_the_message_in_the_output_and_the_failures_file_and_exit_code_1()
    {
        var fails = Path.Combine(_scratch, "fails.txt");
        var (exitCode, output) = await TestScript.RunAsync(new Dictionary<string, string?> { ["CHIPSHARP_RUNNER_PROBE"] = "fail" },
            "-NoBuild", "-Configuration", TestScript.Configuration, "-Area", "The_probe_fails|TargetLoaderTests", "--failures-only",
            "--failures-file", fails);

        Assert.True(exitCode == 1, output);
        Assert.Contains("  FAIL runner: The probe fails when the runners tests ask it to: the probe fails, as asked", output);
        Assert.DoesNotContain("PASS", output);
        Assert.Matches(@"10 passed, 1 failed in \d+ s", output);

        var lines = File.ReadAllLines(fails);
        Assert.Matches(@"== ChipSharp\.Tests: 11 tests of \d+ \(CHIPSHARP_FILTER=The_probe_fails\|TargetLoaderTests\)", lines[0]);
        Assert.StartsWith("  FAIL runner: The probe fails when the runners tests ask it to: the probe fails, as asked", lines[1]);
        Assert.Matches(@"^10 passed, 1 failed in \d+ s$", lines[^1]);
    }

    [ScriptFact]
    [RunsLong]
    public async Task A_test_running_longer_than_the_timeout_is_a_HANG_line_and_the_run_stops_with_exit_code_3()
    {
        var (exitCode, output) = await TestScript.RunAsync(new Dictionary<string, string?>
        {
            ["CHIPSHARP_RUNNER_PROBE"] = "hang",
            ["CHIPSHARP_TIMEOUT"] = "3",
        }, "-NoBuild", "-Configuration", TestScript.Configuration, "-Area", "RunnerProbeTests");

        Assert.True(exitCode == 3, output);
        Assert.Contains("  HANG runner: The probe hangs when the runners tests ask it to: still running after 3 s", output);
        // the other probe passes, unless the hanging one runs first (the class's tests run one after another)
        Assert.Matches(@"[01] passed, 0 failed, 1 hung", output);
    }

    [ScriptFact]
    [RunsLong]
    public async Task List_names_the_tests_the_filter_keeps_and_runs_none()
    {
        var (exitCode, output) = await TestScript.RunAsync(new Dictionary<string, string?>(), "-Configuration",
            TestScript.Configuration, "-Area", "TargetLoaderTests", "--list");

        Assert.True(exitCode == 0, output);
        var names = output.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.StartsWith("targets: ", StringComparison.Ordinal));
        Assert.Equal(10, names.Count());
        Assert.Contains("targets: Every shipped target loads", names);
        Assert.Contains("10 tests", output);
        Assert.DoesNotContain("PASS", output);
    }
}
