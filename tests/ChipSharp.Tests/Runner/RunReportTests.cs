using ChipSharp.Tests.Support.Runner;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// The runner's lines (<see cref="RunReport"/>, <see cref="RunReporter"/>, <see cref="TestNames"/>, <see cref="TestFilter"/>,
/// <see cref="RunSettings"/>): what a run writes for each test, the failures file, the timeout, the progress line, and how
/// a test is named and kept.
/// </summary>
public sealed class RunReportTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly List<string> _lines = [];
    private readonly StringWriter _failures = new();

    private RunReport Report(RunSettings? settings = null, int total = 4) =>
        new(total, settings ?? new RunSettings(), _lines.Add, _failures);

    [Fact]
    public void Each_test_is_a_PASS_FAIL_or_SKIP_line_and_the_summary_counts_them()
    {
        var report = Report();
        report.Header("== ChipSharp.Tests: 4 tests");
        report.Started("a", "avr: A", TimeSpan.Zero);
        report.Passed("a", "avr: A", TimeSpan.FromMilliseconds(1234));
        report.Started("b", "pico: B", TimeSpan.Zero);
        report.Failed("b", "pico: B", "Assert.Equal() Failure\nExpected: 1\nActual:   2", "at B()", TimeSpan.FromMilliseconds(5));
        report.Skipped("c", "sdcc: C", "no SDCC here");
        report.Error("the cleanup of X", "it threw");
        report.Summary(TimeSpan.FromSeconds(75));

        Assert.Equal(
        [
            "== ChipSharp.Tests: 4 tests",
            "  PASS avr: A (1234 ms)",
            "  FAIL pico: B: Assert.Equal() Failure\n      Expected: 1\n      Actual:   2 (5 ms)",
            "  SKIP sdcc: C: no SDCC here",
            "  FAIL the cleanup of X: it threw",
            "1 passed, 2 failed, 1 skipped in 1 min 15 s",
        ], _lines);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void The_failures_file_has_the_header_the_failures_and_the_summary_and_only_failures_show_no_PASS_lines()
    {
        var report = Report(new RunSettings { FailuresOnly = true });
        report.Header("== header");
        report.Passed("a", "avr: A", Second);
        report.Failed("b", "pico: B", "wrong", null, Second);
        report.Skipped("c", "sdcc: C", "not here");
        report.Summary(Second);

        Assert.Equal(["== header", "  FAIL pico: B: wrong (1000 ms)", "  SKIP sdcc: C: not here", "1 passed, 1 failed, 1 skipped in 1 s"],
            _lines);
        Assert.Equal("== header\n  FAIL pico: B: wrong (1000 ms)\n1 passed, 1 failed, 1 skipped in 1 s\n",
            _failures.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void With_CHIPSHARP_TRACE_a_FAIL_line_has_the_stack_trace()
    {
        var report = Report(new RunSettings { Trace = true });
        report.Failed("b", "pico: B", "wrong", "   at B() in B.cs:line 3", Second);

        Assert.Equal("  FAIL pico: B: wrong\n      at B() in B.cs:line 3 (1000 ms)", Assert.Single(_lines));
    }

    [Fact]
    public void A_test_running_longer_than_the_timeout_is_a_HANG_line_once_and_the_exit_code_is_3()
    {
        var report = Report(new RunSettings { TimeoutSeconds = 60 });
        report.Started("a", "avr: Quick", TimeSpan.FromSeconds(50));
        report.Started("b", "pico: Slow", TimeSpan.FromSeconds(10));
        report.Passed("c", "sdcc: Done", Second);

        Assert.Null(report.Hang(TimeSpan.FromSeconds(70)));
        Assert.Equal("pico: Slow", report.Hang(TimeSpan.FromSeconds(71)));
        Assert.Null(report.Hang(TimeSpan.FromSeconds(200)));
        Assert.Equal(["  PASS sdcc: Done (1000 ms)", "  HANG pico: Slow: still running after 60 s", "1 passed, 0 failed, 1 hung"],
            _lines);
        Assert.Equal(3, report.ExitCode);
        Assert.Contains("HANG pico: Slow", _failures.ToString());
    }

    [Fact]
    public void Without_a_timeout_nothing_hangs()
    {
        var report = Report();
        report.Started("a", "avr: Slow", TimeSpan.Zero);

        Assert.Null(report.Hang(TimeSpan.FromHours(5)));
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void The_progress_line_has_the_bar_the_share_the_rate_the_time_left_the_counts_and_the_longest_running_test()
    {
        var report = Report(total: 8);
        report.Started("a", "avr: A", TimeSpan.Zero);
        report.Started("b", "pico: B", TimeSpan.FromSeconds(1));
        report.Started("c", "sdcc: C", TimeSpan.FromSeconds(2));
        report.Passed("c", "sdcc: C", Second);
        report.Failed("d", "tir: D", "wrong", null, Second);

        Assert.Equal("tests [######..................]  25% 2/8  0.2 tests/s  30 s left  1 passed, 1 failed  10 s  avr: A (+1 running)",
            report.Progress(TimeSpan.FromSeconds(10)));
        Assert.StartsWith("tests [........................]   0% 0/8  0.0 tests/s  time left unknown  0 passed, 0 failed  0 s",
            Report(total: 8).Progress(TimeSpan.Zero));
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(59.9, "59 s")]
    [InlineData(65, "1 min 05 s")]
    [InlineData(3725, "1 h 02 min")]
    public void Durations_are_in_seconds_minutes_or_hours(double seconds, string text)
    {
        Assert.Equal(text, RunReport.Duration(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void A_failures_message_has_the_exceptions_type_unless_it_is_an_assertion_and_each_inner_exception()
    {
        Assert.Equal("Assert.True() Failure", RunReporter.Message(new Failure(["Xunit.Sdk.TrueException"], ["Assert.True() Failure"])));
        Assert.Equal("System.InvalidOperationException: bad\n---- System.IO.IOException: disk",
            RunReporter.Message(new Failure(["System.InvalidOperationException", "System.IO.IOException"], ["bad", "disk"])));
    }

    [Fact]
    public void The_header_says_how_many_tests_run_of_how_many_and_the_filter()
    {
        Assert.Equal("== ChipSharp.Tests: 12 tests of 4900 (CHIPSHARP_FILTER=esp32c5|sdcc)",
            RunReporter.Header(12, 4900, new RunSettings { Filters = ["esp32c5", "sdcc"] }));
        Assert.Equal("== ChipSharp.Tests: 4900 tests", RunReporter.Header(4900, 4900, new RunSettings()));
    }

    // the classes and names below are put together, so that a filter that names a test or a group ("avr:",
    // "SizeParserTests") does not keep these tests as well, by their arguments
    private const string Root = "ChipSharp.Tests.";

    [Theory]
    [InlineData("Avr.Some" + "Tests", "Avr")]
    [InlineData("Conformance.Nested.Deeper", "Conformance")]
    [InlineData("SizeParser" + "Tests", "Targets")]
    [InlineData("ComponentRegistry" + "Tests+Inner", "Components")]
    [InlineData("SomethingNew", null)]
    public void A_tests_group_is_its_folder_or_for_those_at_the_top_the_one_named_for_its_class(string className, string? group)
    {
        Assert.Equal(group, TestNames.GroupOf(Root + className));
        Assert.Null(TestNames.GroupOf("Elsewhere.Tests"));
    }

    [Theory]
    [InlineData("Avr.UnoTests", "Blink_toggles_D13", "", "avr", "Blink toggles D13")]
    [InlineData("Conformance.PinTests", "A_pin_reads_what_it_wrote", "(target: \"pico\")", "conformance",
        "A pin reads what it wrote (\"pico\")")]
    [InlineData("Backends.B", "C", "(target: \"x, y: z\", program: 'a', n: [1, 2], s: \"\\\"q\\\" w: \")", "backends",
        "C (\"x, y: z\", 'a', [1, 2], \"\\\"q\\\" w: \")")]
    [InlineData("Brand.New", "X", "", "brand", "X")]
    [InlineData("Lost", "X", "", "(no group)", "X")]
    public void A_tests_name_is_its_group_and_its_methods_words_with_a_cases_arguments(string className, string method,
        string arguments, string group, string what)
    {
        Assert.Equal(group + ": " + what, TestNames.Readable(Root + className, method, $"{Root}{className}.{method}{arguments}"));
        Assert.Equal("tir: A name of its own", TestNames.Readable(Root + "Tir.T", "Odd", "A name of its own"));
    }

    [Fact]
    public void A_filter_keeps_a_test_whose_name_contains_one_of_its_texts_ignoring_case()
    {
        var texts = TestFilter.Parse(" esp32c5 | sdcc ||");
        Assert.Equal(["esp32c5", "sdcc"], texts);
        Assert.True(TestFilter.Keeps(texts, "conformance: Blink (target: \"esp32c5-devkitc\")", "X.Y"));
        Assert.True(TestFilter.Keeps(texts, "backends: Through C and SDCC", "X.Y"));
        Assert.False(TestFilter.Keeps(texts, "pico: Blink", "ChipSharp.Tests.Pico.Blink"));
        Assert.Null(TestFilter.Parse(" | "));
        Assert.True(TestFilter.Keeps(null, "anything"));
    }

    [Fact]
    public void The_settings_come_from_the_CHIPSHARP_variables()
    {
        var variables = new Dictionary<string, string>
        {
            ["CHIPSHARP_FILTER"] = "avr|pico",
            ["CHIPSHARP_TIMEOUT"] = "60",
            ["CHIPSHARP_TEST_PROGRESS"] = "1",
            ["CHIPSHARP_TEST_FAILURES_ONLY"] = "true",
            ["CHIPSHARP_TEST_FAILURES_FILE"] = "test-output/fails.txt",
            ["CHIPSHARP_TEST_PIPE"] = "pipe",
        };
        var settings = RunSettings.FromEnvironment(variables.GetValueOrDefault);

        Assert.Equal(["avr", "pico"], settings.Filters);
        Assert.Equal(60, settings.TimeoutSeconds);
        Assert.True(settings.Progress && settings.FailuresOnly && settings.Reports);
        Assert.False(settings.List || settings.Trace);
        Assert.Equal(Path.Combine(Pico.Repository.Root, "test-output", "fails.txt"), settings.FailuresFile);
        Assert.Equal("pipe", settings.Pipe);

        Assert.False(RunSettings.FromEnvironment(_ => null).Reports);
        Assert.Throws<InvalidOperationException>(() => RunSettings.FromEnvironment(name => name == "CHIPSHARP_TIMEOUT" ? "soon" : null));
        Assert.Throws<InvalidOperationException>(() => RunSettings.FromEnvironment(name => name == "CHIPSHARP_TEST_PROGRESS" ? "yes" : null));
    }

    private sealed class Failure(string[] types, string[] messages) : IFailureInformation
    {
        public string[] ExceptionTypes => types;

        public string[] Messages => messages;

        public string[] StackTraces => [.. types.Select(_ => "")];

        public int[] ExceptionParentIndices => [.. types.Select((_, i) => i - 1)];
    }
}
