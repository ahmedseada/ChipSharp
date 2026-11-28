namespace ChipSharp.Tests.Runner;

/// <summary>
/// Two tests the runner's own tests run through tools/test.ps1 to see a failure and a hang end to end
/// (<see cref="TestScriptTests"/>): each passes at once, unless <c>CHIPSHARP_RUNNER_PROBE</c> asks it to fail or to hang.
/// </summary>
public sealed class RunnerProbeTests
{
    private static string? Probe => Environment.GetEnvironmentVariable("CHIPSHARP_RUNNER_PROBE");

    [Fact]
    public void The_probe_fails_when_the_runners_tests_ask_it_to()
    {
        Assert.False(Probe == "fail", "the probe fails, as asked");
    }

    [Fact]
    public void The_probe_hangs_when_the_runners_tests_ask_it_to()
    {
        if (Probe == "hang")
        {
            Thread.Sleep(TimeSpan.FromMinutes(2));
        }
    }
}
